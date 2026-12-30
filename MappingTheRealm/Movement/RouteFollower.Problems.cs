using Dalamud.Game.ClientState.Conditions;
using Lumina.Excel.Sheets;
using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace MappingTheRealm.Navigation.Movement;

// Records what happened whenever the character gets stuck or a jump fails, to copy it as text later.
public sealed partial class RouteFollower
{
    private static readonly string Version =
        typeof(RouteFollower).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
    private readonly ProblemLog problems;
    private Vector3 seen;
    private bool newMove;
    private const float NearbyReach = 5;
    private const int MostNearby = 8;

    private void LogTrouble(string what, Vector3? target = null)
    {
        var position = seen;
        Log(() => problems.Trouble(DescribeSituation(), what, DateTime.UtcNow, target is { } aim ? () => WhatIsInTheWay(position, aim) : null));
        Log(() => LogSurroundings(circlesFor.Territory, position));
    }

    // Collecting the collision takes too long for a frame.
    private void LogSurroundings(uint zone, Vector3 place)
    {
        if (!problems.NeedsGround(zone, place)) return;
        var nearby = Nearby(place);
        var ground = Svc.ClientState.TerritoryType == zone ? territory.Ground : null;
        _ = Task.Run(() =>
        {
            string? written = null;
            try { written = ground?.Collision(Surroundings.Around(place)) is { } body ? Surroundings.Write(body.Soup, place) : null; }
            catch (Exception e) { Svc.Log.Warning(e, "Could not record the ground around a problem"); }
            return Svc.Framework.RunOnFrameworkThread(() => Log(() => problems.Around(zone, place, nearby, written, DateTime.UtcNow)));
        });
    }

