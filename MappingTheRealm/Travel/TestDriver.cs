using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Ground;
using MappingTheRealm.Navigation;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.WorldTravel.GameInterop;

namespace MappingTheRealm;

/// <summary>Sends the character to random places in the zone and writes down how it went.</summary>
internal sealed class TestDriver : IDisposable
{
    internal const int ShortestMinutes = 5, LongestMinutes = 120, UsualMinutes = 20;
    private const float Nearest = 25, Farthest = 200;
    private const float ExitDistance = 6;
    private const float LowHealth = 0.4f;
    private const float TakeOver = 0.3f;
    private const int KeptDrives = 20;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    private sealed record Saved(DriveResult?[]? Drives);

    private readonly NavigationSession session;
    private readonly SavedFile<Saved> file;
    private readonly string reportFile;
    private readonly List<DriveResult> drives = [];
    private readonly List<DriveTrip> trips = [];
    private readonly Random random = new();
    private CancellationTokenSource? running;
    private string? ended;
    private uint zone;
    private float input;
    private bool attacked;

    internal bool Running => running != null;
    internal string Status { get; private set; } = "";
    internal string? Report { get; private set; }

    internal TestDriver(NavigationSession session, string directory)
    {
        this.session = session;
        reportFile = Path.Combine(directory, "test-drive.txt");
        file = new(Path.Combine(directory, "test-drives.json"), static e => Svc.Log.Warning(e, "Could not read or save the test drives"));
        file.Load(saved => drives.AddRange((saved.Drives ?? []).OfType<DriveResult>().Where(d => d.Trips != null).TakeLast(KeptDrives)), drives.Clear);
        try
        {
            if (File.Exists(reportFile)) Report = File.ReadAllText(reportFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Svc.Log.Warning(e, "Could not read the last test drive");
        }
        session.NavigationStopped += OnStopped;
    }

    /// <returns>What to tell the player.</returns>
    internal string Start(int minutes)
    {
        if (Running) return "The test drive is already running.";
        if (Svc.Objects.LocalPlayer == null) return "Log in first.";
        if (session.Travel.IsPathing || session.Movement.TaskInProgress || session.Follower.Waypoints.Count != 0)
            return "Something moves the character already. Stop it before the test drive.";
        if (Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.InCombat]) return "Not possible in a duty or in combat.";
        if (session.Territory.CurrentGround == null || !session.Ground.JumpsReady) return "The map of this zone is not ready yet.";
        minutes = Math.Clamp(minutes, ShortestMinutes, LongestMinutes);
        (running, ended, zone, input) = (new(), null, Svc.ClientState.TerritoryType, 0);
        trips.Clear();
        Status = "Starting";
        _ = DriveAsync(TimeSpan.FromMinutes(minutes), running.Token);
        return $"Test drive for {minutes} minutes. Move the character or use /mtr stop to end it.";
    }

    internal void Stop(string reason)
    {
        if (running is not { IsCancellationRequested: false } active) return;
        ended ??= reason;
        active.Cancel();
        session.Travel.StopActiveRoute();
    }

    private void OnStopped() => Stop("it was stopped");

    internal void Update(float seconds)
    {
        if (!Running) return;
        input = session.Follower.OtherInput ? input + seconds : 0;
        if (Svc.ClientState.TerritoryType != zone) Stop("the character left the zone");
        else if (Svc.Objects.LocalPlayer is not { } player) return;
        else if (player.IsDead) Stop("the character died");
        else if (player.MaxHp > 0 && player.CurrentHp < player.MaxHp * LowHealth) Stop("health got low");
        else if (input >= TakeOver) Stop("you moved the character");
        attacked |= Svc.Condition[ConditionFlag.InCombat];
    }

