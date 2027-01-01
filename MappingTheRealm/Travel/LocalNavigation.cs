using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using System.Threading;
using System.Threading.Tasks;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.Ground;
using MappingTheRealm.IO;
using MappingTheRealm.Navigation;
using MappingTheRealm.Navigation.Movement;
using MappingTheRealm.Runtime;

namespace MappingTheRealm;

internal sealed class LocalNavigation(TerritoryNavigation manager, RouteFollower follower, MovementQueue movement)
{
    internal Navigation.Terrain.GroundMeshManager? Ground => manager.Ground;
    /// <summary>Gets how long a step of a trip took, on the game's thread.</summary>
    internal Action<TravelLeg, float>? TravelTime { get; init; }
    internal object AvoidanceAreas => manager.Restrictions;
    internal bool IsCurrent(MeasuredPath path) =>
        ReferenceEquals(path.Scene, manager.CurrentMap) && path.Route is not GroundRoute { Retired: true } &&
        (path.Route is not GroundRoute { Snapshot: { } snapshot } ||
            ReferenceEquals(snapshot, manager.Ground?.WalkSnapshot(manager.CurrentKey)));
    internal bool HasLandingRoom(Vector3 point) =>
        Ground?.Collision(new Geometry.Aabb(point, point).Expand(3))?.HasLandingRoom(point) == true;
    internal bool IsSwimSurface(Vector3 point) =>
        Ground?.Collision(new Geometry.Aabb(point, point).Expand(2)) is { } body &&
        Transfers.TransferGenerator.InWater(body, point);
    internal bool IsDivePosition(Vector3 position) => manager.Dive?.Divable(position) == true;
    internal bool IsSubmergedLand(Vector3 position) => manager.Dive?.IsSubmergedLand(position) == true;

    public bool IsReady => manager.CurrentMap != null;
    internal bool HasWalkingMap => IsReady && manager.IsCurrentMeshReady && manager.Ground?.WalkSnapshot(manager.CurrentKey)?.Territory == Svc.ClientState.TerritoryType;
    internal void CheckMeshWait(ref DateTime started, string? destination = null)
    {
        if (MeshWaitFailure(ref started, DateTime.UtcNow, destination) is { } error)
            throw error;
    }

    /// <summary>There is no map of this zone for now, so the only way out is a teleport.</summary>
    internal bool MapFailed => !IsReady && manager.LoadState == BuildState.Failed;
    /// <summary>There is no map to walk on yet, but there will be one.</summary>
    internal bool MapBuilding => !HasWalkingMap && MeshStatus().IsBuilding;
    /// <summary>The map failed to load and is loaded again in a moment, so waiting for it can help.</summary>
    internal bool MapRetriesSoon => MapFailed && manager.RetriesSoon;
    /// <summary>Another one for every try to load a map.</summary>
    internal object MapLoad => manager.LoadOwner;

    /// <param name="leaving">The map that failed is the one of the zone being left, so only the time counts.</param>
    internal Exception? MeshWaitFailure(ref DateTime started, DateTime now, string? destination = null, bool leaving = false) =>
        leaving ? TeleportTiming.MeshWaitFailure(ref started, now, false, false) :
        manager.CacheMiss ? new InvalidOperationException("No matching zone cache. Use /tln reload to build it or enable automatic building.") :
        TeleportTiming.MeshWaitFailure(ref started, now, manager.LoadState == BuildState.Failed && !MapRetriesSoon,
            MapRetriesSoon || manager.LoadState == BuildState.Busy || manager.Ground?.GenerationState == BuildState.Busy, destination,
            !NavigationPreferences.Current.AutoLoad && manager.CurrentKey.Length == 0 && !manager.LayoutDeferred, manager.BuildStalled);

    internal bool IsSearching => movement.TaskInProgress || manager.PathfindInProgress;

