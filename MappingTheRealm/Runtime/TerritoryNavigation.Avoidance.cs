using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Navigation.Movement;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;

namespace MappingTheRealm.Navigation;

public sealed partial class TerritoryNavigation
{
    internal volatile AvoidanceArea[] Restrictions = [];
    internal static bool Crosses(AvoidanceArea area, Vector3 start, IReadOnlyList<Waypoint> path)
    {
        var a = new Vector2(start.X,start.Z);
        for (var i=0;i<path.Count;i++)
        {
            var b = new Vector2(path[i].Position.X,path[i].Position.Z);
            if (area.Intersects(a,b)) return true;
            a=b;
        }
        return false;
    }

    internal bool Blocked(Vector3 start, IReadOnlyList<Waypoint> route, bool flying)
    {
        foreach (var area in Restrictions)
            if (area.Penalty==0 && (flying ? area.Flight : area.Ground) && Crosses(area,start,route)) return true;
        return false;
    }

    /// <summary>Places on foot where the character got stuck recently, in the current zone.</summary>
    internal volatile StuckCircle[] StuckCircles = [];

    /// <summary>Jumps in the current zone that failed before.</summary>
    internal volatile AvoidedJumpLevels FailedJumps = AvoidedJumpLevels.None;

    /// <summary>Jumps in the current zone that worked before.</summary>
    internal volatile ProvenJumps Proven = ProvenJumps.None;

    /// <summary>Enemies nearby that attack on their own, for routes on the ground.</summary>
    internal volatile (ulong Instance, AvoidanceArea Area)[] Enemies = [];

    private const int EnemyDetours = 4;

    /// <summary>Those that a route can go around at all.</summary>
    internal static IEnumerable<(ulong Instance, AvoidanceArea Area)> Avoidable((ulong Instance, AvoidanceArea Area)[] enemies, Vector3 from, Vector3 to) =>
        enemies.Where(e => !Inside(e.Area, from) && !Inside(e.Area, to));

    private static bool Inside(AvoidanceArea area, Vector3 p) => area.Intersects(new(p.X, p.Z), new(p.X, p.Z));

    /// <param name="keep">Gets the best route so far. Going around something is only an improvement, so running out of time there
    /// must not end with no route at all.</param>
    private List<Waypoint> PlanAroundStuckSpots(Vector3 from, Vector3 to, MeshSnapshot snapshot, CancellationToken token,
        Func<MeshSnapshot, List<Waypoint>> plan, Action<List<Waypoint>>? keep = null)
    {
        if (Dive?.Divable(from) == true || Dive?.Divable(to) == true) return plan(snapshot);
        // Every try starts with the same normal route.
        List<Waypoint>? normal = null;
        return RouteCheck.Plan(StuckCircles, Detour, route => FirstHit(from, route, snapshot, token), keep) ?? [];

        List<Waypoint>? Detour(StuckCircle[] circles) => StuckDetour.Plan(snapshot.World, snapshot.Locator, circles, from, to,
            GroundTiles.Settings.SeamHeightTolerance, (world, locator) =>
            {
                token.ThrowIfCancellationRequested();
                if (ReferenceEquals(world, snapshot.World) && normal == null && (normal = plan(snapshot)).Count > 0) keep?.Invoke(normal);
                var route = ReferenceEquals(world, snapshot.World) ? normal!
                    : plan(snapshot with { World = world, Locator = locator, LinkAreas = WithCopies(snapshot, world) });
                return route.Count > 0 ? route : null;
            },
            static route => (route.ConvertAll(w => w.Position), route.Exists(w => w.Transfer != null)));
    }

