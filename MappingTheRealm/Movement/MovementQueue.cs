using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.Navigation.Movement;
using static MappingTheRealm.Navigation.Movement.RouteDelivery;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace MappingTheRealm.Navigation;

public sealed class MovementQueue : IDisposable, IReceiver
{
    private readonly TerritoryNavigation territory;
    private readonly RouteFollower follower;
    private readonly RouteDelivery delivery;

    public bool TaskInProgress => delivery.Active;

    public MovementQueue(TerritoryNavigation manager, RouteFollower follow)
    {
        territory = manager;
        follower = follow;
        delivery = new(Plan);
        follower.OnStuck += OnStuck;
        follower.OnRepath += OnRepath;
        follower.OnSteppedBack += OnSteppedBack;
        follower.OnFlyOut += OnFlyOut;
        follower.OnGaveUp += OnGaveUp;
        territory.OnTilesRebuilt += OnTilesRebuilt;
    }

    public void Dispose()
    {
        follower.OnStuck -= OnStuck;
        follower.OnRepath -= OnRepath;
        follower.OnSteppedBack -= OnSteppedBack;
        follower.OnFlyOut -= OnFlyOut;
        follower.OnGaveUp -= OnGaveUp;
        territory.OnTilesRebuilt -= OnTilesRebuilt;
        delivery.Close();
    }

    internal int FailureCount { get; private set; }
    internal string? LastFailure
    {
        get;
        private set
        {
            field = value;
            FailureCount++;
        }
    }
    internal string? LastEvent { get; private set; }

    public void Stop()
    {
        if (delivery.Closed) return;
        LastEvent = "Local stop requested";
        interrupted = flyingOut = null;
        NavigationRecording.Active?.Record(LastEvent);
        var previous = follower.Waypoints;
        try
        {
            delivery.Cancel();
        }
        finally
        {
            if (ReferenceEquals(previous, follower.Waypoints)) follower.Stop();
        }
    }

    private readonly StallRetries stallRetries = new();
    private bool rideAround;

    private void OnStuck(Vector3 dest, bool fly, float range)
    {
        LastEvent = "Stuck";
        NavigationRecording.Active?.Record(LastEvent, $"At {Svc.Objects.LocalPlayer?.Position} on the way to {dest}");
        if (NavigationPreferences.Current.Movement.RetryOnStall && Svc.Objects.LocalPlayer is { } player &&
            stallRetries.TryAgain(player.Position))
            MoveTo(dest, fly, range, true);
        else follower.GiveUp("stuck");
    }

    // A route that got stuck, until the one replacing it is ready.
    private RouteCursor? interrupted;
    private List<Waypoint> rest = [];
    // A route that got stuck again and again, while a flight takes the character past that place.
    private RouteCursor? flyingOut;
    // The flight can also end without a word, for example when someone takes over the controls.
    internal bool FlyingOut => flyingOut is { } original && (delivery.Active || follower.FliesPastFor(original));

    /// <summary>Whether a new route is being planned because the given one got stuck.</summary>
    internal bool Replacing(RouteCursor route) => ReferenceEquals(route, interrupted) && delivery.Active || FlyingOut && ReferenceEquals(route, flyingOut);
    internal bool ReplacingAny => interrupted != null && delivery.Active || FlyingOut;

    private void OnFlyOut(RouteCursor route, Vector3 landing)
    {
        LastEvent = "Flies past";
        NavigationRecording.Active?.Record(LastEvent, $"From {Svc.Objects.LocalPlayer?.Position} to {landing} on the way to {route.ReplanGoal}");
        interrupted = flyingOut = route;
        var request = new Request(landing, Mode.Fly, 0);
        if (!delivery.Defer(request) && !Start(request, true)) interrupted = flyingOut = null;
    }

    private void OnSteppedBack(RouteCursor route)
    {
        if (ReferenceEquals(route, flyingOut)) flyingOut = null;
        LastEvent = route.Planar ? "Walked back" : "Flew back";
        NavigationRecording.Active?.Record(LastEvent, $"At {Svc.Objects.LocalPlayer?.Position} on the way to {route.ReplanGoal}");
        var goal = route.ReplanGoal;
        rest = [];
        if (route.SuppliedPath)
        {
            var points = route.Select(w => w.Position).ToArray();
            var join = route.Planar ? StuckDetour.JoinAfter(follower.LatestStuckPlace, points) : follower.FlightJoin(points);
            goal = route[join].Position;
            rest = route.Skip(join).ToList();
        }
        interrupted = route;
        var request = new Request(goal, route.Planar ? Mode.Walk : Mode.Fly, route.Range);
        if (!delivery.Defer(request) && !Start(request, true)) interrupted = null;
    }

