using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.WorldTravel.GameInterop;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace MappingTheRealm.Navigation.Movement;

public sealed partial class RouteFollower : IDisposable
{
    private static readonly RouteCursor Empty = new([], false);
    private readonly TerritoryNavigation territory;
    private FallObservation falls;
    private readonly AirborneWatch airborne = new();
    private readonly ShutdownPlan shutdown = new();
    private readonly MotionDriver driver;
    private readonly ProgressWatch progress = new();
    private readonly GroundGuidance guidance = new();
    private readonly TransferExecution transfers;
    private readonly RouteRecovery recovery;
    private readonly ReplanLimit replans = new();
    // Planning again for another running speed must not end the move, so it does that only a few times.
    private const int MostSpeedReplans = 2;
    private int speedReplans;
    private RouteCursor route = Empty;
    private object? checkedFurniture;
    private Vector3? lastPosition;
    private bool manualInput;
    private float walkRemaining;
    private float stationarySeconds;
    private HeldWatch held;
    private WalkOscillation oscillation;
    private (Vector3 Origin, Vector3 Corner, bool Retried)? lastDetour;
    private Vector3? detour;

    internal RouteCursor Cursor => route;
    internal bool OtherInput => driver.UserInput;
    internal (Vector3 Target, float Scale, bool Walking) RecordedInput => driver.RecordedInput;
    internal string TransferStatus => transfers.Status;
    internal bool WaitingForSprint => transfers.WaitingForSprint;
    internal string RecoveryStatus => leaving != null ? "Flying past" : back != null || along != null ? "Walking back" : flyBack != null ? "Flying back" : recovery.Status;
    public bool MovementAllowed = true;
    private const float Tolerance = 0.25f;
    public IReadOnlyList<Waypoint> Waypoints => route;
    internal bool Follows(List<Waypoint> source) => ReferenceEquals(source, route.Source);
    internal GroundRoute? FinishedFacingRoute { get; private set; }

    public event Action<Vector3, bool, float>? OnStuck;
    public event Action<Vector3, bool, float>? OnRepath;

    public RouteFollower(string traceDirectory, TerritoryNavigation manager, TroubleMemory memory, ProblemLog problems)
    {
        (this.memory, this.problems) = (memory, problems);
        territory = manager;
        try
        {
            driver = shutdown.Own(new MotionDriver());
            transfers = shutdown.Own(new TransferExecution(traceDirectory, manager));
            recovery = new(manager);
            shutdown.Prepend(() => territory.OnTilesRebuilt -= CheckRebuiltTiles);
            shutdown.Prepend(() => territory.OnMapChanged -= ChangeMap);
            territory.OnMapChanged += ChangeMap;
            territory.OnTilesRebuilt += CheckRebuiltTiles;
        }
        catch (Exception error)
        {
            shutdown.Rollback(error);
            throw;
        }
    }

    public void Dispose() => shutdown.Dispose();

    public string TraceManual(float seconds) => route.Count == 0 ? transfers.Trace(seconds) : "stop moving first";
    internal void BeginNewMove()
    {
        moveId++;
        newMove = true;
        withoutMount = gettingOn = 0;
        replans.Reset();
        speedReplans = 0;
        recovery.Begin();
    }
    internal void PreserveTransferAttempts() => recovery.Preserve();
    internal (MeshSnapshot? Snapshot, FailedTransfer[] Transfers, FailedTransfer[] Exhausted, bool RetryFailedTransfer)
        SnapshotFailedTransfers() => recovery.Exclusions();

    public void Move(List<Waypoint> waypoints, bool ignoreDeltaY, float destTolerance = 0, bool canRepath = false, bool requireLanding = false)
    {
        if (waypoints.Count>0 && Svc.Objects.LocalPlayer is { } origin && territory.Blocked(origin.Position,waypoints,!ignoreDeltaY))
        {
            StopFailed("an avoidance area is in the way");
            Svc.Chat.Print("[Tireless Navigation] Path blocked by an avoidance area.");
            return;
        }
        FinishedFacingRoute = null;
        ResetMotion();
        WatchNewRoute();
        flightTrouble.NewRoute();
        progress.Accept(route, recovery.Retrying);
        recovery.Accept(waypoints.Count == 0);
        var next = new RouteCursor(waypoints, waypoints is GroundRoute)
        {
            Planar = ignoreDeltaY,
            Range = destTolerance,
            CanRetry = canRepath,
            MustLand = requireLanding
        };
        checkedFurniture = (waypoints as GroundRoute)?.FurnitureVersion;
        route = next;
        routeZone = Svc.ClientState.TerritoryType;
        LogRoute(waypoints);
        if (next.Count == 0) ReleaseControls();
        if (route == next && next.CanRetry && !next.HasTransfers && Svc.Objects.LocalPlayer is { } player)
            Advance(next.InitialSkip(player.Position));
    }

    private GroundTransfer? activeWalkOff;
    private float walkOffSeconds;
    private float settledSeconds;
    private float standStillSeconds;
    private Vector3 ledgeProgress;
    private bool ledgeJumpPressed;
    private DateTime dismountStarted, nextDismountAttempt;
    private readonly InteractionDescent descent = new();
    private StallTimer landingStall;
    internal volatile bool UseJumps = true;
    private bool landing, hopped;

