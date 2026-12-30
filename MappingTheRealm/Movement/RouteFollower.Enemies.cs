using Dalamud.Game.ClientState.Conditions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MappingTheRealm.Navigation.Movement;

// Enemies only appear on the way, so a route may have to change for one after it was planned.
public sealed partial class RouteFollower
{
    private const float LookAhead = 45;
    private const float Moved = 8;
    private const long EnemyPauseMs = 4000;

    private readonly Dictionary<ulong, Vector2> askedFor = [];
    private long askedAt;
    private Vector3 askedGoal;

    /// <summary>Asks for a new route when a known enemy stands on the next part of this one.</summary>
    internal void KeepAway((ulong Instance, AvoidanceArea Area)[] enemies)
    {
        if (enemies.Length == 0 || Environment.TickCount64 - askedAt < EnemyPauseMs || route.Count == 0 || !route.CanRetry || !route.Flat ||
            !route.GroundLeg || route.SuppliedPath || route.RebuildPending || back != null || along != null || leaving != null || left != null || transfers.Busy || driver.UserInput ||
            Held || Svc.Condition[ConditionFlag.InCombat]) return;
        var goal = route.ReplanGoal;
        if (Vector3.Distance(goal, askedGoal) > 1) askedFor.Clear();

        List<Waypoint> next = [];
        var (at, length) = (seen, 0f);
        foreach (ref readonly var point in route.Remaining)
        {
            length += Horizontal(at, point.Position);
            next.Add(point);
            at = point.Position;
            if (length > LookAhead) break;
        }
        var inTheWay = TerritoryNavigation.Avoidable(enemies, seen, goal)
            .Where(e => TerritoryNavigation.Crosses(e.Area, seen, next)).ToArray();
        // When there was no way around it, asking again only helps after it has moved.
        if (!Array.Exists(inTheWay, e => !askedFor.TryGetValue(e.Instance, out var before) || Vector2.Distance(before, e.Area.Center) > Moved)) return;
        foreach (var (instance, area) in inTheWay) askedFor[instance] = area.Center;
        (askedAt, askedGoal) = (Environment.TickCount64, goal);
        Svc.Log.Information("Looking for a way around {Count} enemies near {Position}", inTheWay.Length, seen);
        route.RequestReplan();
    }
}