    internal (uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress) MeshStatus()
    {
        var territory = Svc.ClientState.TerritoryType;
        var ground = manager.Ground;
        var current = IsReady && manager.IsCurrentMeshReady;
        var walk = current && ground?.WalkSnapshot(manager.CurrentKey)?.Territory == territory;
        var flight = current && manager.Query?.VolumeQuery != null;
        var jumps = walk && ground!.JumpsReady && NavigationPreferences.Current.Ground.AllowJumps;
        if (manager.LoadState == BuildState.Busy)
            return (territory, walk, flight, jumps, !manager.BuildStalled, manager.LoadTaskProgress);
        // The scene is still being read, and the build starts right after that.
        if (!walk && ground is { PreparingGround: true })
            return (territory, walk, flight, jumps, !manager.BuildStalled, -1f);
        if (ground?.GenerationState != BuildState.Busy)
            return (territory, walk, flight, jumps, false, current && ground?.GenerationState != BuildState.Failed ? 1f : -1f);
        var progress = ground.Progress;
        return (territory, walk, flight, jumps, !manager.BuildStalled,
            progress.Total == 0 ? -1f : walk ? progress.TransferFraction : (float)progress.Meshed / progress.Total);
    }

    internal Vector3? Floor(Vector3 point, bool allowUnreachable, float radius) =>
        manager.FindPointOnFloor(point, radius, allowUnreachable) is { } floor ? manager.StandingPoint(floor) : null;

    internal event Action<uint, Vector2, Vector2> GroundChanged
    {
        add => manager.GroundChanged += value;
        remove => manager.GroundChanged -= value;
    }

    internal async Task<(Vector2 Origin, int Size, float[] Heights)?> WalkableGridAsync(Vector3 center, float radius, float cellSize,
        float rotation, CancellationToken token)
    {
        var half = MathF.Ceiling(radius / cellSize);
        if (!(half is > 0 and <= 512))
            throw new ArgumentOutOfRangeException(nameof(cellSize), "The grid must be between 1 and 1024 cells across.");
        if (!float.IsFinite(rotation))
            throw new ArgumentOutOfRangeException(nameof(rotation));
        if (manager.CurrentGround is not { } mesh)
            return null;
        var size = 2 * (int)half;
        var origin = new PointLocator.SampleFrame(new(center.X, center.Z), rotation).World(-half * cellSize, -half * cellSize);
        var frame = new PointLocator.SampleFrame(origin, rotation);
        return (origin, size, await Task.Run(() => mesh.Locator.SampleFloors(frame, size, cellSize, center.Y, token), token));
    }

    internal bool? IsLandable(Vector3 point) =>
        IsReady && manager.IsCurrentMeshReady && manager.GroundLanding()?.Invoke(point) is { Known: true } result ? result.Point != null : null;

    internal async Task<MeasuredPath?> FirstFlightAsync(Vector3 start, Vector3[] goals, CancellationToken token)
    {
        using var part = PlanningWatch.Part("flight searches to several points");
        return await manager.FirstFlightAsync(start, goals, token).ConfigureAwait(false);
    }
    internal Vector3? DiveVistaGoal(Vector3 center, float radius)
    {
        if (!manager.IsCurrentMeshReady || manager.Dive is not { } water || !water.Divable(center)) return null;
        var volume = manager.CurrentMap?.Volume ?? throw new InvalidOperationException("The dive volume is unavailable.");
        return Navigation.NavVolume.VoxelSearch.OpenPointInSphere(volume, center, radius, water.Divable)
            ?? throw new InvalidOperationException("No open water was found inside the vista.");
    }

    internal bool CanSampleArea(uint territory) => IsReady &&
        (manager.Ground is not { } ground || !NavigationPreferences.Current.GroundMeshWanted(territory) ||
         ground.WalkSnapshot(manager.CurrentKey)?.Territory == territory || ground.GenerationState == BuildState.Failed);

    internal void SetVistaTargets(Vector3[]? targets) => manager.VistaTargets = targets;

    internal void SetVistaCrossing(Navigation.Terrain.GroundRoutes.GroundCrossing? crossing) =>
        manager.ActiveVistaCrossing = crossing;