    private void OnGaveUp(string reason)
    {
        flyingOut = null;
        LastFailure = reason;
    }

    private void OnRepath(Vector3 dest, bool fly, float range)
    {
        LastEvent = "Replan requested";
        NavigationRecording.Active?.Record(LastEvent, $"{dest}");
        var request = new Request(dest, fly ? Mode.Fly : Mode.Walk, range);
        if (!delivery.Defer(request)) Start(request, true);
    }

    private void OnTilesRebuilt(IReadOnlyList<(Vector2 Min, Vector2 Max)> tiles, IReadOnlyList<Vector3> changes) =>
        delivery.RecordRebuild(tiles);

    public void Update()
    {
        WatchPlanning();
        if (!delivery.NeedsUpdate) return;
        if (delivery.Retired && Svc.ClientState.IsLoggedIn && plannedIn == Svc.ClientState.TerritoryType)
        {
            delivery.Cancel();
            follower.GiveUp(RouteFollower.MapReloaded);
            return;
        }
        if (delivery.Deliver(this, out var preserveRecovery, territory.Ground?.CollisionVersion(), Environment.TickCount64,
                territory.UpdatingGate) is { } retry)
        {
            if (retry.GateDeadline != 0) NavigationRecording.Active?.Record("Retrying after ground update");
            Start(retry, preserveRecovery);
        }
        else if (delivery.Active)
            territory.ExpediteGateCheck();
    }

    private long planningStarted;
    private float planningReported;
    private bool planningRecorded;
    private Vector3 plannedFrom, plannedTo;
    private string searches = "";

    /// <summary>Records planning that takes long, since nothing else notices while the character stands still.</summary>
    private void WatchPlanning()
    {
        var seconds = (Environment.TickCount64 - planningStarted) / 1000f;
        follower.MovePlanning = !delivery.Active ? null
            : PlanningWatch.Describe(searches, seconds, territory.CurrentMap == null ? MathF.Max(0, territory.LoadTaskProgress) : null);
        if (!delivery.Active)
        {
            if (planningRecorded) follower.LogPlanningEnd(FormattableString.Invariant($"planning ended, {seconds:F0} s"), []);
            planningRecorded = false;
            return;
        }
        if (seconds - planningReported < ProblemLog.SlowPlanningSeconds) return;
        planningReported = seconds;
        planningRecorded = true;
        var what = territory.CurrentMap == null ? "waiting for the map of the zone" : searches;
        follower.LogSlowPlanning(plannedIn, plannedFrom, plannedTo, "", seconds, FormattableString.Invariant($"{what}, {seconds:F0} s so far"));
    }

    void IReceiver.Completed() => Svc.Log.Information("Pathfinding complete");

    void IReceiver.Follow(List<Waypoint> route, bool planar, float range, bool canRetry, bool resetRecovery)
    {
        if (resetRecovery) follower.BeginNewMove();
        LastEvent = route.Count == 0 ? "Empty route" : "Route accepted";
        NavigationRecording.Active?.Record(LastEvent, $"{route.Count} points");
        var replaced = interrupted;
        interrupted = null;
        if (resetRecovery) flyingOut = null;
        if (flyingOut is { } original && !planar)
        {
            if (route.Count == 0)
            {
                follower.LogStep("no flight past the place");
                OnSteppedBack(original);
                return;
            }
            follower.Move(route, false, 0, true);
            if (follower.Follows(route)) follower.Cursor.Onward = original;
            return;
        }
        if (replaced is { SuppliedPath: true })
        {
            // Without a way around, the supplied points are still the best guess.
            var joined = route.Exists(w => w.Transfer != null) ? route : [.. route];
            joined.AddRange(route.Count == 0 ? replaced : rest.Skip(1));
            route = joined;
        }
        if (route.Count == 0) LastFailure = route is LateRoute late ? late.Reason : "No route found";
        if (route is GroundRoute { ArrivalYaw: not null } || replaced is { AllowStallRetry: false }) canRetry = false;
        follower.Move(route, planar, range, canRetry);
        if (replaced == null || route.Count == 0 || !follower.Follows(route)) return;
        follower.Cursor.AllowStallRetry = replaced.AllowStallRetry;
        follower.Cursor.SuppliedPath = replaced.SuppliedPath;
        replaced.Successor = follower.Cursor;
    }

    void IReceiver.MissingJump(Vector3 destination)
    {
        LastFailure = $"No jump to {destination} found";
        Svc.Log.Error(LastFailure);
    }

    void IReceiver.Revalidate(IReadOnlyList<(Vector2 Min, Vector2 Max)> tiles) => follower.CheckRebuiltTiles(tiles, []);

