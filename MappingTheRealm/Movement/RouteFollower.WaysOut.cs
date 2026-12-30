using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Ground;
using MappingTheRealm.Runtime;
using MappingTheRealm.WorldTravel.GameInterop;
using System;
using System.Numerics;

namespace MappingTheRealm.Navigation.Movement;

// Another way out of a place where walking back and planning around it did not help a few times: mount and fly past it,
// or leave on foot in another direction.
public sealed partial class RouteFollower
{
    private const float FlyPast = 8;
    private const float FlyPastFarther = 6;
    private const float LongestFlight = 80;
    private const float MountTimeout = 9;
    private const float MountInterval = 2;
    private const float LandingTimeout = 8;
    private const long RecentlyMountedMs = 5 * 60_000;

    private sealed class FlyOut(Vector3 landing)
    {
        internal readonly Vector3 Landing = landing;
        internal bool Arrived;
        internal float Seconds, NextMount;
    }

    private readonly WaysOut waysOut = new();
    private FlyOut? leaving;
    private bool hopOut;
    private float hopSeconds;
    private long? mountedAt;
    private string? refusedBack;

    /// <summary>Whether the trip that is running allows mounting and flying, or null without a trip.</summary>
    internal Func<bool?>? TripMayFly { private get; set; }
    internal System.Action? MountUp { private get; set; }
    internal bool FlyingOut => leaving != null;
    /// <summary>Whether it is on the flight past the place where the given route got stuck.</summary>
    internal bool FliesPastFor(RouteCursor stuckRoute) => ReferenceEquals(route.Onward, stuckRoute) || leaving != null && ReferenceEquals(route, stuckRoute);
    /// <summary>The character is mounted and wants to fly to a point past the place where the route got stuck.</summary>
    internal event Action<RouteCursor, Vector3>? OnFlyOut;

    private string WhyNotBack()
    {
        var reason = refusedBack;
        refusedBack = null;
        return reason == null ? "" : $" (cannot walk back: {reason})";
    }

    private bool MayFlyOut()
    {
        if (MountUp == null || !TravelPlayer.CanFly || !TravelPlayer.TerritoryAllowsMounts || !MountAccess.IsRidingUnlocked() ||
            Svc.Condition[ConditionFlag.InCombat] || MountAccess.RidingBorrowedMount() || territory.Query?.VolumeQuery == null) return false;
        var restrictions = MountAccess.ReadMapRestrictions();
        if (restrictions.MountsDisabled || restrictions.FlightDisabled) return false;
        // Without a trip nobody says whether mounting is fine. It can end a disguise, for example.
        return TripMayFly?.Invoke() ?? mountedAt is { } at && Environment.TickCount64 - at <= RecentlyMountedMs;
    }

    private bool BeginFlyOut(Vector3 position, Vector3 target)
    {
        var points = Array.ConvertAll(route.Remaining.ToArray(), w => w.Position);
        var distance = FlyPast + FlyPastFarther * Math.Clamp(waysOut.Tried(WayOut.Fly) - 1, 0, 3);
        if ((LandingPoints.Past(position, points, distance, LongestFlight, Floor) ??
             LandingPoints.Beside(position, route.ReplanGoal, distance, Floor)) is not { } landing) return false;
        Svc.Log.Information("Stuck at {Position} for the {Times}th time on the way to {Goal}: flying to {Landing}",
            position, waysOut.Times, route.ReplanGoal, landing);
        LogTrouble(FormattableString.Invariant($"stuck here {waysOut.Times} times, mounts and flies to {landing:F1}"), target);
        stuckAt = position;
        ResetDetour();
        transfers.Reset();
        leaving = new(landing);
        return true;

        Vector3? Floor(Vector3 point) =>
            territory.FindPointOnFloor(point + Vector3.UnitY, 0.5f, allowUnreachable: false) is { } floor && MathF.Abs(floor.Y - point.Y) <= 2 &&
            !territory.Blocked(floor, [new(floor)], false) ? floor : null;
    }

    private bool BeginWalkOut(Vector3 position, Vector2 heading, Vector3 target)
    {
        if (FreeGround(position, 10, (locator, body, allowed) =>
                StepAway.Out(locator, body, position, heading, Math.Max(0, waysOut.Tried(WayOut.Walk) - 1), allowed)) is not { } way) return false;
        Svc.Log.Information("Stuck at {Position} for the {Times}th time on the way to {Goal}: leaving toward {Point}, free {Free}",
            position, waysOut.Times, route.ReplanGoal, way.Point, way.Free);
        LogTrouble(FormattableString.Invariant(
            $"stuck here {waysOut.Times} times, leaves another way to {way.Point:F1}{(way.Free ? "" : " with a jump")}"), target);
        StartBack(position, [way.Point]);
        (hopOut, hopSeconds) = (!way.Free && UseJumps && !Svc.Condition[ConditionFlag.Mounted], 0);
        return true;
    }

    private void StepFlyOut(in MotionFrame frame, FlyOut exit)
    {
        if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput)
        {
            Stop();
            return;
        }
        exit.Seconds += frame.Seconds;
        lastPosition = frame.Position;
        progress.ResetStall();
        if (exit.Arrived)
        {
            if (Svc.Condition[ConditionFlag.InFlight] && exit.Seconds < LandingTimeout)
            {
                driver.Idle(frame.Position);
                descent.TryStart(out _);
                return;
            }
            LogStep(FormattableString.Invariant($"flew past, now {Horizontal(frame.Position, stuckAt):F1} yalms away"));
            GoOn();
            return;
        }
        if (Svc.Condition[ConditionFlag.Mounted] && !Svc.Condition[ConditionFlag.MountOrOrnamentTransition])
        {
            var stopped = route;
            Stop();
            OnFlyOut?.Invoke(stopped, exit.Landing);
            return;
        }
        if (exit.Seconds >= MountTimeout || !MovementAllowed || !MayFlyOut())
        {
            LogStep("could not mount to fly past the place");
            GoOn();
            return;
        }
        driver.Idle(frame.Position);
        if (exit.Seconds < exit.NextMount || Any(ConditionFlag.Casting, ConditionFlag.Casting87, ConditionFlag.MountOrOrnamentTransition,
                ConditionFlag.Mounting, ConditionFlag.Mounting71)) return;
        exit.NextMount = exit.Seconds + MountInterval;
        MountUp?.Invoke();

        void GoOn()
        {
            var interrupted = route;
            Stop();
            OnSteppedBack?.Invoke(interrupted);
        }
    }

    /// <summary>The flight past the place is over. It lands, and then the route that got stuck is planned again from there.</summary>
    private void LandBefore(RouteCursor onward)
    {
        ResetMotion();
        route = onward;
        leaving = new(default) { Arrived = true };
    }
}