    internal async Task<Navigation.Terrain.GroundRoutes.VistaLanding[]?> VistaLandings(Vector3[] targets, Vector4 area, CancellationToken token)
    {
        var map = manager.CurrentMap;
        var building = manager.Ground?.GenerationState == BuildState.Busy;
        var result = await manager.VistaLandings(targets, area, token).ConfigureAwait(false);
        if (!building || result is null || result is [{ Crossing: null }, ..]) return result;
        while (ReferenceEquals(map, manager.CurrentMap) && manager.Ground?.GenerationState == BuildState.Busy && !manager.BuildStalled)
            await Task.Delay(250, token).ConfigureAwait(false);
        if (!ReferenceEquals(map, manager.CurrentMap))
            throw new InvalidOperationException("The map changed while building the vista approach.");
        return await manager.VistaLandings(targets, area, token).ConfigureAwait(false);
    }

    public bool IsPathRunning => follower.Waypoints.Count != 0;
    /// <summary>It got stuck in one place too often and flies past it, so nothing else may start, dismount or stop the character.</summary>
    internal bool FlyingOut => follower.FlyingOut || movement.FlyingOut;
    /// <param name="mayFly">Whether the trip that is running allows mounting and flying, or null without a trip.</param>
    internal void SetWayOut(Func<bool?> mayFly, Action mount) => (follower.TripMayFly, follower.MountUp) = (mayFly, mount);
    internal bool UseJumps { set => follower.UseJumps = value; }
    internal bool WaitingForSprint => follower.WaitingForSprint;
    public bool IsSimplePathfindInProgress => movement.TaskInProgress;

    internal string DescribeRouteCache()
    {
        var archive = manager.Ground?.Archive;
        var ground = archive != null && archive.Territory == Svc.ClientState.TerritoryType
            ? $"{Path.GetFileName(archive.FileName)}, scene {archive.Scene:X16}, transfers {archive.JumpScene:X16}"
            : HasWalkingMap ? "Ready to walk, still being finished" : "No walking map yet";
        return $"Layout: {manager.CurrentKey}\n" +
            $"Ground: {ground} (writer format {ZoneFile.Format}, builder {BuilderHash.Version})\n" +
            $"Flight: {Path.GetFileName(manager.FlightFile) ?? "No flight archive"} (format {TerritoryMap.Version}, customization {manager.CurrentMap?.CustomizationVersion})";
    }

    public Vector3? FindMapFlagFloor(Vector3 position) => FindLandableFloor(position with { Y = 1024f }, 5f);
    internal Vector3? FindMapDestinationFloor(Vector3 position, bool allowUnreachable = false) =>
        manager.FindMapDestinationFloor(position, allowUnreachable);

    internal async Task<bool> WaitForLandingMeshAsync(uint territory, CancellationToken token)
    {
        var mesh = manager.Ground?.WalkSnapshot(manager.CurrentKey) ??
            await Svc.Framework.Run(() => manager.WalkSnapshotAsync(token), token).ConfigureAwait(false);
        return mesh != null && WorldTravel.TerritoryAccess.AreEquivalent(mesh.Territory, territory);
    }

    internal Vector3? FindLandableFloor(Vector3 position, float halfExtentXZ) =>
        manager.FindPointOnFloor(position, halfExtentXZ, allowUnreachable: false);
    /// <summary>Only ground that can be reached from where one arrives in the zone.</summary>
    internal Vector3? FindReachableGround(Vector3 position, float halfExtentXZ, float halfExtentY) =>
        manager.FindNearestPointOnMesh(position, halfExtentXZ, halfExtentY, allowUnreachable: false);

    internal Vector3? FindWalkableInteractionPoint(Vector3 from, Vector3 target) =>
        Ground?.WalkSnapshot(manager.CurrentKey) is { } mesh
            ? Navigation.Terrain.GroundRoutes.WalkableInteractionPoint(mesh.World, mesh.Locator, from, target, WalkingPathValidation.ApproachHeight)
            : null;

    internal Vector3? FindNearbyGround(Vector3 position, float halfExtentXZ = 0.75f, float halfExtentY = 1.5f) =>
        manager.FindNearestPointOnMesh(position, halfExtentXZ, halfExtentY);

    public bool PathfindAndMoveTo(Vector3 destination, bool fly, bool rideAround = false) =>
        rideAround ? movement.RideAround(destination) : movement.MoveTo(destination, fly);
    public void StopMovement() => movement.Stop();
    public bool MoveTo(Vector3 destination, bool fly) => MoveTo([destination], fly);