    void IReceiver.Failed(Exception error)
    {
        interrupted = flyingOut = null;
        LastFailure = error.GetBaseException().Message;
        follower.LogStep("planning failed");
        NavigationRecording.Active?.Record("Planning failed", error.GetBaseException().GetType().Name);
        Svc.Chat.Print($"[{Svc.PluginInterface.Manifest.Name}] Failed to find path");
        Svc.Log.Error(error, "Failed to find path");
    }

    public bool MoveTo(Vector3 dest, bool fly, float range = 0, bool repath = false) =>
        Start(new(dest, fly ? Mode.Fly : Mode.Walk, range), repath);

    internal bool DropTo(Vector3 dest) => Start(new(dest, Mode.Walk, 0) { Direct = true }, false);

    internal bool RideAround(Vector3 position) => Start(new(position, Mode.RideAround, 0), false);

    public bool JumpTo(Vector3 dest) => Start(new(dest, Mode.Jump, 0), false);

    internal bool FollowDirect(List<Waypoint> route, bool planar, bool canRetry = false)
    {
        if (!delivery.TakeOver()) return false;
        rideAround = false;
        interrupted = flyingOut = null;
        stallRetries.Reset();
        follower.BeginNewMove();
        follower.Move(route, planar, 0, canRetry);
        return true;
    }

    private uint plannedIn;

    private bool Start(Request request, bool repath)
    {
        delivery.DiscardRetired();
        if (delivery.Closed) return false;
        if (TaskInProgress)
        {
            Svc.Log.Error("Pathfinding task is in progress...");
            return false;
        }

        if (repath) follower.PreserveTransferAttempts();
        else
        {
            interrupted = flyingOut = null;
            stallRetries.Reset();
            rideAround = request.Mode == Mode.RideAround;
            follower.BeginNewMove();
        }

        var ground = request is { Mode: Mode.Walk, Direct: false } && territory.HasDutyGates
            ? territory.Ground?.CollisionVersion() : null;
        plannedIn = Svc.ClientState.TerritoryType;
        if (planningRecorded) follower.LogPlanningEnd("another route was asked for", []);
        (planningStarted, planningReported, planningRecorded) = (Environment.TickCount64, 0, false);
        (plannedFrom, plannedTo) = (Svc.Objects.LocalPlayer?.Position ?? default, request.Destination);
        searches = request.Mode == Mode.Fly ? "a flight search" : request.Mode == Mode.Jump ? "looking for a jump" : "a walking search";
        delivery.Begin(request, territory.CurrentLoadToken, repath, ground);
        return true;
    }

    private Task<List<Waypoint>> Plan(Request request, CancellationToken token)
    {
        var (dest, mode, range) = request;
        if (mode == Mode.Jump)
        {
            var sprintReady = GroundMovement.SprintReady();
            Svc.Log.Info($"Queueing jump-to {dest:f3}");
            return territory.QueryGroundJump(Svc.Objects.LocalPlayer?.Position ?? default, dest, sprintReady, token);
        }

        var fly = mode == Mode.Fly;
        var tolerance = range > 0 ? $" within {range}y" : "";
        Svc.Log.Info($"Queueing {(fly ? "fly" : "move")}-to {dest:f3}{tolerance}");
        NavigationRecording.Active?.Record("Movement request", $"{mode} {Svc.Objects.LocalPlayer?.Position} -> {dest}{tolerance}");
        var excluded = follower.SnapshotFailedTransfers();
        // A caller that waits for exactly this goal must not be told that it arrived at a gate on the way.
        var exact = interrupted is { AllowStallRetry: false };
        return territory.QueryOwnGroundPath(Svc.Objects.LocalPlayer?.Position ?? default, dest, fly, range,
            excluded.Snapshot, excluded.Transfers, excluded.RetryFailedTransfer, excluded.Exhausted, token, rideAround: rideAround,
            approachGate: !exact && mode == Mode.Walk && range == 0 && territory.HasDutyGates, useJumps: follower.UseJumps,
            stuckArea: follower.FlightArea(dest));
    }

    internal async Task<GroundRoute?> PlanFacingWalk(Vector3 destination, float yaw, CancellationToken token)
    {
        var from = Svc.Objects.LocalPlayer?.Position ?? throw new InvalidOperationException("Local player is unavailable.");
        var result = await territory.QueryFacingWalk(from, destination, token);
        if (result is not GroundRoute { Count: > 0 } path || Vector2.DistanceSquared(
                new(path[^1].Position.X, path[^1].Position.Z), new(destination.X, destination.Z)) > 0.0001f ||
            MathF.Abs(path[^1].Position.Y - destination.Y) > GroundRoute.ArrivalHeightTolerance)
            return null;
        path[^1] = path[^1] with { Position = destination };
        path.ArrivalYaw = yaw;
        return path;
    }
}
