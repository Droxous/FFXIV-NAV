using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using System;
using System.Numerics;

namespace MappingTheRealm.Navigation.Movement;

// Getting unstuck on foot and on a ground mount: walk back the way the character came, then ask for a route
// around that place. The current route stays in place meanwhile, so callers still see a move in progress.
public sealed partial class RouteFollower
{
    // A new route this soon after the last one continues the same attempt to get somewhere.
    private const long SameAttemptMs = 1000;
    private const long CircleRefreshMs = 10_000;

    private readonly StuckDetector stuck = new();
    private readonly WalkedTrail trail = new();
    private readonly TroubleMemory memory;
    private StuckSpots spots => memory.Places;
    private BackWalk? back;
    private Vector3 stuckAt;
    private long moveId;
    private long triedAt;
    /// <param name="Takeoff">Position in the map, for a jump that comes from there.</param>
    private readonly record struct RouteJump(GroundTransfer Transfer, Vector3 Takeoff, Vector3 Landing);
    // The jump it is making, until it is back on the ground.
    private RouteJump? left;
    private readonly JumpWatch jumpWatch = new();
    private GroundTransfer? blamed;
    private (uint Territory, long At) circlesFor;

    /// <summary>The character walked back from where the given route got stuck and needs a new one.</summary>
    internal event Action<RouteCursor>? OnSteppedBack;
    /// <summary>A route ended before its goal and nothing tries to go on. Gets the reason.</summary>
    internal event Action<string>? OnGaveUp;
    internal StuckCircle[] LatestStuckPlace => spots.Latest;

    private static bool Any(params ReadOnlySpan<ConditionFlag> flags)
    {
        foreach (var flag in flags)
            if (Svc.Condition[flag]) return true;
        return false;
    }

    private static bool OnGround => !Riding && !Any(ConditionFlag.InFlight, ConditionFlag.Diving, ConditionFlag.Swimming,
        ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51);

    // Standing still is expected here, or walking back would interrupt something.
    private static bool Held => TerritoryNavigation.InCutscene || Any(ConditionFlag.Casting, ConditionFlag.Casting87,
        ConditionFlag.Occupied, ConditionFlag.Occupied30, ConditionFlag.Occupied33, ConditionFlag.Occupied38, ConditionFlag.Occupied39,
        ConditionFlag.OccupiedInEvent, ConditionFlag.OccupiedInQuestEvent, ConditionFlag.MountOrOrnamentTransition,
        ConditionFlag.Unconscious);

    private void RecordTrail(in MotionFrame frame)
    {
        var zone = Svc.ClientState.TerritoryType;
        if (zone != circlesFor.Territory)
        {
            trail.Clear();
            flown.Clear();
            left = null;
            GroundMovement.Live.Speed.Reset();
        }
        if (zone != circlesFor.Territory || frame.Timestamp - circlesFor.At > CircleRefreshMs) RefreshStuckCircles(frame.Timestamp);
        seen = frame.Position;
        var (at, seconds) = (frame.Position, frame.Seconds);
        Log(() => problems.Observe(zone, at, route.Count > 0 || back != null || flyBack != null, seconds, DateTime.UtcNow));
        JudgeJump(frame);
        var walking = OnGround && !frame.Jumping;
        GroundMovement.Live.Speed.Observe(frame.Position, frame.Seconds, walking && !frame.Sprinting && !frame.Jogging &&
            !Any(ConditionFlag.Mounted, ConditionFlag.BeingMoved, ConditionFlag.MountOrOrnamentTransition));
        trail.Observe(frame.Position, frame.Seconds, walking);
        flown.Observe(frame.Position, frame.Seconds, Airborne);
        if (!walking || !spots.Walked(zone, frame.Position)) return;
        Svc.Log.Information("Got through a place at {Position} where it was stuck before, forgetting it", frame.Position);
        SaveMemory();
    }

    private void SaveMemory()
    {
        memory.Save(DateTime.UtcNow);
        RefreshStuckCircles(circlesFor.At);
    }

    internal void ForgetTrouble(uint? zone)
    {
        memory.Clear(zone);
        SaveMemory();
    }

    /// <summary>Starts to watch the jumps whose takeoff the route goes past.</summary>
    private void NoteJumps(int count)
    {
        for (var i = route.Index; i < route.Index + count; i++) NoteTakeoff(i);
    }

    private void NoteTakeoff(int index)
    {
        if (JumpAt(index) is not { } jump) return;
        left = jump;
        jumpWatch.Left(route.Source[index].Position, route.Source[index + 1].Position);
    }

