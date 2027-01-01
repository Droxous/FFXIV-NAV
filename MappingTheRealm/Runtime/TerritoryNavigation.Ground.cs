using MappingTheRealm.Ground;
using MappingTheRealm.Runtime;
using MappingTheRealm.Navigation.Movement;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.WorldTravel.GameInterop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace MappingTheRealm.Navigation;

public sealed partial class TerritoryNavigation
{
    private readonly struct PlanningScene
    {
        internal readonly GroundMeshManager? Ground;
        internal readonly MeshSnapshot? Snapshot;
        private readonly object? version;

        internal PlanningScene(TerritoryNavigation manager, Vector3? from = null, Vector3 to = default, CancellationToken cancel = default)
        {
            Ground = manager.Ground;
            version = Ground?.CollisionVersion();
            Snapshot = from.HasValue ? Ground?.RouteSnapshot(manager.CurrentKey, from.Value, to, true, cancel)
                : Ground?.WalkSnapshot(manager.CurrentKey);
        }

        internal void Validate(ref RouteResult route, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (route.Found && (version is null || !ReferenceEquals(version, Ground!.CollisionVersion())))
                route = route with { Found = false, Reason = "ground scene changed", Points = [], Transfers = [], Plans = [] };
        }
    }

    internal volatile GroundRoutes.GroundCrossing? ActiveVistaCrossing;
    internal volatile Vector3[]? VistaTargets;

    internal Task<Vector3?> BenchmarkWalkGoal(Vector3 start, Vector3[] candidates, CancellationToken token) =>
        RunExclusive<Vector3?>(_active, cancel =>
        {
            if (CurrentMap is not { } map || Ground?.WalkSnapshot(CurrentKey) is not { } mesh) return null;
            foreach (var goal in candidates)
            {
                cancel.ThrowIfCancellationRequested();
                if (Vector3.DistanceSquared(start, goal) < 1 ||
                    !GroundRoutes.CanWalk(mesh.World, mesh.Locator, start, goal, false)) continue;
                var route = PlanWithAreas(new(start, goal, false, 0, null, 0, 0, false), mesh, cancel);
                if (WalkingPathValidation.ReachesDestination(new MeasuredPath(route, map), start, goal))
                    return goal;
            }
            return null;
        }, token);

    internal Task<GroundRoutes.VistaLanding[]?> VistaLandings(Vector3[] targets, Vector4 area, CancellationToken token) =>
        RunExclusive<GroundRoutes.VistaLanding[]?>(_active, cancel =>
        {
            var scene = new PlanningScene(this);
            var settings = NavigationPreferences.Current.Ground;
            if (scene.Snapshot is not { } mesh || CurrentMap?.Volume == null) return null;
            return GroundRoutes.VistaLandings(mesh.World, mesh.Locator, scene.Ground!.Collision, targets,
                settings.AllowJumps, GroundMovement.Live.DropLimit, cancel, area, includeJumpCandidates: true);
        }, token);

    internal Task<List<Waypoint>> QueryGroundRoutePreview(Vector3 from, Vector3 to, CancellationToken cancel,
        GroundPreviewReport? report = null, MeshSnapshot? excludedSnapshot = null, FailedTransfer[]? excluded = null,
        FailedTransfer[]? failedForRest = null, bool? sprintReady = null) =>
        RunExclusive(_active, new GroundRouteQuery(this, from, to, sprintReady ?? GroundMovement.SprintReady(), report, excludedSnapshot, excluded,
            failedForRest ?? excluded).Execute, cancel);

    internal Task<List<Waypoint>> QueryGroundJump(Vector3 from, Vector3 target, bool sprintReady, CancellationToken cancel = default,
        GroundPreviewReport? report = null) =>
        RunExclusive(_active, new GroundJumpQuery(this, from, target, sprintReady, report).Execute, cancel);

    private long lastJumpTicks = -1;
    internal double LastJumpMilliseconds => Interlocked.Read(ref lastJumpTicks) is var ticks && ticks >= 0
        ? TimeSpan.FromTicks(ticks).TotalMilliseconds : -1;