    public bool MoveTo(List<Vector3> waypoints, bool fly, bool retry = true) =>
        StartPath(waypoints, fly, retry && waypoints is MeasuredPath);

    private bool StartPath(List<Vector3> waypoints, bool fly, bool retry)
    {
        if (movement.TaskInProgress || !IsReady || waypoints.Count == 0) return false;
        List<Waypoint> route;
        if (waypoints is MeasuredPath measured)
        {
            if (!IsCurrent(measured)) return false;
            route = measured.Route;
            if (!measured.Apply()) return false;
        }
        else
            route = waypoints.ConvertAll(static point => new Waypoint(point));
        return movement.FollowDirect(route, !fly, retry) && follower.Follows(route);
    }

    internal async Task FollowNpcAsync(uint baseId, float minDistance, float maxDistance, CancellationToken token,
        ulong objectId = 0, bool approach = false)
    {
        if (objectId == 0) ArgumentOutOfRangeException.ThrowIfZero(baseId);
        var range = new FollowRange(minDistance, maxDistance);
        var territory = await Svc.Framework.RunOnFrameworkThread(() => Svc.ClientState.TerritoryType).WaitAsync(token);
        ulong? instance = null;
        Vector3 playerPosition = default;

        Vector3? Target()
        {
            token.ThrowIfCancellationRequested();
            if (territory != Svc.ClientState.TerritoryType || Svc.Objects.LocalPlayer is not { } player)
                throw new InvalidOperationException("The player left the follow territory.");

            playerPosition = player.Position;
            Vector3? nearest = null;
            ulong? selected = null;
            var distance = float.PositiveInfinity;
            foreach (var obj in Svc.Objects)
            {
                if (objectId != 0 ? obj.GameObjectId != objectId :
                    obj.BaseId != baseId || obj.ObjectKind is not (ObjectKind.EventNpc or ObjectKind.BattleNpc)) continue;
                var d = Vector3.Distance(playerPosition, obj.Position);
                if (obj.GameObjectId != instance && d >= distance) continue;
                nearest = obj.Position;
                selected = obj.GameObjectId;
                distance = d;
                if (obj.GameObjectId == instance) break;
            }
            if (objectId != 0 && selected == null)
            {
                if (IsPathRunning || movement.ReplacingAny) movement.Stop();
                throw new RouteFailure("TargetNotLoaded", $"Object {objectId} is no longer loaded.");
            }
            instance = selected;
            return range.Pursue(distance) ? nearest : null;
        }

        // It may stand somewhere no way leads to, but only for a moment.
        const int mostShort = 10;
        var fellShort = 0;
        while (true)
        {
            if (await Svc.Framework.RunOnFrameworkThread(Target).WaitAsync(token) is not { } goal)
            {
                if (approach) return;
                fellShort = 0;
                await Task.Delay(100, token);
                continue;
            }

            bool arrived;
            try
            {
                arrived = await TryFollowAsync(territory, [goal], false, true, token,
                    () => Target() is not { } current || FollowRange.ShouldReplan(playerPosition, goal, current));
            }
            catch (RouteFailure failure) when (failure.Code == "NoRoute" && fellShort < mostShort)
            {
                arrived = false;
            }
            fellShort = arrived ? 0 : fellShort + 1;
            if (fellShort > mostShort) throw NoWayToTheEnd();
            await Task.Delay(arrived ? 50 : 500, token);
        }
    }

    /// <summary>For planning a whole trip. Waiting for the map of the zone to be built does not count.</summary>
    internal static readonly TimeSpan PlanningLimit = TimeSpan.FromSeconds(90);
    /// <summary>In the air it can still land and plan again from there, so that comes sooner.</summary>
    internal static readonly TimeSpan AirbornePlanningLimit = TimeSpan.FromSeconds(40);