    private bool OnFloorOf(Vector3 landing, Vector3 position) =>
        territory.Ground?.WalkSnapshot(territory.CurrentKey) is { } mesh &&
        GroundRoutes.CanWalk(mesh.World, mesh.Locator, position, landing, false);

    private RouteJump? JumpAt(int index)
    {
        if (index < 0 || index + 1 >= route.Source.Count || route.Source[index].Transfer is not { Kind: not TransferKind.Link } transfer) return null;
        var (takeoff, landing) = (route.Source[index].Position, route.Source[index + 1].Position);
        // Riding or sprinting changes the points in the route, but the map is where it has to be recognised.
        if (transfer.Tile >= 0 && (route.Source as GroundRoute)?.Snapshot is { } mesh && transfer.Tile < mesh.World.Tiles.Count &&
            mesh.World.Tiles[transfer.Tile].Transfers is var known && transfer.Index < known.Count &&
            Vector3.Distance(known.Takeoff[transfer.Index], takeoff) < 5)
            (takeoff, landing) = (known.Takeoff[transfer.Index], known.Landing[transfer.Index]);
        return new(transfer, takeoff, landing);
    }

    private void JudgeJump(in MotionFrame frame)
    {
        if (left is not { } jump) return;
        if (!OnGround) jumpWatch.End();
        var result = jumpWatch.Observe(frame.Position, !frame.Jumping, frame.Seconds);
        if (jumpWatch.Active) return;
        left = null;
        if (result == JumpResult.Worked)
        {
            var proven = memory.Worked.Worked(circlesFor.Territory, jump.Takeoff, jump.Landing, DateTime.UtcNow);
            if (proven) provenChanged = true;
            if (memory.Jumps.Worked(circlesFor.Territory, jump.Takeoff, jump.Landing) || proven) SaveMemory();
        }
        if (result != JumpResult.TooLow) return;
        Svc.Log.Information("Came down at {Position}, below the landing at {Landing}", frame.Position, jump.Landing);
        Remember(jump, "landed too low");
        if (route is { Count: > 0, CanRetry: true } && route.Source.Exists(w => ReferenceEquals(w.Transfer, jump.Transfer)))
            Fail(TransferOutcome.OffLevel, jump.Transfer);
    }

    /// <summary>Remembers a jump that failed, by default the one that the character just made.</summary>
    /// <returns>Whether there was a jump.</returns>
    private bool RememberFailedJump(GroundTransfer? failed, string? why, bool blame = true)
    {
        if ((failed != null ? JumpAt(route.Source.FindIndex(w => ReferenceEquals(w.Transfer, failed)))
            : activeWalkOff != null ? JumpAt(route.Index) : left) is not { } jump) return false;
        Remember(jump, why, blame);
        return true;
    }

    /// <param name="blame">Whether to avoid the jump from now on, because it is the reason.</param>
    private void Remember(RouteJump jump, string? why, bool blame = true)
    {
        // Someone or something else decided where it went.
        var excused = !MovementAllowed || driver.UserInput || Held || Svc.Condition[ConditionFlag.InCombat];
        var known = ReferenceEquals(blamed, jump.Transfer);
        if (!excused && !known)
            LogTrouble(FormattableString.Invariant($"{jump.Transfer.Plan.Kind} from {jump.Takeoff:F1} to {jump.Landing:F1} failed: {why ?? "unknown"}"));
        if (!blame) return;
        left = null;
        jumpWatch.End();
        if (excused || known) return;
        blamed = jump.Transfer;
        Svc.Log.Information("Remembering the failed jump from {Takeoff} to {Landing}", jump.Takeoff, jump.Landing);
        memory.Jumps.Failed(circlesFor.Territory, jump.Takeoff, jump.Landing, DateTime.UtcNow);
        provenChanged |= memory.Worked.Failed(circlesFor.Territory, jump.Takeoff, jump.Landing);
        SaveMemory();
    }

    private bool provenChanged = true;

    private void RefreshStuckCircles(long timestamp)
    {
        // It keeps the ids of the jumps, so it only changes when it has to.
        if (provenChanged || circlesFor.Territory != Svc.ClientState.TerritoryType)
            territory.Proven = memory.Worked.In(Svc.ClientState.TerritoryType, DateTime.UtcNow);
        provenChanged = false;
        circlesFor = (Svc.ClientState.TerritoryType, timestamp);
        territory.StuckCircles = spots.Active(circlesFor.Territory, DateTime.UtcNow);
        territory.FailedJumps = memory.Jumps.Avoided(circlesFor.Territory, DateTime.UtcNow);
    }

