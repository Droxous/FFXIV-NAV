using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Runtime;
using MappingTheRealm.Transfers;

namespace MappingTheRealm.Navigation.Terrain;

// Something moved in the changed areas and the mesh there is still the old one. A route that crosses them is searched
// again on a mesh without them. Only when there is no other way does the first answer stay: it crosses a change.
public static partial class GroundRoutes
{
    private const string CrossesChanges = "crosses collider change";
    private const int MaxChangeCuts = 16;

    public static WalkRoute FindWalk(NavWorld world, PointLocator locator, PolyanyaSearch search, Vector3 from, Vector3 to,
        IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, CancellationToken cancel, RouteRoom.Ends keep = default) =>
        AroundChanges(world, locator, from, blocked, FindWalkThrough(world, locator, search, from, to, blocked, cancel, keep),
            (world, locator) => FindWalkThrough(world, locator, NewSearch(), from, to, blocked, cancel, keep));

    public static WalkRoute FindWalkNear(NavWorld world, PointLocator locator, PolyanyaSearch search, Vector3 from, Vector3 to,
        float range, IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, CancellationToken cancel) =>
        AroundChanges(world, locator, from, blocked, FindWalkNearThrough(world, locator, search, from, to, range, blocked, cancel),
            (world, locator) => FindWalkNearThrough(world, locator, NewSearch(), from, to, range, blocked, cancel));

    public static WalkRoute FindWalkToInteraction(NavWorld world, PointLocator locator, PolyanyaSearch search, Vector3 from,
        Vector3 center, IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, CancellationToken cancel, float halfHeight = 4f) =>
        AroundChanges(world, locator, from, blocked, FindWalkToInteractionThrough(world, locator, search, from, center, blocked, cancel, halfHeight),
            (world, locator) => FindWalkToInteractionThrough(world, locator, NewSearch(), from, center, blocked, cancel, halfHeight));

    public static WalkRoute FindWalkAvoiding(NavWorld world, PointLocator locator, PolyanyaSearch search, Vector3 from, Vector3 to,
        Vector3 center, float radius, IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, CancellationToken cancel) =>
        AroundChanges(world, locator, from, blocked, FindWalkAvoidingThrough(world, locator, search, from, to, center, radius, blocked, cancel),
            (world, locator) => FindWalkAvoidingThrough(world, locator, NewSearch(), from, to, center, radius, blocked, cancel));

    public static WalkRoute FindWalkOutside(NavWorld world, PointLocator locator, PolyanyaSearch search, Vector3 from, Vector3 to,
        Func<WalkRoute, (Vector2[] Ring, float MinY, float MaxY, string Name)?> crossed, IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked,
        CancellationToken cancel) =>
        AroundChanges(world, locator, from, blocked, FindWalkOutsideThrough(world, locator, search, from, to, crossed, blocked, cancel),
            (world, locator) => FindWalkOutsideThrough(world, locator, NewSearch(), from, to, crossed, blocked, cancel));

    internal static RouteResult FindDestination(NavWorld world, PointLocator locator, Vector3 from, Vector3 to,
        IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, bool jumps, Func<Aabb, BodyQueries?> collision,
        BodyParams body, JumpPhysics physics, float[] rates,
        IReadOnlySet<(int, int)>? excluded, float maxDrop, IReadOnlySet<(int, int)>? fromRest, bool sprintReady, CancellationToken cancel,
        Func<object?>? collisionVersion = null, PolyanyaSearch? search = null, AvoidedJumps? avoided = null)
    {
        var route = FindDestinationThrough(world, locator, from, to, blocked, jumps, collision, body, physics, rates, excluded, maxDrop,
            fromRest, sprintReady, cancel, collisionVersion, search, avoided);
        if (route.Reason != CrossesChanges) return route;
        var (cut, found) = CutChanges(world, locator, from, blocked, route, r => (r.Found, r.Reason, r.Points),
            (w, l) => FindDestinationThrough(w, l, from, to, blocked, jumps, collision, body, physics, rates, Copies(excluded, w), maxDrop,
                Copies(fromRest, w), sprintReady, cancel, collisionVersion, null, avoided));
        if (cut == null || Originals(world, cut, found.Transfers) is not { } transfers) return route;
        return found with
        {
            Transfers = transfers, Narrow = Original(world, cut, found.Narrow), AroundChanges = true,
            RejectedTransfers = Array.ConvertAll(found.RejectedTransfers, InOriginal),
            UnvalidatedTransfers = Array.ConvertAll(found.UnvalidatedTransfers, InOriginal)
        };

        HashSet<(int, int)>? Copies(IReadOnlySet<(int, int)>? ids, NavWorld into)
        {
            if (ids == null) return null;
            var copies = new HashSet<(int, int)>(ids);
            TransferCopies.AddCopies(copies, world, into);
            return copies;
        }

        RejectedTransfer InOriginal(RejectedTransfer transfer) =>
            TransferCopies.Original(world, cut, transfer.Tile, transfer.Index) is var (tile, index)
                ? transfer with { Tile = tile, Index = index } : transfer;
    }