    /// <summary>Plans with a limit, and records it as a problem when it takes long.</summary>
    /// <returns>Whether it finished in time, the result, and which part took the most time.</returns>
    internal async Task<(bool Finished, T? Result, string Longest)> PlanWithLimitAsync<T>(uint territory, Vector3 start, Vector3? goal, string destination,
        TimeSpan limit, Func<CancellationToken, Task<T>> plan, CancellationToken token)
    {
        var watch = new PlanningWatch();
        string? reported = null;
        var next = ProblemLog.SlowPlanningSeconds;
        var recorded = false;
        var result = "failed";
        try
        {
            var (finished, planned) = await watch.RunAsync(plan, limit, () => Svc.Framework.RunOnFrameworkThread(Tick), token).ConfigureAwait(false);
            result = !finished ? $"ended after the limit of {limit.TotalSeconds:F0} s" : planned is false or null or System.Collections.ICollection { Count: 0 } ? "no route found" : "route found";
            return (finished, planned, watch.Parts() is [var longest, ..] ? longest.Name : "unknown");
        }
        catch (OperationCanceledException)
        {
            result = "stopped from outside";
            throw;
        }
        finally
        {
            _ = Svc.Framework.RunOnFrameworkThread(() => follower.TripPlanning = null);
            if (recorded)
                _ = Svc.Framework.RunOnFrameworkThread(() => follower.LogPlanningEnd(
                    FormattableString.Invariant($"{result}, {watch.Seconds:F0} s"), watch.Parts()));
        }

        bool Tick()
        {
            // Without the map of this zone, everything waits for it.
            var status = MeshStatus();
            var waits = status is { IsBuilding: true, GroundReady: false } && Svc.ClientState.TerritoryType == territory;
            var running = watch.Running;
            follower.TripPlanning = PlanningWatch.Describe(running?.Name, watch.Seconds, waits ? status.Progress : null);
            if (watch.Seconds < next) return !waits;
            var what = waits ? FormattableString.Invariant($"waiting for the map of the zone, {MathF.Max(0, status.Progress):P0} done")
                : running is { } part ? FormattableString.Invariant($"{part.Name}, for {part.Seconds:F0} s") : "between two parts";
            next += ProblemLog.SlowPlanningSeconds;
            if (reported == what) return !waits;
            reported = what;
            recorded = true;
            Svc.Log.Information("Planning to {Destination:l} has taken {Seconds:F0} s: {What:l}", destination, watch.Seconds, what);
            follower.LogSlowPlanning(territory, start, goal, destination, watch.Seconds, what);
            return !waits;
        }
    }

    private static RouteFailure NoWayToTheEnd() => new("NoRoute", "The walkable area ends before the target.");

    internal async Task FollowAsync(uint territory, Vector3[] points, bool fly, bool plan, CancellationToken token)
    {
        if (!await TryFollowAsync(territory, points, fly, plan, token)) throw NoWayToTheEnd();
    }