    private bool CanStepBack(in MotionFrame frame) =>
        NavigationPreferences.Current.Movement.RetryOnStall && MovementAllowed && route.Planar && !route.InVolume &&
        !route.ArrivalYaw.HasValue && !transfers.Busy && !frame.Jumping && !driver.UserInput && OnGround && !Held;

    /// <summary>True after about two seconds of trying to walk without getting closer to the end of the route.</summary>
    private bool MadeNoProgress(in MotionFrame frame, in TransferFrame step, bool walking)
    {
        if (!walking || !NavigationPreferences.Current.Movement.StopOnStall || step.Active || step.FineApproach || transfers.WaitingForSprint ||
            Svc.Condition[ConditionFlag.InCombat] || route[0].Type is not (WaypointKind.Default or WaypointKind.None or WaypointKind.Unlandable) ||
            !CanStepBack(frame))
        {
            stuck.Reset();
            return false;
        }
        triedAt = Environment.TickCount64;
        // The small sidestep moves away from the route on purpose.
        if (detour.HasValue) return false;

        var position = frame.Position;
        var remaining = 0f;
        foreach (ref readonly var point in route.Remaining)
        {
            remaining += Horizontal(position, point.Position);
            position = point.Position;
        }
        return stuck.Observe(remaining, frame.Seconds);
    }

    private void WatchNewRoute()
    {
        // Following a moving target replans often. That must not start the two seconds over every time.
        if (Environment.TickCount64 - triedAt <= SameAttemptMs) stuck.NewRoute();
        else stuck.Reset();
    }

    /// <summary>Starts walking back, or gives up after too many tries. False when this is not a case for walking back.</summary>
    private bool BeginStepBack(in MotionFrame frame, Vector3 target)
    {
        if (!CanStepBack(frame)) return false;
        var position = frame.Position;
        var heading = new Vector2(target.X - position.X, target.Z - position.Z);
        // Something at the edge kept it from dropping down.
        if (left is { } jump && !jumpWatch.Reached(position)) Remember(jump, "something held it at the edge");
        var distance = spots.Hit(Svc.ClientState.TerritoryType, position, heading, moveId, DateTime.UtcNow);
        SaveMemory();
        stuck.Reset();
        progress.ResetStall();
        if (distance is not { } far)
        {
            Svc.Log.Warning("Stuck at {Position} on the way to {Goal}: giving up", position, route.ReplanGoal);
            LogTrouble("stuck again", target);
            GiveUp("stuck");
            return true;
        }

        var way = trail.Back(position, far);
        if ((way.Count == 0 || Horizontal(way[^1], position) < StepAway.Enough) && FreeGroundBehind(position, heading) is { } free) way = [free];
        if (territory.Blocked(position, way.ConvertAll(p => new Waypoint(p)), false)) way.Clear();
        Svc.Log.Information("Stuck at {Position} on the way to {Goal}: walking back {Distance} yalms over {Count} points",
            position, route.ReplanGoal, far, way.Count);
        NavigationRecording.Active?.Record("Walking back", $"{far} yalms from {position}");
        LogTrouble(FormattableString.Invariant($"stuck, walks back up to {far:F1} yalms"), target);
        stuckAt = position;
        ResetDetour();
        back = new(way);
        return true;
    }

    private Vector3? FreeGroundBehind(Vector3 position, Vector2 heading)
    {
        if (territory.Ground is not { } ground || ground.WalkSnapshot(territory.CurrentKey) is not { } mesh) return null;
        var extent = new Vector3(4);
        return StepAway.Find(mesh.Locator, ground.Collision(new(position - extent, position + extent)), position, heading, point =>
        {
            Waypoint[] path = [new(position), new(point)];
            return territory.Query?.CrossedExitRange(path, point) == null && territory.Query?.UnwantedRide(path, point) == null;
        });
    }

    private void StepBack(in MotionFrame frame, BackWalk way)
    {
        if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput)
        {
            Stop();
            return;
        }
        lastPosition = frame.Position;
        if (frame.Jumping)
        {
            driver.Idle(frame.Position);
            return;
        }
        if (OnGround && !Held && MovementAllowed && way.Next(frame.Position, frame.Seconds) is { } target)
        {
            driver.Apply(frame.Position, target, WalkToggle.Off, true, allowTakeoff: false, allowCameraAlignment: false);
            return;
        }

        LogStep(FormattableString.Invariant($"walked back, now {Horizontal(frame.Position, stuckAt):F1} yalms away"));
        var interrupted = route;
        Stop();
        OnSteppedBack?.Invoke(interrupted);
    }
}
