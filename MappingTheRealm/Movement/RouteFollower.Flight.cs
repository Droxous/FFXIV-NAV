using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using System;
using System.Numerics;

namespace MappingTheRealm.Navigation.Movement;

// Getting unstuck in the air and under water: fly back the way the character came, then ask for a route around
// that place. The current route stays in place meanwhile, so callers still see a move in progress.
public sealed partial class RouteFollower
{
    private readonly FlownTrail flown = new();
    private readonly FlightTrouble flightTrouble = new();
    private FlyBack? flyBack;
    private float withoutMount, gettingOn;

    /// <summary>The area that a new flight of this move should stay out of.</summary>
    internal StuckWall? FlightArea(Vector3 goal) => flightTrouble.Area(goal, moveId);
    internal int FlightJoin(Vector3[] path) => flightTrouble.JoinAfter(path, moveId);

    private static bool Airborne => !Riding && Any(ConditionFlag.InFlight, ConditionFlag.Diving) &&
        !Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.RidingPillion, ConditionFlag.UsingChocoboTaxi, ConditionFlag.BeingMoved);

    private static bool Free(WaypointKind kind) => kind is WaypointKind.None or WaypointKind.Default or WaypointKind.Unlandable;

    private bool CanFlyBack => NavigationPreferences.Current.Movement is { StopOnStall: true, RetryOnStall: true } && MovementAllowed && !landing &&
        !route.GroundLeg && !route.Flat && Free(route[0].Type) && !driver.UserInput && Airborne && !Held;

    /// <summary>True after about four seconds of trying to fly without getting closer to the end of the route.</summary>
    private bool FlewWithoutProgress(in MotionFrame frame)
    {
        if (!CanFlyBack)
        {
            flightTrouble.NewRoute();
            return false;
        }
        var position = frame.Position;
        var remaining = 0f;
        foreach (ref readonly var point in route.Remaining)
        {
            remaining += Vector3.Distance(position, point.Position);
            position = point.Position;
        }
        return flightTrouble.Stuck(remaining, frame.Seconds, moveId);
    }

    /// <summary>Starts flying back, or gives up after too many tries. False when this is not a case for flying back.</summary>
    private bool BeginFlyBack(in MotionFrame frame, Vector3 target)
    {
        if (!CanFlyBack || FlightTrouble.NearlyThere(frame.Position, route.ReplanGoal)) return false;
        var position = frame.Position;
        var heading = target - position;
        flightTrouble.NewRoute();
        progress.ResetStall();
        if (flightTrouble.Hit(position, heading, moveId) is not { } far)
        {
            Svc.Log.Warning("Stuck at {Position} in the air or water on the way to {Goal}: giving up", position, route.ReplanGoal);
            LogTrouble("stuck again in the air or water", target);
            GiveUp("stuck in the air or water");
            return true;
        }

        var way = flown.Back(position, far);
        var end = way.Count > 0 ? way[^1] : position;
        if (Horizontal(end, position) < far / 2 && territory.Query?.VolumeQuery is { } volume)
            foreach (var point in FlightTrouble.WaysOut(end, heading, far))
            {
                if (Svc.Condition[ConditionFlag.Diving] && territory.Dive?.Divable(point) != true || !volume.ClearSteering(end, point)) continue;
                way.Add(point);
                break;
            }
        if (territory.Blocked(position, way.ConvertAll(p => new Waypoint(p)), true)) way.Clear();
        Svc.Log.Information("Stuck at {Position} in the air or water on the way to {Goal}: flying back {Distance} yalms over {Count} points",
            position, route.ReplanGoal, far, way.Count);
        NavigationRecording.Active?.Record("Flying back", $"{far} yalms from {position}");
        LogTrouble(FormattableString.Invariant($"stuck in the air or water, flies back up to {far:F1} yalms"), target);
        stuckAt = position;
        flyBack = new(way);
        return true;
    }

    private void StepFlyBack(in MotionFrame frame, FlyBack way)
    {
        if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput)
        {
            Stop();
            return;
        }
        var moved = Vector3.Distance(frame.Position, lastPosition ?? frame.Position);
        lastPosition = frame.Position;
        if (Airborne && !Held && MovementAllowed && way.Next(frame.Position, frame.Seconds, moved) is { } target)
        {
            driver.Apply(frame.Position, target, WalkToggle.Leave, true, allowTakeoff: false);
            return;
        }

        LogStep(FormattableString.Invariant($"flew back, now {Vector3.Distance(frame.Position, stuckAt):F1} yalms away"));
        var interrupted = route;
        Stop();
        OnSteppedBack?.Invoke(interrupted);
    }

    /// <summary>Where this flight ends or turns into something else, or null when the route is not a flight that can take off here.</summary>
    private Vector3? FlightEnd()
    {
        if (route.Planar || route.IsGround || !Free(route[0].Type) || !Svc.Condition[ConditionFlag.Mounted] || !TravelPlayer.CanFly) return null;
        var end = route[0].Position;
        foreach (ref readonly var point in route.Remaining)
        {
            if (!Free(point.Type)) break;
            end = point.Position;
        }
        return end;
    }

    /// <summary>
    /// Stops a flight that starts on the ground without a mount, instead of walking along under it. It stands still for a
    /// moment first, since there is a short gap between the end of the cast and sitting on the mount.
    /// </summary>
    private bool WaitsForMount(in MotionFrame frame)
    {
        var flies = !route.Planar && !route.IsGround && Free(route[0].Type);
        // Walking off would break the cast, and it takes longer than standing still may.
        var mounting = flies && OnGround && !Svc.Condition[ConditionFlag.Mounted] && Mounting;
        if (!mounting && (!flies || !LacksMount(frame.Position, route.ReplanGoal)))
        {
            withoutMount = gettingOn = 0;
            return false;
        }
        if (mounting) gettingOn += frame.Seconds;
        else withoutMount += frame.Seconds;
        if (mounting && gettingOn >= FlightRules.LongestMounting) return false;
        if (mounting || withoutMount < FlightRules.MountGap)
        {
            progress.ResetStall();
            lastPosition = frame.Position;
            driver.Idle(frame.Position);
            return true;
        }
        withoutMount = 0;
        Svc.Log.Warning("Stopping a flight to {Goal}: the character is not mounted", route.ReplanGoal);
        StopFailed("flying needs a mount");
        return true;
    }

    internal static bool LacksMount(Vector3 position, Vector3 end) => FlightRules.LacksMount(position, end, Svc.Condition[ConditionFlag.Mounted],
        Riding || Any(ConditionFlag.InFlight, ConditionFlag.Jumping), Any(ConditionFlag.Swimming, ConditionFlag.Diving),
        Mounting);

    private static bool Mounting => Any(ConditionFlag.Mounting, ConditionFlag.Mounting71, ConditionFlag.MountOrOrnamentTransition,
        ConditionFlag.Casting, ConditionFlag.Casting87);
}