    /// <returns>False when it got as close as it can, but not to the target.</returns>
    private async Task<bool> TryFollowAsync(uint territory, Vector3[] points, bool fly, bool plan, CancellationToken token,
        Func<bool>? stopEarly = null)
    {
        Vector3 Origin()
        {
            token.ThrowIfCancellationRequested();
            if (territory != Svc.ClientState.TerritoryType || !IsReady || !manager.IsCurrentMeshReady || Svc.Objects.LocalPlayer is not { } player)
                throw new InvalidOperationException("The local map or player is no longer available.");
            return player.Position;
        }

        if (fly)
            for (var deadline = DateTime.UtcNow.AddSeconds(FlightRules.MountGap);
                 await Svc.Framework.RunOnFrameworkThread(() => RouteFollower.LacksMount(Origin(), points[^1])).WaitAsync(token);
                 await Task.Delay(50, token))
                if (DateTime.UtcNow > deadline) throw new InvalidOperationException("Flying needs a mount.");
        if (!plan) return await WalkAsync([.. points]) is not (true, _);

        var gates = fly ? null : new GateWait();
        var jumps = new JumpWait();
        var gaps = new GapCrossing.Tries();
        var goal = points[0];
        for (var changes = 0; ;)
        {
            var start = await Svc.Framework.RunOnFrameworkThread(Origin).WaitAsync(token);
            var collision = manager.Ground?.CollisionVersion();
            var map = manager.Ground?.WalkSnapshot(manager.CurrentKey);
            var approach = manager.HasDutyGates && gates?.MayApproach(collision) == true;
            var (finished, path, longest) = await PlanWithLimitAsync(territory, start, goal, "", PlanningLimit,
                stop => Pathfind(start, goal, fly, stop, walkOnly: !fly && !follower.UseJumps, approachGate: approach), token);
            if (!finished || path == null)
                throw new RouteFailure("NoRoute", $"No local path was found within {PlanningLimit.TotalSeconds:F0} seconds. Most of the time went into {longest}.");
            if (path is MeasuredPath { Count: 0, Route: LateRoute late }) throw new RouteFailure("NoRoute", $"{late.Reason}.");
            if (path.Count == 0)
            {
                if (await Svc.Framework.RunOnFrameworkThread(() => stopEarly?.Invoke() == true).WaitAsync(token)) return true;
                if (gates != null && (await OpensAsync(gates, collision, map) ||
                        await IsOnGroundAsync() && gates.MayIgnore() && (await Svc.Framework.RunOnFrameworkThread(manager.IgnoreClosedGates).WaitAsync(token) ||
                            manager.MissesJumps && await OpensAsync(gates, collision, map)))) continue;
                if (gates != null && await CrossGapAsync(start)) continue;
                var why = fly ? "" : await Task.Run(() => manager.ExplainNoWalk(start, goal), token);
                throw new RouteFailure("NoRoute", $"No local path reaches the target. {why}".TrimEnd());
            }

            var toGate = path is MeasuredPath { Route: GroundRoute { GateDestination: not null } };
            if (toGate)
            {
                // From there it is planned again here, so the route itself must not go on.
                ((GroundRoute)((MeasuredPath)path).Route).GateDestination = null;
                gates!.Approach(collision);
            }
            gates?.Pause();
            jumps.Reset();
            // While a gate opens the map can change between planning and walking.
            var metGate = false;
            if (await WalkAsync(path, () => gates != null && manager.HasDutyGates && changes++ < MostChanges &&
                    !ReferenceEquals(collision, manager.Ground?.CollisionVersion()), () => metGate = gates != null && changes++ < MostChanges) is not { } walked)
            {
                // The gate counts as closed again, and the map has to know that before there can be another way.
                if (metGate) await OpensAsync(gates!, collision, null);
                continue;
            }
            if (!toGate || walked.Stopped) return !walked.FellShort;
        }

        // Leaving out gates doesn't help when the map has no ground there.
        async Task<bool> IsOnGroundAsync() => await Svc.Framework.RunOnFrameworkThread(() =>
            FindNearbyGround(Origin(), 3, 5) != null && FindNearbyGround(goal, 3, 5) != null).WaitAsync(token);

        // Null when the map changed before it could start, or when it ran into a gate.
        async Task<(bool FellShort, bool Stopped)?> WalkAsync(List<Vector3> path, Func<bool>? mapChanged = null, Func<bool>? metGate = null)
        {
            var stopped = false;
            var changed = false;
            var cursor = await Svc.Framework.RunOnFrameworkThread(() =>
            {
                Origin();
                if (stopEarly?.Invoke() == true)
                {
                    stopped = true;
                    return null;
                }
                if (IsPathRunning || !StartPath(path, fly, false))
                {
                    if (!IsPathRunning && mapChanged?.Invoke() == true)
                    {
                        changed = true;
                        return null;
                    }
                    throw new InvalidOperationException("Could not start the local path.");
                }
                follower.Cursor.AllowStallRetry = false;
                follower.Cursor.SuppliedPath = !plan;
                return follower.Cursor;
            }).WaitAsync(token);

            if (changed) return null;
            if (cursor is null) return (false, stopped);
            while (await Svc.Framework.RunOnFrameworkThread(() =>
            {
                token.ThrowIfCancellationRequested();
                // After getting stuck, another route takes over on the way to the same goal.
                while (cursor.Successor is { } next) cursor = next;
                if (cursor.Count == 0) return false;
                if (territory != Svc.ClientState.TerritoryType && (ReferenceEquals(cursor, follower.Cursor) || movement.Replacing(cursor)))
                    movement.Stop();
                if (!ReferenceEquals(cursor, follower.Cursor) && !movement.Replacing(cursor))
                {
                    if (cursor.MetGate && metGate?.Invoke() == true)
                    {
                        changed = true;
                        return false;
                    }
                    if (cursor.EndedByInput) throw new TakenOver();
                    throw new InvalidOperationException("Local movement ended before arrival.");
                }
                if (stopEarly?.Invoke() != true) return true;
                movement.Stop();
                stopped = true;
                return false;
            }).WaitAsync(token))
                await Task.Delay(50, token);
            return changed ? null : (cursor.FellShort, stopped);
        }

        // Without any other way, over a small gap that only the map has. Afterwards it is planned again from there.
        async Task<bool> CrossGapAsync(Vector3 start)
        {
            if (stopEarly != null) return false;
            var (allowed, mayJump) = await Svc.Framework.RunOnFrameworkThread(() =>
            {
                var jumping = follower.UseJumps && NavigationPreferences.Current.Ground.AllowJumps;
                return (!manager.MissesJumps && (manager.HasDutyGates || jumping) &&
                    !Svc.Condition.Any(ConditionFlag.InFlight, ConditionFlag.Swimming, ConditionFlag.Diving), jumping);
            }).WaitAsync(token);
            if (!allowed || await Task.Run(() => manager.FindGap(start, goal,
                    (from, to) => (mayJump || to.Y - from.Y <= GapCrossing.StepHeight) && gaps.May(from, to), token), token) is not var (near, far)) return false;
            gaps.Add(near, far);
            Svc.Log.Information("No way to {Goal}, trying to go over a gap in the map from {From} to {To}", goal, near, far);
            NavigationRecording.Active?.Record("Gap in the map", $"{near} -> {far}");
            try
            {
                if (Vector3.Distance(start, near) > 1)
                {
                    var path = await Pathfind(start, near, false, token, walkOnly: true);
                    if (path.Count == 0) return true;
                    // When something changes on the way there may be a real one now.
                    if (await WalkAsync(path, static () => true, static () => true) is null) return true;
                }
                await CrossAsync(near, far);
            }
            catch (InvalidOperationException e) when (e is not TakenOver)
            {
                Svc.Log.Information("Could not go over the gap: {Reason:l}", e.Message);
            }
            return true;
        }

        async Task CrossAsync(Vector3 near, Vector3 far)
        {
            // It doesn't always stand right where the gap was looked at.
            var from = await Svc.Framework.RunOnFrameworkThread(Origin).WaitAsync(token);
            if (Vector3.Distance(from, near) > 0.3f && !await Task.Run(() => manager.IsSafeGap(from, far), token))
            {
                Svc.Log.Information("The gap is not safe to go over from {Position}", from);
                return;
            }
            var crossing = new GapCrossing(far);
            RouteCursor? cursor = null;
            while (await Svc.Framework.RunOnFrameworkThread(() =>
            {
                var position = Origin();
                if (cursor == null)
                {
                    if (Vector3.Distance(position, near) > 2 || IsPathRunning || !StartPath([far], false, false)) return false;
                    cursor = follower.Cursor;
                    (cursor.AllowStallRetry, cursor.SuppliedPath) = (false, true);
                }
                else if (cursor.EndedByInput) throw new TakenOver();
                else if (!ReferenceEquals(cursor, follower.Cursor) || cursor.Count == 0) return false;
                switch (crossing.Observe(position, Svc.Condition[ConditionFlag.Jumping], DateTime.UtcNow))
                {
                    case GapCrossing.Step.Jump:
                        MotionDriver.UseAction(2);
                        return true;
                    case GapCrossing.Step.Walk:
                        return true;
                    case var end:
                        Svc.Log.Information(end == GapCrossing.Step.Arrived ? "Got over the gap to {Position}" : "Did not get over the gap, at {Position}", position);
                        movement.Stop();
                        return false;
                }
            }).WaitAsync(token))
                await Task.Delay(50, token);
        }

        // Many gates open after a fight, and the ring at the entrance once everyone is there.
        // The map it was planned on is given when a missing jump may be the reason, too.
        async Task<bool> OpensAsync(GateWait gates, object? collision, object? map)
        {
            var logged = false;
            try
            {
                while (true)
                {
                    var state = await Svc.Framework.RunOnFrameworkThread<bool?>(() =>
                    {
                        Origin();
                        if (stopEarly?.Invoke() == true || !ReferenceEquals(collision, manager.Ground?.CollisionVersion())) return true;
                        if (map != null && manager.HasDutyGates)
                        {
                            var (now, changed) = (DateTime.UtcNow, !ReferenceEquals(map, manager.Ground?.WalkSnapshot(manager.CurrentKey)));
                            if (jumps.Waits(manager.MissesJumps, follower.UseJumps, now))
                            {
                                if (jumps.SearchesAgain(changed, now)) return true;
                                // A gate is less likely to be the reason, but not for minutes.
                                if (jumps.IsFirst(now)) gates.Pause();
                                else if (!gates.Ignored && !WaitsForGate()) return false;
                                manager.ExpediteGateCheck();
                                follower.TripPlanning = "Waiting for the jumps of the map";
                                if (!logged) Svc.Log.Information("No way to {Goal} yet, waiting for the jumps of the map", goal);
                                logged = true;
                                return null;
                            }
                            // The last ones came after the search began.
                            if (changed && !manager.MissesJumps) return true;
                        }
                        if (!manager.HasDutyGates || !WaitsForGate()) return false;
                        manager.ExpediteGateCheck();
                        follower.TripPlanning = "Waiting for a gate to open";
                        if (!logged) Svc.Log.Information("No way to {Goal} yet, waiting for a gate to open", goal);
                        logged = true;
                        return null;
                    }).WaitAsync(token);
                    if (state is { } result) return result;
                    await Task.Delay(100, token);
                }
            }
            finally
            {
                if (logged) _ = Svc.Framework.RunOnFrameworkThread(() => follower.TripPlanning = null);
            }

            bool WaitsForGate() => gates.Waits(Svc.Condition[ConditionFlag.InCombat], DateTime.UtcNow, Svc.DutyState.IsDutyStarted, manager.HasNothingClosed);
        }
    }