    private void ResetMotion()
    {
        back = null;
        along = null;
        flyBack = null;
        leaving = null;
        hopOut = false;
        held = default;
        ResetDetour();
        activeWalkOff = null;
        dismountStarted = nextDismountAttempt = default;
        landing = hopped = false;
        descent.Stop();
        settledSeconds = walkOffSeconds = 0;
        standStillSeconds = 0;
        transfers.Reset();
        driver.RestoreWalking();
        driver.ResetDive();
        guidance.Reset();
        progress.ResetLevel();
    }

    public void Stop()
    {
        NavigationRecording.Active?.Record("Follower stopped", $"{route.Count} waypoints left");
        try { ResetMotion(); }
        finally { EndRoute(); }
    }

    private void StopForInput()
    {
        route.EndedByInput = true;
        Stop();
    }

    private uint routeZone;

    private void ChangeMap(TerritoryMap? map, FlightQuery? query)
    {
        // This walk started while the map for flying was still being loaded, and it does not need that map.
        if (map != null && route is { Count: > 0, Planar: true }) return;
        if (route.Count > 0 && Svc.ClientState.IsLoggedIn && routeZone == Svc.ClientState.TerritoryType)
            StopFailed(MapReloaded);
        lastPosition = null;
        recovery.ChangeMap();
        if (transfers.Busy) Stop();
        else
        {
            transfers.Controller.Reset();
            guidance.Reset();
            driver.ResetDive();
            EndRoute();
        }
    }

    internal const string MapReloaded = "the map of the zone was loaded again";

    private void ReleaseControls()
    {
        manualInput = false;
        driver.Idle(lastPosition ?? default);
    }

    private void EndRoute()
    {
        route = Empty;
        back = null;
        along = null;
        flyBack = null;
        leaving = null;
        progress.ResetStall();
        ReleaseControls();
    }