    private sealed class GroundJumpQuery(TerritoryNavigation manager, Vector3 from, Vector3 target, bool sprintReady, GroundPreviewReport? report)
    {
        public List<Waypoint> Execute(CancellationToken cancel)
        {
            var scene = new PlanningScene(manager, from, target, cancel);
            var snapshot = scene.Snapshot;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var route = snapshot is null
                ? new RouteResult(false, "ground snapshot unavailable", [], 0, default, [], [], 0)
                : GroundRoutes.FindJump(snapshot.World, snapshot.Locator, GroundRoutes.NewSearch(), from, target,
                    manager.ChangedColliderAreas(), scene.Ground!.Collision, GroundTiles.Body,
                    new MappingTheRealm.Transfers.JumpPhysics { RunSpeed = GroundMovement.Live.RunSpeed },
                    GroundMovement.Live.Rates(), sprintReady, cancel, GroundMovement.Live.DropLimit,
                    scene.Ground!.CollisionVersion);
            if (snapshot != null)
                Interlocked.Exchange(ref manager.lastJumpTicks, System.Diagnostics.Stopwatch.GetElapsedTime(started).Ticks);
            scene.Validate(ref route, cancel);
            List<Waypoint> waypoints = route.Found ? GroundRoute.FromPlan(route, snapshot!) : [];
            if (waypoints is GroundRoute jumpRoute) jumpRoute.FurnitureVersion = scene.Ground?.Furniture?.Version;
            if (route.Found && scene.Ground?.Furniture?.FirstHit(from, waypoints) >= 0)
            {
                route = route with { Found = false, Reason = "jump approach blocked by furniture", Points = [], Transfers = [], Plans = [] };
                waypoints = [];
            }
            if (route.Found && manager.Query?.CrossedExitRange(waypoints, target) is { } box)
            {
                route = route with { Found = false, Reason = $"jump enters exit range {box.Id:X}", Points = [], Transfers = [], Plans = [] };
                waypoints = [];
            }
            if (report is not null)
                report.Route = route;
            System.Diagnostics.Debug.Assert(route.Found == (waypoints.Count != 0));
            var takeoff = route.Found ? route.Points[route.Transfers[^1].Takeoff] : default;
            LogInfo($"Ground jump to point: {route.Reason}, {route.Points.Length} points, {route.Length:F2} m, " +
                $"{route.Transfers.Length} transfers, takeoff {takeoff}, pushed {route.Stats.Pushed}" +
                $"{(route.NodeLimitHit ? ", node limit" : "")}");
            return waypoints;
        }
    }

