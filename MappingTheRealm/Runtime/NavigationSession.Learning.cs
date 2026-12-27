using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using MappingTheRealm.Runtime;
using MappingTheRealm.WorldTravel;

namespace MappingTheRealm.Navigation;

// Learns how long travelling takes, and which enemies attack on their own so that routes on the ground keep away from them.
internal sealed partial class NavigationSession
{
    private const float EnemyInterval = 0.25f;
    private const float EnemySight = 80;
    // The routes know no floors here, so only enemies at about the same height count.
    private const float EnemyHeight = 12;
    // A fight takes longer than walking this far around, in yalms.
    private const float EnemyPenalty = 30;
    private const byte EnemyKind = 5;

    internal TravelTimes Times { get; }
    internal EnemyMemory Enemies { get; }
    private float sinceEnemies;

    private void UseTravelTimes()
    {
        var usual = MappingNavigator.TravelCostModel.LearnedTimes.Usual;
        MappingNavigator.TravelCostModel.Learned = new(
            Times.Seconds(TravelLeg.Teleport, usual.Teleport), Times.Seconds(TravelLeg.Aethernet, usual.Aethernet),
            Times.Seconds(TravelLeg.ZoneExit, usual.ZoneExit), Times.Seconds(TravelLeg.Warp, usual.Warp),
            Times.Seconds(TravelLeg.LocalWarp, usual.LocalWarp), Times.Seconds(TravelLeg.Mount, usual.Mount));
    }

    private void NoteTravelTime(TravelLeg leg, float seconds)
    {
        if (!Times.Observe(leg, seconds)) return;
        Svc.Log.Debug("{Leg} took {Seconds:F1} s", leg, seconds);
        UseTravelTimes();
    }

    private void WatchEnemies(float seconds)
    {
        if ((sinceEnemies += seconds) < EnemyInterval) return;
        sinceEnemies = 0;
        if (Svc.Objects.LocalPlayer is not { } player || Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56] ||
            Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51] || player.IsDead)
        {
            Territory.Enemies = [];
            return;
        }

        var position = player.Position;
        var seen = new List<SeenEnemy>();
        foreach (var thing in Svc.Objects)
            if (thing is IBattleNpc npc && (byte)npc.BattleNpcKind == EnemyKind && !npc.IsDead && npc.IsTargetable && npc.BaseId != 0 &&
                Vector3.Distance(npc.Position, position) <= EnemySight)
                seen.Add(new(npc.GameObjectId, npc.BaseId, npc.Position, npc.Level, npc.TargetObjectId == player.GameObjectId));

        var ground = !Svc.Condition[ConditionFlag.InFlight] && !Svc.Condition[ConditionFlag.Diving];
        if (Enemies.Observe(seen, position, player.Level, ground, Svc.Condition[ConditionFlag.InCombat],
                Svc.Targets.Target?.GameObjectId ?? 0, DateTime.UtcNow) is { } attacker)
            Svc.Log.Information("Enemy {Id} attacked on its own, routes keep {Room:F0} yalms away from it", attacker, Enemies.Find(attacker)!.Reach);

        if (!ground || !NavigationPreferences.Current.Movement.AvoidEnemies)
        {
            Territory.Enemies = [];
            return;
        }
        var zone = Svc.ClientState.TerritoryType;
        Territory.Enemies = [.. seen.Where(e => !e.Hunting && MathF.Abs(e.Position.Y - position.Y) <= EnemyHeight)
            .Select(e => (e, Room: Enemies.Room(e.Id, e.Level, player.Level))).Where(x => x.Room != null)
            .Select(x => (x.e.Instance, new AvoidanceArea("", zone, [new(x.e.Position.X, x.e.Position.Z)], x.Room!.Value, true, false, EnemyPenalty)))];
        Follower.KeepAway(Territory.Enemies);
    }
}