    private async Task DriveAsync(TimeSpan time, CancellationToken token)
    {
        var started = DateTime.UtcNow;
        try
        {
            while (DateTime.UtcNow - started < time)
            {
                if (await Svc.Framework.RunOnFrameworkThread(NextGoal).WaitAsync(token) is not { } next)
                {
                    ended ??= "there is no place it can go to from here";
                    break;
                }
                await TripAsync(next.Kind, next.From, next.Goal, token);
                await Task.Delay(Pause, token);
            }
            ended ??= "the time was up";
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Svc.Log.Error(e, "The test drive failed");
            ended ??= $"of an error: {e.GetBaseException().Message}";
        }
        try
        {
            await Svc.Framework.RunOnFrameworkThread(() => Finish(started));
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "Could not write the report of the test drive");
        }
    }

    private async Task TripAsync(DriveKind kind, Vector3 from, Vector3 goal, CancellationToken token)
    {
        var began = DateTime.UtcNow;
        attacked = false;
        string? failure = null;
        try
        {
            await Svc.Framework.RunOnFrameworkThread(() =>
            {
                token.ThrowIfCancellationRequested();
                Status = FormattableString.Invariant($"Trip {trips.Count + 1}, {trips.Count(t => t.Failure == null)} arrived");
                return session.Travel.TestDriveAsync(zone, goal, kind, DrivePlan.Limit(Vector3.Distance(from, goal)));
            });
        }
        // It was only interrupted, so this trip says nothing.
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            ended ??= "something else took over the character";
            throw;
        }
        catch (Exception e)
        {
            failure = e.GetBaseException().Message;
        }
        await Svc.Framework.RunOnFrameworkThread(() => trips.Add(new(kind, from, goal, (float)(DateTime.UtcNow - began).TotalSeconds, failure,
            session.Problems.Problems.Where(p => p.At >= began).Sum(p => p.Troubles), attacked))).WaitAsync(token);
    }

    private (DriveKind Kind, Vector3 From, Vector3 Goal)? NextGoal()
    {
        if (Svc.Objects.LocalPlayer is not { } player || session.Territory.CurrentGround is not { } mesh) return null;
        var from = player.Position;
        var (world, locator) = (mesh.World, mesh.Locator);
        var start = locator.Locate(from, 3);
        if (start == PolyRef.None && !locator.Nearest(from, new(5, 5), 5, out start, out _)) return null;
        var reach = PieceReach.Get(world);
        var walking = reach.WalkingFrom([start]);
        var jumping = NavigationPreferences.Current.Ground.AllowJumps ? reach.Reached([start], static (_, _) => true) : walking;

        List<DriveKind> kinds = [DriveKind.Walk];
        if (NavigationPreferences.Current.Ground.AllowJumps) kinds.Add(DriveKind.Jump);
        if (TravelPlayer.TerritoryAllowsMounts && !MountAccess.ReadMapRestrictions().MountsDisabled)
        {
            kinds.Add(DriveKind.Ride);
            if (TravelPlayer.CanFly) kinds.Add(DriveKind.Fly);
        }
        // When it cannot get anywhere one way, the others may still work.
        for (var i = 0; i < kinds.Count; i++)
        {
            var kind = DrivePlan.Next(trips.Count + i, kinds);
            Func<long, bool> accept = kind switch
            {
                DriveKind.Jump => poly => jumping[reach.PieceOf(poly)] && !walking[reach.PieceOf(poly)],
                DriveKind.Fly => static _ => true,
                _ => poly => walking[reach.PieceOf(poly)]
            };
            if (DrivePlan.Goal(random, locator, from, Nearest, Farthest, accept, point => Allowed(point, kind == DriveKind.Fly) &&
                    (kind != DriveKind.Jump || CanReturn(point))) is { } goal)
                return (kind, from, goal);
        }
        return null;

        // Not down into a place that it cannot leave again.
        bool CanReturn(Vector3 point) => locator.Locate(point, 1) is var poly && poly != PolyRef.None &&
            reach.CanReach(poly, start, static (_, _) => true, CancellationToken.None);
    }

    private bool Allowed(Vector3 point, bool flying)
    {
        if (session.Territory.CurrentMap is not { } map) return false;
        if (map.ExitRanges.Exists(e => e.NearBounds(point, ExitDistance)) || map.RideRanges.Exists(e => e.NearBounds(point, ExitDistance))) return false;
        if (session.Areas.Any(a => a.Territory == zone && a.Penalty == 0 && a.Intersects(new(point.X, point.Z), new(point.X, point.Z)))) return false;
        // Only the highest floor is open to the sky.
        return !flying || session.Territory.FindPointOnFloor(point with { Y = 1024 }, 0.5f, allowUnreachable: false) is { } top &&
            MathF.Abs(top.Y - point.Y) < 1;
    }

    private void Finish(DateTime started)
    {
        var now = DateTime.UtcNow;
        running?.Dispose();
        running = null;
        var result = new DriveResult(zone, TravelTerritories.TerritoryName(zone), started,
            typeof(TestDriver).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown",
            (float)(now - started).TotalMinutes, ended ?? "it was stopped", [.. trips]);
        if (trips.Count == 0)
        {
            Status = $"Ended because {result.End}";
            Svc.Chat.Print($"[Tireless Navigation] Test drive ended because {result.End}.");
            return;
        }
        Status = DriveReport.Summary(result);
        Report = DriveReport.Text(result, drives.LastOrDefault(d => d.Zone == zone), [.. session.Problems.Problems.Where(p => p.At >= started)], now);
        drives.Add(result);
        if (drives.Count > KeptDrives) drives.RemoveAt(0);
        file.Save(new([.. drives]));
        try
        {
            File.WriteAllText(reportFile, Report);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Svc.Log.Warning(e, "Could not save the report of the test drive");
        }
        Svc.Chat.Print($"[Tireless Navigation] Test drive ended because {result.End}: {Status}. Copy the report under Settings > Navigation > Movement.");
    }

    public void Dispose()
    {
        session.NavigationStopped -= OnStopped;
        Stop("the plugin was closed");
        file.Dispose();
    }
}
