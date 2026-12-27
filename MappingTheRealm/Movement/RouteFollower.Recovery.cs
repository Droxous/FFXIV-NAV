using Dalamud.Game.ClientState.Conditions;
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
    private readonly StuckSpots spots = new();
    private BackWalk? back;
    private long moveId;
    private long triedAt;
    private (uint Territory, long At) circlesFor;

    /// <summary>The character walked back from where the given route got stuck and needs a new one.</summary>
    internal event Action<RouteCursor>? OnSteppedBack;
    internal event Action<Vector3>? OnGaveUp;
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
        var territory = Svc.ClientState.TerritoryType;
        if (territory != circlesFor.Territory) trail.Clear();
        if (territory != circlesFor.Territory || frame.Timestamp - circlesFor.At > CircleRefreshMs) RefreshStuckCircles(frame.Timestamp);
        trail.Observe(frame.Position, frame.Seconds, OnGround && !frame.Jumping);
    }

    private void RefreshStuckCircles(long timestamp)
    {
        circlesFor = (Svc.ClientState.TerritoryType, timestamp);
        territory.StuckCircles = spots.Active(circlesFor.Territory, DateTime.UtcNow);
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
        var distance = spots.Hit(Svc.ClientState.TerritoryType, position, heading, moveId, DateTime.UtcNow);
        RefreshStuckCircles(frame.Timestamp);
        stuck.Reset();
        progress.ResetStall();
        if (distance is not { } far)
        {
            Svc.Log.Warning("Stuck at {Position} on the way to {Goal}: giving up", position, route.ReplanGoal);
            Stop();
            OnGaveUp?.Invoke(position);
            return true;
        }

        var way = trail.Back(position, far);
        if (territory.Blocked(position, way.ConvertAll(p => new Waypoint(p)), false)) way.Clear();
        Svc.Log.Information("Stuck at {Position} on the way to {Goal}: walking back {Distance} yalms over {Count} points",
            position, route.ReplanGoal, far, way.Count);
        NavigationRecording.Active?.Record("Walking back", $"{far} yalms from {position}");
        ResetDetour();
        back = new(way);
        return true;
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

        var interrupted = route;
        Stop();
        OnSteppedBack?.Invoke(interrupted);
    }
}