    /// <summary>What stands close by. Of players and their companions only how many there are.</summary>
    private static string? Nearby(Vector3 place)
    {
        var others = 0;
        var found = new List<(float Distance, string Text)>();
        foreach (var thing in Svc.Objects)
        {
            if (thing.EntityId == Svc.Objects.LocalPlayer?.EntityId) continue;
            var distance = Vector3.Distance(thing.Position, place);
            if (distance > NearbyReach + thing.HitboxRadius) continue;
            if (thing.ObjectKind is ObjectKind.EventNpc or ObjectKind.EventObj or ObjectKind.BattleNpc or ObjectKind.Aetheryte or ObjectKind.Treasure or ObjectKind.GatheringPoint)
                found.Add((distance, FormattableString.Invariant($"{thing.ObjectKind} {thing.BaseId} at {thing.Position:F1}, radius {thing.HitboxRadius:F1}")));
            else others++;
        }
        var parts = found.OrderBy(f => f.Distance).Take(MostNearby).Select(f => f.Text).ToList();
        if (others > 0) parts.Add($"{others} others");
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    /// <summary>Ends a route that cannot go on before its goal.</summary>
    /// <param name="reason">What is wrong, for the last failure and the record of problems.</param>
    private void StopFailed(string reason, Vector3? target = null)
    {
        LogTrouble($"{reason}, stops", target);
        GiveUp(reason);
    }

    /// <summary>The same when what went wrong is already recorded.</summary>
    internal void GiveUp(string reason)
    {
        LogGivingUp();
        Stop();
        OnGaveUp?.Invoke(FormattableString.Invariant($"{char.ToUpperInvariant(reason[0])}{reason[1..]}, at {seen:F1}"));
    }

    internal void LogStep(string what) => Log(() => problems.Note(circlesFor.Territory, seen, what, DateTime.UtcNow));

    /// <summary>Nothing tries to get on from here any more.</summary>
    private void LogGivingUp()
    {
        LogStep("gives up");
        Log(() => problems.GaveUp(DateTime.UtcNow));
    }

    private void LogRoute(List<Waypoint> route)
    {
        var asked = newMove;
        newMove = false;
        Log(() => problems.Planned(circlesFor.Territory, seen, () => Points(route, 0), DateTime.UtcNow, asked));
    }

    // At a duty gate it still goes on behind it.
    private void LogArrival(RouteCursor finished)
    {
        if (finished is { Count: 0, GateDestination: null, Source: GroundRoute { Goal: { } goal } } &&
            LastStretch.FallsShort(seen, goal, finished.Range))
        {
            finished.FellShort = true;
            Svc.Log.Information("The walkable area ends at {Position}, before {Goal}", seen, goal);
            StopFailed(FormattableString.Invariant($"no way over the last {Vector3.Distance(seen, goal):F1} yalms to the goal"), goal);
            return;
        }
        if (finished.GateDestination == null) Log(() => problems.Arrived(DateTime.UtcNow));
    }

    /// <summary>What planning a trip or a single move is doing right now, once it takes a moment.</summary>
    internal string? PlanningNow => TripPlanning ?? MovePlanning;
    internal string? TripPlanning { private get; set; }
    internal string? MovePlanning { private get; set; }

    /// <summary>Records that planning takes long. Nothing else would, since the character does not move meanwhile.</summary>
    internal void LogSlowPlanning(uint zone, Vector3 start, Vector3? goal, string destination, float seconds, string what) => Log(() =>
    {
        var situation = DescribeSituation(zone);
        problems.SlowPlanning(situation with { Position = start, Target = goal, Planned = [], Mode = destination.Length == 0 ? situation.Mode : $"{situation.Mode}, to {destination}" },
            seconds, what, DateTime.UtcNow);
    });

    internal void LogPlanningEnd(string end, IEnumerable<PlanningPart> parts) => Log(() => problems.PlanningEnded(end,
        [.. parts.Where(p => p.Seconds >= 0.5f).Select(p => FormattableString.Invariant($"{p.Name}: {p.Seconds:F1} s in all, {p.Times}x"))], DateTime.UtcNow));

    /// <summary>Whatever goes wrong while recording must not change how the character moves.</summary>
    private static void Log(System.Action record)
    {
        try { record(); }
        catch (Exception e) { Svc.Log.Warning(e, "Could not record a problem"); }
    }

    private ProblemContext DescribeSituation(uint? where = null)
    {
        var settings = NavigationPreferences.Current;
        var movement = settings.Movement;
        var zone = where ?? circlesFor.Territory;
        string style = movement.Style switch { 0 => "Direct", 1 => "Balanced", _ => "Gentle" };
        var mode = Svc.Condition[ConditionFlag.InFlight] ? "Flying" : Svc.Condition[ConditionFlag.Diving] ? "Diving" :
            Svc.Condition[ConditionFlag.Swimming] ? "Swimming" : Svc.Condition[ConditionFlag.Mounted] ? "Mounted" : "On foot";
        return new(zone, EnglishData.Row<TerritoryType>(zone)?.PlaceName.ValueNullable?.Name.ExtractText() ?? "", seen,
            route.Count > 0 ? route.ReplanGoal : null, Points(route.Source, Math.Max(0, route.Index - 1)), mode, Version,
            $"style {style}, jumps {OnOff(settings.Ground.AllowJumps && UseJumps)}, stop when stuck {OnOff(movement.StopOnStall)}, " +
            $"reroute when stuck {OnOff(movement.RetryOnStall)}");

        static string OnOff(bool value) => value ? "on" : "off";
    }

    private static PlannedPoint[] Points(List<Waypoint> route, int from)
    {
        var points = new PlannedPoint[Math.Max(0, route.Count - from)];
        for (var i = 0; i < points.Length; i++)
            points[i] = new(route[from + i].Position, route[from + i].Transfer is { Kind: not TransferKind.Link } jump ? jump.Plan.Kind.ToString() : null);
        return points;
    }

    private string? WhatIsInTheWay(Vector3 from, Vector3 target)
    {
        var heading = new Vector2(target.X - from.X, target.Z - from.Z);
        if (!OnGround || heading.LengthSquared() < 1e-4f) return null;
        if (territory.Ground is not { } ground || ground.WalkSnapshot(territory.CurrentKey) is not { } mesh)
            return "unknown, the data of the zone is not loaded";
        heading = Vector2.Normalize(heading) * 0.75f;
        var ahead = from + new Vector3(heading.X, 0, heading.Y);
        var poly = mesh.Locator.Locate(ahead, 1);
        if (poly == PolyRef.None) return "the walkable area of the zone map ends there";
        ahead.Y = mesh.Locator.HeightAt(poly, ahead.X, ahead.Z);
        var extent = new Vector3(3);
        if (ground.Collision(new(from - extent, from + extent)) is not { } body) return "unknown, the collision is not loaded";
        if (!body.SweepClear(from, ahead, -0.05f)) return "something at body height in the loaded collision";
        // The sweep has its lowest point half a yalm above the floor.
        var low = new Vector3(0, 0.35f, 0);
        return body.SweepClear(from - low, ahead - low, -0.05f) ? "nothing in the loaded collision, so the plugin cannot see it"
            : "something low in the loaded collision, such as a step or a rope";
    }
}