    internal async Task<List<Waypoint>> QueryOwnGroundPath(Vector3 from, Vector3 to, bool flying, float range = 0,
        MeshSnapshot? excludedSnapshot = null, FailedTransfer[]? excluded = null,
        bool retryFailedTransfer = false, FailedTransfer[]? exhausted = null, CancellationToken cancel = default, bool rideAround = false,
        bool approachGate = false, bool useJumps = true, StuckWall? stuckArea = null)
    {
        var load = _active;
        if (useJumps && !flying && range <= 0 && !MountAccess.RidingBorrowedMount() &&
            (NavigationPreferences.Current.Ground.AllowJumps || ActiveVistaCrossing?.Goal == to) &&
            !(Dive is { Count: > 0 } dive && (dive.Divable(from) || dive.Divable(to))))
        {
            var sprintReady = GroundMovement.SprintReady();
            var cooldown = sprintReady ? 0f : GroundMovement.SprintCooldown();
            var canWait = !sprintReady && (cooldown > 0 || GroundMovement.Live.RunSpeed >= 7.8f ||
                TravelPlayer.Mounted && VistaTargets is { } targets && Array.IndexOf(targets, to) >= 0);
            rideAround |= TravelPlayer.Mounted;
            var avoided = FailedJumps;
            if (ActiveVistaCrossing?.Goal != to && TravelPlayer.RideSpeed is { } mountSpeed)
            {
                var ride = await RunExclusive(load, new GroundRouteQuery(this, from, to, false, null, excludedSnapshot, excluded, excluded, avoided.Wide, mountSpeed).Execute,
                    cancel).ConfigureAwait(false);
                load!.Token.ThrowIfCancellationRequested();
                if (ride.Count > 0) return ride;
            }
            if (rideAround && ActiveVistaCrossing?.Goal != to)
            {
                var walk = await QueuePath(load, new(from, to, false, range, null, 0, 0, false), cancel).ConfigureAwait(false);
                load!.Token.ThrowIfCancellationRequested();
                if (walk.Count > 0) return walk;
                LogInfo("Mounted detour unavailable, checking ground transfers");
            }
            var attempt = new GroundRouteQuery(this, from, to, sprintReady, null, excludedSnapshot, excluded, excluded, avoided.Wide);
            var route = await RunExclusive(load, attempt.Execute, cancel).ConfigureAwait(false);
            load!.Token.ThrowIfCancellationRequested();
            if (route.Count > 0)
            {
                if (canWait && route is GroundRoute { Risky: true })
                {
                    var faster = new GroundRouteQuery(this, from, to, true, null, excludedSnapshot, excluded, excluded, avoided.Wide);
                    var safer = await RunExclusive(load, faster.Execute, cancel).ConfigureAwait(false);
                    load.Token.ThrowIfCancellationRequested();
                    if (safer is GroundRoute { Count: > 0, Risky: false } better)
                    {
                        better.SprintIsSafer = true;
                        LogInfo("The way without Sprint has a jump that only just gets there, waiting for Sprint instead");
                        return better;
                    }
                }
                LogInfo("Own ground route found by first query with failed transfers excluded");
                return route;
            }
            // The other searches would only take as long again.
            var late = route is LateRoute;
            if (canWait && !late)
            {
                attempt = new GroundRouteQuery(this, from, to, true, null, excludedSnapshot, excluded, excluded, avoided.Wide);
                route = await RunExclusive(load, attempt.Execute, cancel).ConfigureAwait(false);
                load.Token.ThrowIfCancellationRequested();
                if (route.Count > 0)
                {
                    if (route is GroundRoute last) last.SprintIsLastResort = last.NeedsSprintWait(cooldown);
                    LogInfo("Ground route found with Sprint available at takeoff");
                    return route;
                }
            }
            // Without another way: first jumps next to those that failed, then even those.
            var repeats = retryFailedTransfer && excluded is { Length: > 0 };
            List<(FailedTransfer[]? Excluded, AvoidedJumps Avoided)> retries = [];
            if (avoided.HasExact && !late) retries.Add((excluded, avoided.Exact));
            if ((repeats || avoided.HasLastResort) && !late) retries.Add((repeats ? exhausted : excluded, avoided.Paused));
            foreach (var retry in retries)
            {
                attempt = new GroundRouteQuery(this, from, to, sprintReady || canWait, null, excludedSnapshot, retry.Excluded, excluded, retry.Avoided);
                route = await RunExclusive(load, attempt.Execute, cancel).ConfigureAwait(false);
                load.Token.ThrowIfCancellationRequested();
                if (route.Count > 0)
                {
                    if (canWait && route is GroundRoute last) last.SprintIsLastResort = last.NeedsSprintWait(cooldown);
                    LogInfo($"Own ground route found after retry with {retry.Excluded?.Length ?? 0} failed transfers excluded");
                    return route;
                }
            }
            if (!approachGate && attempt.MissingGoal is { } mesh && ReferenceEquals(mesh, Ground?.WalkSnapshot(CurrentKey)))
            {
                cancel.ThrowIfCancellationRequested();
                return route;
            }
        }
        cancel.ThrowIfCancellationRequested();
        var path = await QueuePath(load, new(from, to, flying, range, null, 0, 0, false) { ApproachGate = approachGate, StuckArea = stuckArea }, cancel).ConfigureAwait(false);
        load!.Token.ThrowIfCancellationRequested();
        return path;
    }