    private static WalkRoute AroundChanges(NavWorld world, PointLocator locator, Vector3 from,
        IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, WalkRoute route, Func<NavWorld, PointLocator, WalkRoute> find)
    {
        if (route.Reason != CrossesChanges) return route;
        var (cut, found) = CutChanges(world, locator, from, blocked, route, r => (r.Found, r.Reason, r.Points), find);
        return cut != null && Originals(world, cut, found.Transfers) is { } transfers
            ? found with { Transfers = transfers, Narrow = Original(world, cut, found.Narrow), AroundChanges = true } : route;
    }

    /// <summary>The first route that stays clear of the changed areas, with the mesh it was found on.</summary>
    private static (NavWorld? Cut, T Route) CutChanges<T>(NavWorld world, PointLocator locator, Vector3 from,
        IReadOnlyList<(Vector2 Min, Vector2 Max)> blocked, T route, Func<T, (bool Found, string Reason, Vector3[] Points)> result,
        Func<NavWorld, PointLocator, T> find)
    {
        var cuts = new HashSet<int>();
        for (var round = 0; round < MaxAreaCuts && result(route) is (false, CrossesChanges, var points); round++)
        {
            var before = world;
            for (var i = 0; i < blocked.Count; i++)
            {
                var (min, max) = (blocked[i].Min - new Vector2(0.1f), blocked[i].Max + new Vector2(0.1f));
                if (cuts.Contains(i) || !Crosses(points, min, max)) continue;
                // Whoever stands in the area has to cross it.
                if (cuts.Count == MaxChangeCuts || SegmentCrossesRect(new(from.X, from.Z), new(from.X, from.Z), min, max)) return (null, route);
                cuts.Add(i);
                if (AvoidCut.Create(world, locator, [min, new(max.X, min.Y), max, new(min.X, max.Y)], float.NegativeInfinity, float.PositiveInfinity,
                    GroundTiles.Settings.SeamHeightTolerance, out _) is { } cut)
                    (world, locator) = (cut.World, cut.Locator);
            }
            if (ReferenceEquals(before, world)) break;
            route = find(world, locator);
        }
        return (result(route).Found ? world : null, route);

        static bool Crosses(Vector3[] points, Vector2 min, Vector2 max)
        {
            for (var i = 1; i < points.Length; i++)
                if (SegmentCrossesRect(new(points[i - 1].X, points[i - 1].Z), new(points[i].X, points[i].Z), min, max)) return true;
            return false;
        }
    }

    private static NarrowRoute? Original(NavWorld world, NavWorld cut, NarrowRoute? narrow) =>
        narrow != null && Originals(world, cut, narrow.Transfers) is { } transfers ? narrow with { Transfers = transfers } : null;

    /// <summary>The transfers with the ids they have in the uncut mesh, which everything after the search uses.</summary>
    private static PathTransfer[]? Originals(NavWorld world, NavWorld cut, PathTransfer[] transfers)
    {
        var result = new PathTransfer[transfers.Length];
        for (var i = 0; i < result.Length; i++)
        {
            if (TransferCopies.Original(world, cut, transfers[i].Tile, transfers[i].Index) is not var (tile, index)) return null;
            result[i] = transfers[i] with { Tile = tile, Index = index };
        }
        return result;
    }
}