    public void Update(IFramework framework)
    {
        var delta = framework.UpdateDelta;
        GroundMovement.Live.Observe(delta);
        if (Svc.Objects.LocalPlayer is not { } player)
        {
            falls = default;
            ReleaseControls();
            return;
        }
        var frame = new MotionFrame(player.Position, player.Address, delta,
            framework.LastUpdate.Ticks / TimeSpan.TicksPerMillisecond);
        var jumping = frame.Jumping && !Riding;
        if (!airborne.Observe(frame.Position, jumping, frame.Seconds) && jumping) frame = frame with { Hangs = true };
        if (Svc.Condition[ConditionFlag.InFlight] || Svc.Condition[ConditionFlag.InCombat] ||
            Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51] ||
            Svc.Condition[ConditionFlag.Diving] || Svc.Condition[ConditionFlag.Swimming])
            falls = default;
        else if (falls.Observe(frame.Timestamp, Svc.ClientState.TerritoryType, player.ClassJob.RowId,
                     frame.Position, player.CurrentHp, player.MaxHp, frame.Jumping) is { } sample)
            Svc.Log.Information("Fall observation T{Territory} job {Job} level {Level}: drop {Drop:R} m, peak to landing {Peak:R} m, " +
                "before {Before}/{MaxHp} HP, minimum {Remaining} HP, observed loss {Lost} ({Percent:F2}% max HP), last grounded {Start}, touchdown {Landing}, " +
                "estimated loss {Estimate}, observed minus estimate {Difference} HP",
                Svc.ClientState.TerritoryType, player.ClassJob.RowId, player.Level, sample.Drop, sample.FromPeak,
                sample.Before, sample.MaxHp, sample.Before - sample.Lost, sample.Lost, sample.Percent, sample.Takeoff, sample.Landing,
                sample.EstimatedLoss, sample.Lost - sample.EstimatedLoss);
        transfers.RecordManual(frame, route.Count != 0);
        RecordTrail(frame);
        if (route.Count != 0 && (Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51]))
        {
            progress.ResetStall();
            ReleaseControls();
            return;
        }
        if (leaving is { } exit)
        {
            StepFlyOut(frame, exit);
            return;
        }
        if (along is { } outline)
        {
            FollowOutline(frame, outline);
            return;
        }
        if (back is { } way)
        {
            StepBack(frame, way);
            return;
        }
        if (flyBack is { } flight)
        {
            StepFlyBack(frame, flight);
            return;
        }
        if (route.RetiredGroundLeg && !(route[0].Type == WaypointKind.Dive &&
            (driver.DivePending || Svc.Condition[ConditionFlag.Diving])))
        {
            FinishRetiredLeg(frame);
            return;
        }
        Resume(frame.Position);

        if (!route.Diving && route.Surface > 0 && !Svc.Condition[ConditionFlag.Diving])
            Advance(route.Surface);

        var controller = transfers.Controller;
        var dropProgress = transfers.TrackLanding(route, frame, out var finishedDrop);
        if (dropProgress == DropProgress.Recovering)
        {
            HoldDropLanding(frame.Position);
            return;
        }
        if (dropProgress == DropProgress.Missed)
        {
            Svc.Log.Information("Drop landed on a different level at {Position}, expected {Landing}", frame.Position, finishedDrop!.Landing);
            Fail(TransferOutcome.OffLevel, finishedDrop, "landed on another level");
            return;
        }
        if (dropProgress == DropProgress.Landed)
        {
            activeWalkOff = null;
            if (route.Count > 0 && ReferenceEquals(route[0].Transfer, finishedDrop)) NoteTakeoff(route.Index);
            var passedLanding = route.DropPassage(finishedDrop!, frame.Position, Tolerance);
            if (passedLanding == 0)
            {
                Svc.Log.Information("Drop landed at {Position}, offset from {Landing}; replanning from touchdown",
                    frame.Position, finishedDrop!.Landing);
                RetireRoute("the drop ended beside the route");
                return;
            }
            Advance(passedLanding);
            if (route.Count == 0) LogArrival(route);
            guidance.Reset();
        }
        if (route.Count == 0)
        {
            transfers.RecordIdle(frame);
            Release(frame.Position);
            return;
        }
        if (landing && !Svc.Condition[ConditionFlag.InFlight])
        {
            Svc.Log.Information("Landed at {Position}, replanning the ground route", frame.Position);
            RetireRoute("landed off the route");
            return;
        }
        var mounted = Svc.Condition[ConditionFlag.Mounted];
        if (mounted && (landing || dismountStarted != default || route.ShouldDismount(frame.Position)))
        {
            PrepareUnmountedTransfer(frame);
            return;
        }
        dismountStarted = nextDismountAttempt = default;
        if (route.RidesDrops && !frame.Jumping && (!mounted || TravelPlayer.CanFly))
        {
            Svc.Log.Information("Replanning a mounted drop route, mounted {Mounted}", mounted);
            RetireRoute(mounted ? "the mount can fly now" : "no longer mounted");
            return;
        }
        if (route.Planar && !controller.Active && !frame.Jumping &&
            territory.Ground?.Furniture is { } furniture && !ReferenceEquals(checkedFurniture, furniture.Version))
        {
            checkedFurniture = furniture.Version;
            if (furniture.FirstHit(frame.Position, route, checkTransfers: true) >= 0)
            {
                RetireRoute("furniture is in the way");
                return;
            }
        }
        if (!controller.HeavyDropInFlight &&
            route.ExceedsDropLimit(frame.Position, GroundMovement.Live.DropLimit) && !frame.Jumping)
        {
            Svc.Log.Information("Stopping before a drop exceeding the current {Limit:F1} m limit", GroundMovement.Live.DropLimit);
            StopFailed("the drop ahead is too high");
            return;
        }
        if (!mounted && route.NeedsJogRemoval && !controller.HeavyDropInFlight && !frame.Jumping && !frame.ClearJog())
        {
            Svc.Log.Warning("Stopping ground route because Jog could not be removed before takeoff");
            StopFailed("could not turn Jog off before a jump");
            return;
        }
        if (held.Observe(Busy && !frame.Jumping, TerritoryNavigation.InCutscene, frame.Position, frame.Seconds))
        {
            RetireRoute("a scene moved the character");
            return;
        }
        if (WaitsForMount(frame)) return;
        var near = route.GroundLeg && route.Jump >= 0 && Horizontal(frame.Position, route[route.Jump].Position) <= 3;
        var (aim, passed) = guidance.Target(route, frame.Position, controller);
        Advance(passed);
        if (mounted && passed > 0 && route.ShouldDismount(frame.Position))
        {
            PrepareUnmountedTransfer(frame);
            return;
        }
        var sprint = mounted ? SprintState.Ready : transfers.PrepareSprint(route, frame, route.CanRetry && speedReplans < MostSpeedReplans);
        if (sprint == SprintState.Failed) { StopFailed("could not sprint before a jump"); return; }
        if (sprint == SprintState.OtherSpeed) { speedReplans++; Interrupt(stalled: false); return; }
        if (sprint == SprintState.OnCooldown) { RetireRoute("Sprint is not ready for a jump"); return; }
        if (sprint == SprintState.Waiting)
        {
            aim = frame.Position;
            progress.ResetStall();
        }

        controller.Waits = !MovementAllowed || Held || driver.UserInput;
        var ready = !mounted && sprint == SprintState.Ready && !controller.HeavyDropInFlight && (near || controller.Active);
        if (!transfers.TryStep(route, frame, aim, ready, out var step))
        {
            RetireRoute("a jump no longer fits");
            return;
        }
        // Where the route ends with the landing, nothing would walk on to the goal any more.
        var beside = step.Outcome == TransferOutcome.Landed && (step.Event == GroundTransferController.Beside ||
            route.Count == 2 && LastStretch.FallsShort(frame.Position, route[1].Position, route.Range));
        switch (step.Outcome)
        {
            case TransferOutcome.Landed when route[0].Transfer is { } jump &&
                !FailedJumps.Reached(route[0].Position, route[1].Position, frame.Position):
                // It bounced off something, so walking on would lead straight into that.
                Svc.Log.Information("Landed at {Position}, on the side it came from, on the way to {Landing}", frame.Position, route[1].Position);
                Fail(TransferOutcome.FellBack, jump, "bounced back to the side it came from");
                return;
            case TransferOutcome.Landed when beside && !OnFloorOf(route[1].Position, frame.Position):
                Fail(TransferOutcome.Failed, route[0].Transfer, "landed on something else");
                return;
            case TransferOutcome.Landed when beside && route.CanRetry:
                Svc.Log.Information("Landed at {Position}, beside {Landing}, planning on from there", frame.Position, route[1].Position);
                NoteTakeoff(route.Index);
                RetireRoute("the jump ended beside the route");
                return;
            case TransferOutcome.Landed:
                Advance(beside && route.Count == 2 ? 1 : route.JumpPassage(frame.Position, Tolerance));
                guidance.Reset();
                aim = frame.Position;
                driver.RestoreWalking();
                break;
            case TransferOutcome.FellBack or TransferOutcome.OffLevel or TransferOutcome.Failed:
                Fail(step.Outcome, route[0].Transfer, step.Event == "no takeoff" && transfers.Refused ? "the game did not accept the jump" : step.Event,
                    step.Event != "no sprint" && !(step.Event == "no takeoff" && transfers.Refused));
                return;
        }

        var free = !controller.HeavyDropInFlight && !controller.Active;
        var arrivalYaw = route.ArrivalYaw;
        if (free && !route.PrecisionExit && (arrivalYaw == null || !frame.Jumping)) PassTargets(frame, near);
        if (route is { Count: 0, Onward: { } onward })
        {
            LandBefore(onward);
            return;
        }
        if (route.Count == 0)
        {
            LogArrival(route);
            if (arrivalYaw.HasValue) FinishedFacingRoute = (GroundRoute)route.Source;
            Release(frame.Position, frame.Address, arrivalYaw);
            return;
        }
        if (!mounted && route[0].Transfer is { Plan.WalkOffDrop: > 0 } walkOff)
        {
            FollowWalkOff(frame, walkOff);
            return;
        }
        if (progress.WrongLevel(route, frame, free)) { Fail(TransferOutcome.OffLevel, why: "on the wrong level"); return; }
        Drive(frame, step, aim, free, near && !route.PrecisionExit);
    }

    private void LandFirst(in MotionFrame frame, Vector3 previous)
    {
        if (!landing)
        {
            landing = true;
            landingStall.Reset();
            Svc.Log.Information("Landing before the ground route at {Position}", frame.Position);
        }
        else if (landingStall.Observe(frame.Position, previous, frame.Delta, 0.05f, 3000))
        {
            Svc.Log.Warning("Could not land for the ground route at {Position}", frame.Position);
            StopFailed("could not land");
            return;
        }
        descent.TryStart(out _);
    }

    private void PrepareUnmountedTransfer(in MotionFrame frame)
    {
        var previous = lastPosition ?? frame.Position;
        driver.Idle(frame.Position);
        lastPosition = frame.Position;
        progress.ResetStall();
        if (Svc.Condition[ConditionFlag.InFlight])
        {
            LandFirst(frame, previous);
            return;
        }
        if (frame.Jumping) return;
        if (MountAccess.RidingBorrowedMount())
        {
            Svc.Log.Information("Keeping the borrowed mount instead of dismounting for jumps or drops");
            RetireRoute("the borrowed mount cannot make a jump or drop");
            return;
        }

        var now = DateTime.UtcNow;
        if (dismountStarted == default)
        {
            dismountStarted = now;
            Svc.Log.Information("Dismounting for a ground route with jumps or drops");
        }
        if (now - dismountStarted >= TimeSpan.FromSeconds(4))
        {
            Svc.Log.Warning("Could not dismount for the ground transfer");
            StopFailed("could not dismount for a jump or drop");
        }
        else if (now >= nextDismountAttempt && !Svc.Condition[ConditionFlag.MountOrOrnamentTransition])
        {
            ClientStructsRuntime.Dismount();
            nextDismountAttempt = now.AddSeconds(1);
        }
    }

    private void FollowWalkOff(in MotionFrame frame, GroundTransfer transfer)
    {
        var p = frame.Position;
        var start = route[0].Position;
        if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput) { StopForInput(); return; }
        var cancelled = Svc.Condition[ConditionFlag.InCombat] ? "combat started before a drop" :
            Svc.Condition[ConditionFlag.Mounted] ? "mounted before a drop" :
            !frame.Jumping && transfer.Plan.WalkOffDrop > GroundMovement.Live.DropLimit && p.Y > transfer.Landing.Y + 0.6f ? "the drop ahead is too high" :
            route.Count < 2 ? "the route ends at a drop" : null;
        if (cancelled != null) { StopFailed(cancelled); return; }

        if (frame.Jumping || frame.Sprinting)
        {
            settledSeconds = 0;
            progress.ResetStall();
            lastPosition = p;
            if (transfer.Plan.LedgeJump && ledgeJumpPressed && ReferenceEquals(activeWalkOff, transfer) &&
                !frame.Sprinting && p.Y <= start.Y + 0.05f && (walkOffSeconds += frame.Seconds) < 0.2f)
                return;
            driver.Idle(p);
            return;
        }
        var slide = transfer.Plan.Slide;
        var finish = slide ? 1 : 2;
        if ((slide || transfer.Plan.LedgeJump) && p.Y < start.Y - GroundTiles.Body.StepHeight && route.Count == finish + 1 &&
            territory.Ground is { } ground && !territory.Blocked(p, [route[finish]], false) &&
            GroundRoutes.SupportedFinish(ground.Collision, p, route[finish].Position, territory.GroundGuardAreas, landed: true))
        {
            Svc.Log.Information("Descent landed at {Position}, supported walk to {Goal}", p, route[finish].Position);
            Advance(finish);
            activeWalkOff = null;
            guidance.Reset();
            progress.ResetStall();
            driver.Idle(p);
            return;
        }
        if (p.Y < transfer.Landing.Y - 0.6f) { Fail(TransferOutcome.OffLevel, transfer, "landed too low"); return; }
        if (slide && p.Y < (route.Previous?.Y ?? start.Y) - 0.6f &&
            p.Y > transfer.Landing.Y + GroundTiles.Body.StepHeight && Horizontal(p, transfer.Landing) <= 1.5f)
        {
            driver.Idle(p);
            walkOffSeconds += frame.Seconds;
            if (walkOffSeconds > 4) { Fail(TransferOutcome.FellBack, transfer, "did not finish"); return; }
            settledSeconds = lastPosition is { } prev && Vector3.DistanceSquared(prev, p) < 0.001f * 0.001f
                ? settledSeconds + frame.Seconds : 0;
            lastPosition = p;
            if (settledSeconds >= 0.2f)
            {
                Svc.Log.Information("Ridge descent caught a ledge at {Position}, replanning to {Goal}", p, transfer.Landing);
                Fail(TransferOutcome.FellBack, why: "caught on a ledge");
            }
            return;
        }
        if (transfer.Plan.WalkInput < 1 && ReferenceEquals(activeWalkOff, transfer) && MathF.Abs(p.Y - start.Y) <= 0.5f)
        {
            if (Vector3.DistanceSquared(ledgeProgress, p) >= 0.02f * 0.02f)
            {
                ledgeProgress = p;
                settledSeconds = 0;
            }
            else if ((settledSeconds += frame.Seconds) >= 0.5f)
            {
                Svc.Log.Information("Ledge step stalled at {Position} after {Seconds} s", p, walkOffSeconds);
                Fail(TransferOutcome.FellBack, why: "could not step off the ledge");
                return;
            }
        }
        else settledSeconds = 0;
        if (!ReferenceEquals(activeWalkOff, transfer))
        {
            var aim = slide ? route.RidgeApproach(start, transfer.Plan.Direction) : start;
            var aligning = Horizontal(p, aim) > (aim == start ? 0.055f : 0.012f);
            if (!route.OnWalkOffApproach(p, aligning || slide)) { RetireRoute("got off the way to a drop"); return; }
            if (progress.Stalled(frame, lastPosition, route[0].Type, Riding))
            {
                if (!BeginStepBack(frame, start)) StopFailed($"stuck{WhyNotBack()}", start);
                return;
            }
            var lastStep = p - (lastPosition ?? p);
            lastPosition = p;
            if (aligning)
            {
                var remaining = aim - p;
                var scale = SteeringInput.FineApproachScale(new(remaining.X, remaining.Z), new(lastStep.X, lastStep.Z),
                    frame.Seconds, GroundMovement.Live.RunSpeed);
                driver.Apply(p, aim, aim == start ? WalkToggle.Off : WalkToggle.On, MovementAllowed, false, scale);
                return;
            }
            activeWalkOff = transfer;
            walkOffSeconds = 0;
            ledgeProgress = p;
            ledgeJumpPressed = false;
            if (transfer.Plan.LedgeJump) transfers.TraceLedge(transfer, start);
            if (transfer.Plan.WalkInput < 1)
                Svc.Log.Information("Ledge step at {Position} toward {Landing}, direction {Direction}, input {Input}, jump {Jump}",
                    p, transfer.Landing, transfer.Plan.Direction, transfer.Plan.WalkInput, transfer.Plan.LedgeJump);
            if (!transfer.Plan.RunOff)
            {
                driver.Idle(p);
                return;
            }
        }
        if (MathF.Abs(p.Y - transfer.Landing.Y) <= (slide ? GroundTiles.Body.StepHeight : 0.45f) &&
            Horizontal(p, transfer.Landing) <= (slide ? 0.85f : 0.55f))
        {
            Advance(slide ? 1 : 2);
            activeWalkOff = null;
            guidance.Reset();
            progress.ResetStall();
            driver.Idle(p);
            return;
        }
        walkOffSeconds += frame.Seconds;
        if (slide && p.Y < start.Y - 0.6f && walkOffSeconds <= 4)
        {
            driver.Idle(p);
            return;
        }
        if (walkOffSeconds > 4 || p.Y < start.Y - 1 || Horizontal(p, transfer.Landing) > Horizontal(start, transfer.Landing) + 0.5f)
        {
            Fail(TransferOutcome.FellBack, transfer, "missed the landing");
            return;
        }
        if (transfer.Plan.LedgeJump && !ledgeJumpPressed && MovementAllowed)
        {
            var moved = Vector3.DistanceSquared(p, start) > 0.1f * 0.1f;
            if (moved || !MotionDriver.UseAction(2))
            {
                driver.Idle(p);
                Fail(TransferOutcome.FellBack, why: moved ? "slipped off the takeoff" : "the game did not accept the jump", blame: moved);
                return;
            }
            ledgeJumpPressed = true;
        }
        var dir = transfer.Plan.Direction;
        driver.Apply(p, p + new Vector3(dir.X, 0, dir.Y), transfer.Plan.RunOff ? WalkToggle.Off : WalkToggle.On, MovementAllowed, false,
            transfer.Plan.WalkInput, allowCameraAlignment: transfer.Plan.WalkInput == 1);
    }

    private void FinishRetiredLeg(in MotionFrame frame)
    {
        var controller = transfers.Controller;
        if (transfers.TrackLanding(route, frame, out _) == DropProgress.Recovering)
        {
            HoldDropLanding(frame.Position);
            return;
        }
        if (controller.HeavyDropInFlight)
        {
            Land(frame, controller.HeavyLandingAim, WalkToggle.Leave);
            return;
        }
        if (controller.JumpPressed)
        {
            if (transfers.TryStep(route, frame, frame.Position, true, out var step) && controller.JumpPressed)
            {
                Land(frame, step.Aim, step.Walk);
                return;
            }
        }
        else if (frame.Jumping)
        {
            ReleaseControls();
            return;
        }
        RetireRoute("the scene changed");

        void Land(in MotionFrame current, Vector3 target, WalkToggle walk)
        {
            lastPosition = current.Position;
            if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput) { StopForInput(); return; }
            driver.Apply(current.Position, target, walk, MovementAllowed, allowTakeoff: false);
        }
    }

    private void HoldDropLanding(Vector3 position)
    {
        if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput)
        {
            StopForInput();
            return;
        }
        lastPosition = position;
        progress.ResetStall();
        driver.Apply(position, position, WalkToggle.Leave, MovementAllowed, allowTakeoff: false, groundInputScale: 0,
            allowCameraAlignment: false);
    }

    /// <param name="reason">Why the route cannot be followed any further, for when no other one is planned.</param>
    private void RetireRoute(string reason)
    {
        if (route.CanRetry && replans.TryAgain(seen, DateTime.UtcNow)) Interrupt(stalled: false);
        else StopFailed(reason);
    }

    private unsafe void Release(Vector3 position, nint player = 0, float? yaw = null)
    {
        var destination = route.GateDestination;
        route = Empty;
        transfers.EndAutomaticTrace();
        lastPosition = position;
        driver.Idle(position);
        if (destination.HasValue) OnRepath?.Invoke(destination.Value, false, 0);
        if (yaw is { } facing && player != 0)
        {
            var character = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)player;
            character->SetRotation(facing);
            Svc.Log.Information("Arrived at fishing stand {Position}, facing {Yaw}", position, character->Rotation);
        }
    }

    private void Resume(Vector3 position)
    {
        var input = driver.UserInput;
        if (manualInput && !input && route.Count != 0)
        {
            var skip = transfers.Controller.Active ? -1 : route.RejoinOffset(position, route.Flat);
            if (skip >= 0) Advance(skip);
            else if (route.CanRetry) Interrupt(stalled: false);
        }
        manualInput = input;
        if (!Riding && route.ConsumeRebuild() && !transfers.RefitRetired)
            OnRepath?.Invoke(route.ReplanGoal, !route.Planar, route.Range);
    }

    private void Advance(int count)
    {
        if (count == 0) return;
        ResetDetour();
        NoteJumps(count);
        route.Advance(count);
        progress.ResetLevel();
    }

    private static bool Riding => Svc.Condition.Any(ConditionFlag.Jumping61, ConditionFlag.Unknown101);

    private readonly struct WaypointConditions(GroundTransferController controller, TerritoryNavigation territory) : IWaypointConditions
    {
        public bool InFlight => Svc.Condition[ConditionFlag.InFlight];
        public bool Diving => Svc.Condition[ConditionFlag.Diving];
        public bool OnClientPath => Riding;
        public bool IsExpired(GroundTransfer transfer) => controller.IsExpired(transfer);
        public bool ClearAhead(Vector3 from, Vector3 to) => territory.Query?.VolumeQuery?.ClearSteering(from, to) == true &&
            !territory.Blocked(from, [new(to)], true);
    }

    private void PassTargets(in MotionFrame frame, bool near)
    {
        route.Overshoot.Frame(frame.Delta);
        var passage = WaypointPassage.Evaluate(route, frame.Position, lastPosition ?? frame.Position,
            frame.Delta, Tolerance, near, new WaypointConditions(transfers.Controller, territory));
        if (route.ArrivalYaw.HasValue && passage.Passed == route.Count && route.Count > 0)
        {
            standStillSeconds += frame.Seconds;
            if (standStillSeconds < 0.15f)
            {
                Advance(route.Count - 1);
                return;
            }
        }
        else standStillSeconds = 0;
        var wasDiving = route.Diving;
        Advance(passage.Passed);
        if (!wasDiving && route.NeedsDiveReplan(frame.Position))
        {
            Interrupt(stalled: false);
            return;
        }
        if (passage.InRange) route = Empty;
    }

    private void ResetDetour()
    {
        stationarySeconds = 0;
        oscillation = default;
        lastDetour = null;
        detour = null;
    }

    private Vector3 WalkTarget(in MotionFrame frame, Vector3 target)
    {
        var from = frame.Position;
        if (detour is { } via)
        {
            stationarySeconds += frame.Seconds;
            if (stationarySeconds < 1 && Horizontal(from, via) > .12f) return via;
            detour = null;
            stationarySeconds = -1;
        }
        var waypoint = route[0].Position;
        var remaining = Horizontal(from, waypoint);
        if (stationarySeconds <= 0 || remaining < walkRemaining - .2f)
        {
            walkRemaining = remaining;
            oscillation = default;
            if (stationarySeconds > 0) stationarySeconds = 0;
        }
        stationarySeconds += frame.Seconds;
        var bouncing = !Riding && oscillation.Observe(from - (lastPosition ?? from));
        if (stationarySeconds < .35f) return target;
        var delta = waypoint - from;
        if (remaining < .5f || MathF.Abs(delta.Y) > remaining * .6f ||
            territory.Ground is not { } ground || ground.WalkSnapshot(territory.CurrentKey) is not { } mesh)
            return target;
        var retry = route.CanRetry && route.AllowStallRetry && !route.HasTransfers &&
            NavigationPreferences.Current.Movement.RetryOnStall;
        var offMesh = retry && mesh.Locator.Locate(from, GroundTiles.Body.StepHeight) == MappingTheRealm.Ground.PolyRef.None;
        if (!offMesh && stationarySeconds < .8f) return target;
        stationarySeconds = -1;
        var end = delta.LengthSquared() > 4 ? from + Vector3.Normalize(delta) * 2 : waypoint;
        var extent = new Vector3(3);
        if (ground.Collision(new(from - extent, from + extent)) is not { } body) return target;
        if (lastDetour is { } previous && Horizontal(from, previous.Origin) >= 2 * GroundTiles.Body.Radius)
            lastDetour = null;
        if (lastDetour is { Retried: true } ||
            GroundRoutes.Detour(mesh.Locator, body, from, end, bouncing, lastDetour?.Corner) is not { } corner)
        {
            if ((bouncing || lastDetour.HasValue) && retry || offMesh && !body.SweepClear(from, end))
            {
                NavigationRecording.Active?.Record(bouncing ? "Repeated reversals" : lastDetour.HasValue ? "Detour failed" : "Blocked off mesh", $"{from} toward {waypoint}");
                if (!BeginStepBack(frame, waypoint)) Interrupt(stalled: true);
            }
            return target;
        }
        Waypoint[] path = [new(from), new(corner), new(end)];
        if (territory.Blocked(from, path, false) || territory.Query?.CrossedExitRange(path, end) != null ||
            territory.Query?.UnwantedRide(path, end) != null)
            return target;
        detour = corner;
        lastDetour = (from, corner, lastDetour.HasValue);
        NavigationRecording.Active?.Record("Local detour", $"{from} via {corner} toward {waypoint}");
        stationarySeconds = 0;
        return corner;
    }

    private void Drive(in MotionFrame frame, TransferFrame step, Vector3 aim, bool checkStall, bool nearTakeoff)
    {
        var next = route[0];
        if (held.Waits)
        {
            checkStall = false;
            progress.ResetStall();
        }
        var diving = next.Type == WaypointKind.Dive && !Svc.Condition[ConditionFlag.Diving] &&
            Horizontal(frame.Position, next.Position) <= 1 &&
            MathF.Abs(frame.Position.Y - next.Position.Y) <= (Svc.Condition[ConditionFlag.InFlight] ? 0.5f : 2);
        if (diving)
        {
            progress.ResetStall();
            if (!driver.TryDive(frame.Position)) { StopFailed("could not dive"); return; }
        }
        var wedged = checkStall && MovementAllowed && progress.Wedged(route, frame, lastPosition, Riding);
        var noProgress = MadeNoProgress(frame, step, checkStall) || !held.Waits && FlewWithoutProgress(frame);
        if ((wedged || noProgress || checkStall && progress.Stalled(frame, lastPosition, next.Type, Riding)) && !TryHop(frame.Position, next.Position))
        {
            var offLevel = route.IsGround && route.HasTransfers && route.Count == 1;
            if (next.Transfer is { } unfinished && transfers.Controller.IsExpired(unfinished)) RememberFailedJump(unfinished, "did not get to the landing");
            if (offLevel && MathF.Abs(next.Position.Y - frame.Position.Y) > 1) Fail(TransferOutcome.OffLevel, why: "on the wrong level");
            else if (BeginStepBack(frame, route.GroundLeg ? aim : next.Position) || BeginFlyBack(frame, next.Position)) { }
            else if (offLevel) Fail(TransferOutcome.OffLevel, why: "on the wrong level");
            else if (route.AllowStallRetry) Interrupt(stalled: true);
            else StopFailed($"stuck{WhyNotBack()}", next.Position);
            return;
        }
        if (NavigationPreferences.Current.Movement.CancelOnInput && driver.UserInput) { StopForInput(); return; }
        var target = step.Active ? step.Aim : route.GroundLeg ? aim : next.Position;
        var distance = Horizontal(frame.Position, next.Position);
        var finalApproach = route.ArrivalYaw.HasValue && route.Count == 1 && distance < 1.25f;
        var fineApproach = step.FineApproach || finalApproach && distance < 0.12f;
        var inputScale = 1f;
        var style = NavigationPreferences.Current.Movement.Style;
        if (style > 0 && !route.IsGround && !route.Flat && !step.Active && !diving && next.BlendFlight &&
            route.Count > 1 && route[1].Type == WaypointKind.None && Svc.Condition[ConditionFlag.InFlight] &&
            territory.Restrictions.Length == 0 && territory.Query?.VolumeQuery is { } volume)
        {
            var ahead = SteeringInput.CornerAim(frame.Position, next.Position, route[1].Position,
                style == 1 ? 1.5f : 2.5f, Tolerance);
            if (ahead != next.Position && volume.ClearSteering(frame.Position, ahead)) target = ahead;
        }
        if (style > 0 && route.GroundLeg && !step.Active && !frame.Jumping && !route.ArrivalYaw.HasValue &&
            next.BlendGround && route.Count > 1 && route[1].BlendGround && target != frame.Position &&
            route.Previous is { } previous &&
            RouteCursor.DistanceToSegment(frame.Position, previous, next.Position) <= GroundRoute.TurnTolerance)
        {
            var ahead = SteeringInput.CornerAim(frame.Position, next.Position, route[1].Position,
                style == 1 ? .65f : 1f, GroundRoute.TurnTolerance);
            if (ahead != next.Position) target = ahead;
        }
        if (style > 0 && route.GroundLeg && route.Count == 1 && !route.HasTransfers && !step.Active &&
            !route.ArrivalYaw.HasValue && next.Type == WaypointKind.Default && !Svc.Condition[ConditionFlag.Mounted])
            inputScale = Math.Clamp(distance / (style == 1 ? 1.5f : 2.5f), .55f, 1f);
        if (fineApproach)
        {
            var remaining = (step.FineApproach ? target : next.Position) - frame.Position;
            var lastStep = frame.Position - (lastPosition ?? frame.Position);
            var speed = Svc.Condition[ConditionFlag.Mounted]
                ? WorldTravel.MappingNavigator.TravelCostModel.MountGroundSpeed2 : 2.4f;
            inputScale = finalApproach || step.FineApproach && step.Walk == WalkToggle.On
                ? SteeringInput.StandApproachScale(new(remaining.X, remaining.Z), new(lastStep.X, lastStep.Z), frame.Seconds)
                : SteeringInput.FineApproachScale(new(remaining.X, remaining.Z), new(lastStep.X, lastStep.Z), frame.Seconds, speed);
        }
        if (checkStall && !nearTakeoff && MovementAllowed && route.GroundLeg && !route.PrecisionExit && !route.ArrivalYaw.HasValue &&
            !step.Active && !frame.Jumping && next.Transfer == null && next.Type == WaypointKind.Default && target != frame.Position)
        {
            target = WalkTarget(frame, target);
            if (route.Count == 0 || back != null || along != null || leaving != null) return;
        }
        else ResetDetour();
        lastPosition = frame.Position;
        driver.Apply(frame.Position, finalApproach ? next.Position : target, finalApproach ? WalkToggle.On : step.Walk, MovementAllowed && !diving,
            !transfers.Controller.Active && !diving && !route.Flat, inputScale, allowCameraAlignment: !fineApproach, flightEnd: FlightEnd());
    }

    private bool TryHop(Vector3 position, Vector3 next)
    {
        if (!UseJumps || hopped || !route.GroundLeg || Svc.Condition[ConditionFlag.Mounted] || Horizontal(position, next) > 1 ||
            next.Y - position.Y is not (> 0.05f and <= 1) || !MotionDriver.UseAction(2))
            return false;
        hopped = true;
        progress.ResetStall();
        stuck.Reset();
        Svc.Log.Information("Hopping from {Position} toward {Waypoint}", position, next);
        return true;
    }

    private static float Horizontal(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    /// <param name="blame">Whether the jump itself is the reason.</param>
    private void Fail(TransferOutcome outcome, GroundTransfer? failed = null, string? why = null, bool blame = true)
    {
        if (!RememberFailedJump(failed, why, blame) && why != null) LogTrouble(why);
        if (recovery.Retry(route, outcome, failed, route.CanRetry)) Interrupt(stalled: false);
        else GiveUp(why ?? "a jump failed");
    }

    private void Interrupt(bool stalled)
    {
        if (stalled) LogTrouble($"stuck, looks for a new route from here{WhyNotBack()}", route.Count > 0 ? route[0].Position : null);
        var previous = route;
        var goal = previous.ReplanGoal;
        Stop();
        if (stalled) OnStuck?.Invoke(goal, !previous.Planar, previous.Range);
        else OnRepath?.Invoke(goal, !previous.Planar, previous.Range);
    }

    public void CheckRebuiltTiles(IReadOnlyList<(Vector2 Min, Vector2 Max)> tiles, IReadOnlyList<Vector3> switched)
    {
        if (!route.CanRetry || route.Count == 0 || route.RebuildPending) return;
        var from = Svc.Objects.LocalPlayer?.Position ?? route[0].Position;
        route.RecordRebuild(from, tiles);
    }
}