    // path that can be followed without jumping; drops are only available if transfers are enabled in settings
    internal async Task<List<Waypoint>> QueryWalkingPath(Vector3 from, Vector3 to, float maxDrop, CancellationToken cancel)
    {
        var load = _active;
        if (maxDrop > 0 && NavigationPreferences.Current.Ground.AllowJumps && !TravelPlayer.Mounted && !MountAccess.RidingBorrowedMount() &&
            !(Dive is { Count: > 0 } dive && (dive.Divable(from) || dive.Divable(to))))
        {
            var query = new GroundRouteQuery(this, from, to, false, null, null, null, null) { DropsOnly = maxDrop };
            var route = await RunExclusive(load, query.Execute, cancel).ConfigureAwait(false);
            load!.Token.ThrowIfCancellationRequested();
            if (route.Count > 0) return route;
        }
        cancel.ThrowIfCancellationRequested();
        return await QueuePath(load, new(from, to, false, 0, null, 0, 0, false), cancel).ConfigureAwait(false);
    }

    private sealed class GroundRouteQuery(TerritoryNavigation manager, Vector3 from, Vector3 to, bool sprintReady, GroundPreviewReport? report,
        MeshSnapshot? excludedSnapshot, FailedTransfer[]? excluded, FailedTransfer[]? failedForRest, AvoidedJumps? avoided = null, float? rideSpeed = null)
    {
        internal MeshSnapshot? MissingGoal { get; private set; }
        internal float? DropsOnly { get; init; } // if set, never jump, and don't drop further than this

        // Something may make the character faster only for a moment, so that must not be the reason to find no way.
        private float runSpeed;
        private List<Waypoint>? kept;

        /// <summary>Plans with a limit. When it runs out, a route that was found by then is still good.</summary>
        private List<Waypoint> PlanInTime(CancellationToken cancel)
        {
            if (report != null) return Plan(cancel);
            kept = null;
            return TimeLimit.Run(LateRoute.WalkLimit, cancel, Plan, () =>
            {
                var late = kept ?? LateRoute.Walk();
                LogInfo($"{(late as LateRoute)?.Reason ?? "No time left for a better route"}: {from} to {to}");
                return late;
            });
        }

        public List<Waypoint> Execute(CancellationToken cancel)
        {
            runSpeed = GroundMovement.Live.RunSpeed;
            var route = PlanInTime(cancel);
            if (route.Count > 0 || route is LateRoute || rideSpeed.HasValue ||
                runSpeed is MappingTheRealm.Runtime.SpeedWatch.Normal or >= MappingTheRealm.Transfers.JumpPhysics.SprintSpeed)
                return route;
            runSpeed = MappingTheRealm.Runtime.SpeedWatch.Normal;
            route = PlanInTime(cancel);
            // It already knows that the speed is another one, so that is no reason to plan again before the jump.
            for (var i = 0; i < route.Count; i++)
                if (route[i].Transfer is { } transfer)
                    route[i] = route[i] with { Transfer = transfer with { Plan = transfer.Plan with { Speed = 0 } } };
            return route;
        }

        private List<Waypoint> Plan(CancellationToken cancel)
        {
            var scene = new PlanningScene(manager, from, to, cancel);
            return report is null && scene.Snapshot is { } mesh
                ? manager.PlanAroundStuckSpots(from, to, mesh, cancel, view => Search(scene, view, cancel), best => kept = best)
                : Search(scene, scene.Snapshot, cancel);
        }

        /// <param name="view">The scene's mesh, possibly with some places cut out.</param>
        private List<Waypoint> Search(PlanningScene scene, MeshSnapshot? view, CancellationToken cancel)
        {
            var snapshot = scene.Snapshot;
            var (rejected, fromRest) = TransferRetry.ForSnapshot(snapshot, excludedSnapshot, excluded, failedForRest, LogInfo);
            if (snapshot != null && view != null)
            {
                TransferCopies.AddCopies(rejected, snapshot.World, view.World);
                TransferCopies.AddCopies(fromRest, snapshot.World, view.World);
            }
            LogInfo($"Excluded transfers for query: {rejected?.Count ?? 0}");
            var rates = snapshot is null ? null : GroundMovement.Live.Rates();
            var blocked = manager.ChangedColliderAreas();
            var physics = new MappingTheRealm.Transfers.JumpPhysics { RunSpeed = rideSpeed ?? runSpeed };
            var maxDrop = GroundMovement.Live.DropLimit;
            if (snapshot is null || view is null)
            {
                if (report is not null)
                    report.Route = new(false, "ground snapshot unavailable", [], 0, default, [], [], 0);
                return [];
            }
            var (world, locator) = (view.World, view.Locator);
            RouteResult route;
            GroundRoute? approved = null;
            (RouteResult Route, GroundRoute Path)? throughRide = null;
            // The best one so far while it looks for a way around enemies.
            (RouteResult Route, GroundRoute Path, MappingTheRealm.Ground.NavWorld World, float Cost)? best = null;
            var enemies = report is null ? [.. Avoidable(manager.Enemies, from, to).Select(e => e.Area)] : Array.Empty<AvoidanceArea>();
            var detours = 0;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var cuts = 0; ; ++cuts)
            {
                route = Find(world, locator);
                if (!route.Found || manager.Query is not { } query)
                    break;
                var path = GroundRoute.FromPlan(route, view, rideSpeed.HasValue);
                if (scene.Ground!.Furniture is { } furniture)
                {
                    var hit = furniture.FirstHit(from, path);
                    if (hit >= 0)
                    {
                        if (cuts >= GroundRoutes.MaxAreaCuts || furniture.Cut(world, locator, hit) is not { } detour)
                        {
                            route = route with { Found = false, Reason = "blocked by furniture", Points = [], Transfers = [], Plans = [] };
                            break;
                        }
                        (world, locator) = (detour.World, detour.Locator);
                        continue;
                    }
                    if (route.UnvalidatedTransfers.Length > 0 && furniture.FirstHit(from, path, checkTransfers: true) >= 0)
                    {
                        route = route with { Found = false, Reason = "jump blocked by furniture", Points = [], Transfers = [], Plans = [] };
                        break;
                    }
                }
                var name = "exit range";
                if (query.CrossedExitRange(path, to) is not { } box)
                {
                    if (query.UnwantedRide(path, to) is not { } ride)
                    {
                        approved = path;
                        var crossed = Array.FindAll(enemies, e => Crosses(e, from, path));
                        var cost = route.Length + crossed.Sum(e => e.Penalty);
                        if (best is null || cost < best.Value.Cost) best = (route, path, world, cost);
                        // Another search would take too long, and then there would be no route at all.
                        if (crossed.Length == 0 || ++detours > EnemyDetours ||
                            System.Diagnostics.Stopwatch.GetElapsedTime(started) > LateRoute.WalkLimit / 2 || CutOut(crossed) is not { } free) break;
                        (world, locator) = free;
                        continue;
                    }
                    throughRide ??= (route, path);
                    (name, box) = ("ride range", ride);
                }
                name = $"{name} {box.Id:X}";
                var cut = cuts < GroundRoutes.MaxAreaCuts
                    ? AvoidCut.Create(world, locator, box.Footprint(0.75f), box.Bounds.Min.Y, box.Bounds.Max.Y,
                        GroundTiles.Settings.SeamHeightTolerance, out var failure)
                    : null;
                if (cut is null)
                {
                    route = route with { Found = false, Reason = cuts < GroundRoutes.MaxAreaCuts ? $"enters {name}; cutting it failed" :
                        $"still enters {name} after {cuts} cuts", Points = [], Transfers = [], Plans = [] };
                    break;
                }
                var leg = 1;
                while (leg < route.Points.Length - 1 && !box.Intersects(route.Points[leg - 1], route.Points[leg], out _, out _))
                    ++leg;
                LogInfo($"Ground jump preview enters {name} on leg {route.Points[leg - 1]} -> {route.Points[leg]}: searching again without it " +
                    $"({cut.CutCount} polygons cut)");
                (world, locator) = (cut.World, cut.Locator);
            }
            if (best is { } chosen)
            {
                if (detours > 0) LogInfo($"Way around {enemies.Length} enemies nearby: {chosen.Cost:F0} yalms with penalties after {detours} tries");
                (route, approved, world, _) = chosen;
            }
            else if (!route.Found && throughRide is { } kept)
            {
                LogInfo($"No ground route past the ride range ({route.Reason}); keeping the one through it");
                (route, approved) = kept;
            }

            (MappingTheRealm.Ground.NavWorld, MappingTheRealm.Ground.PointLocator)? CutOut(AvoidanceArea[] areas)
            {
                var (cutWorld, cutLocator) = (world, locator);
                foreach (var area in areas)
                {
                    if (AvoidCut.Create(cutWorld, cutLocator, area.Ring(0.6f), float.NegativeInfinity, float.PositiveInfinity,
                            GroundTiles.Settings.SeamHeightTolerance, out _) is not { } cut) return null;
                    (cutWorld, cutLocator) = (cut.World, cut.Locator);
                }
                return (cutWorld, cutLocator);
            }

            RouteResult Find(MappingTheRealm.Ground.NavWorld world, MappingTheRealm.Ground.PointLocator locator)
            {
                avoided?.AddIds(rejected ??= [], world);
                if (rideSpeed.HasValue)
                    return GroundRoutes.FindRide(world, locator, GroundRoutes.NewSearch(), from, to, blocked,
                        scene.Ground!.Collision, GroundTiles.Body, physics, rates!, rejected, maxDrop, cancel);
                if (DropsOnly is { } dropLimit)
                    return GroundRoutes.FindRoute(world, locator, GroundRoutes.NewSearch(), from, to, blocked, true, scene.Ground!.Collision,
                        GroundTiles.Body, physics, rates!, cancel, rejected, MathF.Min(maxDrop, dropLimit), dropsOnly: true);
                var crossing = manager.ActiveVistaCrossing;
                var vistaWalk = crossing?.Goal == to;
                var jumps = !vistaWalk && NavigationPreferences.Current.Ground.AllowJumps;
                if (vistaWalk && crossing?.SlideLanding != null && NavigationPreferences.Current.Ground.AllowJumps &&
                    GroundRoutes.LedgeStep(scene.Ground!.Collision, from, to, blocked, maxDrop, cancel) is { } step &&
                    !GroundRoutes.Uses(step, avoided))
                    return step;
                var search = manager.TakeSearch();
                search.Proven = manager.Proven.Ids(world);
                search.Risky = null;
                var found = GroundRoutes.FindDestination(world, locator, from, to, blocked, jumps,
                    scene.Ground!.Collision, GroundTiles.Body, physics, rates!, rejected, maxDrop,
                    fromRest, sprintReady, cancel, scene.Ground.CollisionVersion, search, avoided);
                if (ReferenceEquals(world, snapshot.World)) manager.ReturnSearch(search);
                if (vistaWalk && found.Found && found.Points.Length > 0 && !crossing!.CanStartWalk(from, found.Points[0]))
                    return new(false, "unsupported descent to the walking path", [], 0, found.Stats, [], [], 0);
                // A way around enemies is only nice to have, so it does not try everything for it.
                if (found.Found || best != null) return found;
                if (vistaWalk && crossing != null && ReferenceEquals(crossing.Source, world) &&
                    (!crossing.SlideLanding.HasValue || NavigationPreferences.Current.Ground.AllowJumps && crossing.DropDepth <= maxDrop))
                    return crossing.Walk(world, locator, scene.Ground.Collision, from, blocked, cancel) is { } walk &&
                        !GroundRoutes.Uses(walk, avoided) ? walk : found;
                if (!jumps) return found;
                if (found.Reason == "goal off mesh")
                {
                    if (ReferenceEquals(locator, snapshot.Locator)) MissingGoal = snapshot;
                    return found;
                }
                var rescue = GroundRoutes.FindRescue(world, locator, GroundRoutes.NewSearch(), from, to,
                    blocked, scene.Ground!.Collision, GroundTiles.Body, physics, rates!, cancel, maxDrop, fromRest, sprintReady, rejected, avoided);
                LogInfo($"Ground rescue: {rescue.Reason}, {rescue.Points.Length} points, {rescue.Length:F2} m, " +
                    $"{rescue.Transfers.Length} transfers");
                if (!rescue.Found && found.Reason == "no path")
                {
                    RouteResult? Chain(bool climb) => GroundRoutes.FindJumpChain(world, locator, GroundRoutes.NewSearch(), from, to, blocked,
                        scene.Ground!.Collision, GroundTiles.Body, physics, rates!, rejected, maxDrop, fromRest,
                        sprintReady, cancel, scene.Ground.CollisionVersion, climb, avoided);
                    var result = Chain(false);
                    if (result == null && manager.VistaTargets is { Length: > 0 } targets && to == targets[0])
                        result = Chain(true);
                    if (result is { } chain)
                        return chain with { NodeLimitHit = found.NodeLimitHit || rescue.NodeLimitHit || chain.NodeLimitHit };
                }
                return rescue.Found ? rescue with { NodeLimitHit = found.NodeLimitHit || rescue.NodeLimitHit }
                    : rescue.NodeLimitHit ? found with { NodeLimitHit = true } : found;
            }
            scene.Validate(ref route, cancel);
            if (route.Found && fromRest is not null)
                for (var i = 0; i < route.Transfers.Length; i++)
                {
                    var transfer = route.Transfers[i];
                    if (fromRest.Remove((transfer.Tile, transfer.Index)))
                        LogInfo($"Route plans transfer from rest after a failed moving jump: tile {transfer.Tile}, index {transfer.Index}, plan {route.Plans[i].Kind}");
                }
            if (report is not null)
                report.Route = route;
            LogInfo($"Ground jump preview: {route.Reason}, {route.Points.Length} points, {route.Length:F2} m, " +
                $"{route.Transfers.Length} transfers, {route.Rounds} rounds, {route.Stats.Milliseconds:F2} ms, " +
                $"pushed {route.Stats.Pushed}{(route.NodeLimitHit ? ", node limit" : "")}");
            if (route.RejectedTransfers.Length > 0)
            {
                var rateText = string.Join(", ", rates ?? []);
                foreach (var transfer in route.RejectedTransfers)
                    LogInfo($"Route validation rejected transfer: tile {transfer.Tile}, index {transfer.Index}, kind {transfer.Kind}, " +
                        $"takeoff {transfer.Takeoff}, landing {transfer.Landing}, reason {transfer.Reason}, rates {rateText}");
            }
            if (route.UnvalidatedTransfers.Length > 0)
            {
                var rateText = string.Join(", ", rates ?? []);
                foreach (var transfer in route.UnvalidatedTransfers)
                    LogInfo($"Route uses unvalidated transfer: tile {transfer.Tile}, index {transfer.Index}, kind {transfer.Kind}, " +
                        $"takeoff {transfer.Takeoff}, landing {transfer.Landing}, rates {rateText}");
            }
            if (!route.Found)
                return [];
            var result = approved ?? GroundRoute.FromPlan(route, view, rideSpeed.HasValue);
            // Failed jumps are remembered by their id in the scene's own mesh.
            result.Snapshot = snapshot;
            manager.EndOnFloor(result, to);
            for (var i = 0; i < result.Count; i++)
                if (result[i].Transfer is { } used && used.Tile >= snapshot.World.Tiles.Count &&
                    TransferCopies.Original(snapshot.World, world, used.Tile, used.Index) is var (tile, index))
                    result[i] = result[i] with { Transfer = used with { Tile = tile, Index = index } };
            foreach (var area in manager.Restrictions)
                if (area.Ground && Crosses(area,from,result))
                {
                    if (rideSpeed.HasValue) return [];
                    var walk = manager.PlanWithAreas(new(from,to,false,0,null,0,0,false),view,cancel,avoidStuckSpots: false);
                    // Without a way on foot, an area that is only discouraged must not rule out the jumps.
                    if (walk.Count > 0 || manager.Blocked(from, result, false)) return walk;
                    break;
                }
            var rounded = manager.RoundWalk(result, view, from, to, blocked, cancel);
            rounded.FurnitureVersion = scene.Ground?.Furniture?.Version;
            return rounded;
        }
    }
}