    private RouteCheck.Hit? FirstHit(Vector3 from, List<Waypoint> route, MeshSnapshot snapshot, CancellationToken token)
    {
        if (Ground is not { } ground) return null;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var hit = RouteCheck.FirstHit(from, route.ConvertAll(static w => w.Position),
            i => route[i].Type is WaypointKind.Default or WaypointKind.None && (i == 0 || route[i - 1] is
                { Transfer: null, Type: WaypointKind.Default or WaypointKind.None }),
            snapshot.Locator, ground.RouteCollision, CheckBudget, token);
        Log($"Checked {route.Count} points in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
        if (hit is { } at) LogInfo($"Ground route to {route[^1].Position} runs into something at {at.Position}");
        return hit;
    }

    private static readonly TimeSpan CheckBudget = TimeSpan.FromMilliseconds(60);

    private static IReadOnlyDictionary<(int, int), int>? WithCopies(MeshSnapshot snapshot, NavWorld cut)
    {
        if (snapshot.LinkAreas is not { Count: > 0 } areas) return snapshot.LinkAreas;
        var all = new Dictionary<(int, int), int>(areas);
        for (var tile = snapshot.World.Tiles.Count; tile < cut.Tiles.Count; tile++)
            for (var i = 0; i < cut.Tiles[tile].Transfers.Count; i++)
                if (TransferCopies.Original(snapshot.World, cut, tile, i) is { } id && areas.TryGetValue(id, out var area))
                    all[(tile, i)] = area;
        return all;
    }

    private List<Waypoint> PlanWithAreas(RouteRequest request, MeshSnapshot? snapshot, CancellationToken token, FlightQuery? worker = null,
        bool avoidStuckSpots = true, Action<List<Waypoint>>? keep = null)
    {
        if (avoidStuckSpots && !request.Flying && snapshot != null)
            return PlanAroundStuckSpots(request.From, request.To, snapshot, token, view => PlanWithAreas(request, view, token, worker, false), keep);
        var furniture = request.Flying ? null : Ground?.Furniture;
        for (int cuts = 0; ; ++cuts)
        {
            var route = PlanWithRestrictions(request, snapshot, worker, token);
            if (furniture == null || snapshot == null || route.Count == 0) return route;
            var hit = furniture.FirstHit(request.From, route);
            if (hit < 0) return route;
            if (cuts >= GroundRoutes.MaxAreaCuts || furniture.Cut(snapshot.World, snapshot.Locator, hit) is not { } cut)
                return [];
            snapshot = snapshot with { World = cut.World, Locator = cut.Locator };
        }
    }

    private List<Waypoint> PlanWithRestrictions(RouteRequest request, MeshSnapshot? snapshot, FlightQuery? worker, CancellationToken token)
    {
        var direct=Plan(request,snapshot,token,worker);
        if (direct.Count==0) return direct;
        if (!request.Flying && Avoidable(Enemies,request.From,request.To).Select(e=>e.Area).ToArray() is { Length: > 0 } enemies)
        {
            var past=PlanPast(request,snapshot,worker,direct,[..Restrictions,..enemies],token);
            if (past.Count>0 && !ReferenceEquals(past,direct)) return past;
        }
        return PlanPast(request,snapshot,worker,direct,Restrictions,token);
    }

    private List<Waypoint> PlanPast(RouteRequest request, MeshSnapshot? snapshot, FlightQuery? worker, List<Waypoint> direct,
        AvoidanceArea[] all, CancellationToken token)
    {
        if (all.Length==0 || Query is not { } query) return direct;
        var areas=all.Where(a=>request.Flying?a.Flight:a.Ground).OrderBy(a=>a.Penalty).ToArray();
        var from=request.From;
        var to=(direct as GroundRoute)?.Goal ?? direct[^1].Position;
        var hit=areas.FirstOrDefault(a=>Crosses(a,from,direct));
        if (hit==null) return direct;
        List<Waypoint> alternate=[];
        if (request.Flying && request.AvoidCenter==null && request.ExitRangeId==0 && Dive?.Divable(to)!=true)
        {
            var c=hit.Center;
            alternate=Plan(request with { AvoidCenter=new(c.X,to.Y,c.Y), AvoidRadius=hit.Bound+0.5f },snapshot,token,worker);
        }
        else if (!request.Flying && snapshot!=null && request.AvoidCenter==null && Dive?.Divable(to)!=true && Dive?.Divable(from)!=true)
        {
            var walk=GroundRoutes.FindWalkOutside(snapshot.World,snapshot.Locator,GroundRoutes.NewSearch(),from,to,
                candidate=>
                {
                    var path=GroundRoute.FromWalk(candidate,snapshot);
                    if (query.CrossedExitRange(path,to) is {} box)
                        return (box.Footprint(0.75f),box.Bounds.Min.Y,box.Bounds.Max.Y,"zone exit");
                    foreach (var area in areas)
                        if (Crosses(area,from,path)) return (area.Ring(0.6f),float.NegativeInfinity,float.PositiveInfinity,"avoidance area");
                    return null;
                },ChangedColliderAreas(),token);
            if (walk.Found)
            {
                var path=GroundRoute.FromWalk(walk,snapshot);
                EndOnFloor(path,to);
                alternate=path;
            }
        }
        var cost=Cost(direct);
        var alternative=Cost(alternate);
        if (alternative<cost) return alternate;
        return double.IsFinite(cost) ? direct : [];

        double Cost(List<Waypoint> path)
        {
            if (path.Count==0) return double.PositiveInfinity;
            double length=0;
            var p=from;
            foreach (var w in path) { length+=Vector3.Distance(p,w.Position); p=w.Position; }
            foreach (var area in areas)
                if (Crosses(area,from,path))
                {
                    if (area.Penalty==0) return double.PositiveInfinity;
                    length+=area.Penalty;
                }
            return length;
        }
    }
}