    private const int MostChanges = 5;

    public async Task<List<Vector3>> Pathfind(Vector3 from, Vector3 to, bool fly, CancellationToken cancellationToken,
        uint exitRangeId = 0, bool walkOnly = false, bool toInteraction = false, bool approachGate = false, float maxDrop = 0)
    {
        using var part = PlanningWatch.Part(fly ? "a flight search" : "a walking search");
        var origin = new PathQueryOrigin();
        DateTime meshWait = default;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var pending = await Svc.Framework.RunOnFrameworkThread<Task<List<Vector3>>?>(RouteMetrics.Timed<Task<List<Vector3>>?>(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var scene = manager.CurrentMap;
                    origin.Check(Svc.ClientState.TerritoryType, scene == null ? null : manager.CurrentKey);
                    if (scene == null) CheckMeshWait(ref meshWait);
                    return scene == null ? null : Measure(scene);
                })).WaitAsync(cancellationToken).ConfigureAwait(false);
                if (pending != null)
                {
                    var path = await pending.ConfigureAwait(false);
                    if (path is MeasuredPath { Route: GroundRoute { SprintIsLastResort: true } } && SprintWaitFilter.Skip()) path = [];
                    RouteMetrics.Current.Value?.Search(path.Count != 0);
                    return path;
                }
            }
            catch (Exception ex) when (PathQueryCancellation.IsCancellation(ex))
            {
                if (cancellationToken.IsCancellationRequested ||
                    await Svc.Framework.RunOnFrameworkThread(() => IsReady).WaitAsync(cancellationToken).ConfigureAwait(false))
                    throw PathQueryCancellation.ForRoute(ex, cancellationToken);
            }
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        async Task<List<Vector3>> Measure(object scene)
        {
            var pending = toInteraction ? manager.QueryInteractionPath(from, to, exitRangeId, cancellationToken) :
                walkOnly && maxDrop > 0 && exitRangeId == 0 && !approachGate ? manager.QueryWalkingPath(from, to, maxDrop, cancellationToken) :
                exitRangeId == 0 && (!walkOnly || approachGate) ? manager.QueryOwnGroundPath(from, to, fly, cancel: cancellationToken,
                    approachGate: approachGate, useJumps: !walkOnly) :
                manager.QueryPath(from, to, flying: exitRangeId != 0, externalCancel: cancellationToken, exitRangeId: exitRangeId);
            var route = await pending.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new MeasuredPath(route, scene);
        }
    }
}
