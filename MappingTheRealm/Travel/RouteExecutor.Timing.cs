using System;
using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Runtime;

namespace MappingTheRealm;

// Measures how long the steps of a trip take. Waiting for a map to be built or for a fight to end does not count.
internal sealed partial class RouteExecutor
{
    private DateTime legStarted, legSeen, mountStarted;
    private double legWaited;
    private bool legFought;

    private void StartLeg(MappingCommand command)
    {
        (legStarted, legSeen, legWaited, legFought) = (DateTime.UtcNow, DateTime.UtcNow, 0, false);
        mountStarted = command is { Type: MappingCommandType.Move, GroundMovement: 1 or 2 } && !Svc.Condition[ConditionFlag.Mounted] &&
            !Svc.Condition[ConditionFlag.Diving] && !Svc.Condition[ConditionFlag.Swimming] ? legStarted : default;
    }

    private void TimeLeg(bool navigationReady)
    {
        if (activeCommand is null) return;
        var now = DateTime.UtcNow;
        if (!navigationReady && !Svc.Condition[ConditionFlag.BetweenAreas] && !Svc.Condition[ConditionFlag.BetweenAreas51])
            legWaited += (now - legSeen).TotalSeconds;
        legSeen = now;
        legFought |= Svc.Condition[ConditionFlag.InCombat];
        if (mountStarted == default) return;
        if (legFought || legWaited > 0) mountStarted = default;
        else if (Svc.Condition[ConditionFlag.Mounted])
        {
            localNavigation.TravelTime?.Invoke(TravelLeg.Mount, (float)(now - mountStarted).TotalSeconds);
            mountStarted = default;
        }
    }

    private void FinishLeg(MappingCommand command)
    {
        TravelLeg? leg = command.Type switch
        {
            MappingCommandType.Teleport => TravelLeg.Teleport,
            MappingCommandType.UseAethernet => TravelLeg.Aethernet,
            MappingCommandType.UseWarp => command.FromTerritoryId == command.TargetTerritoryId ? TravelLeg.LocalWarp : TravelLeg.Warp,
            MappingCommandType.WaitForTerritory when command.FromTerritoryId != command.TargetTerritoryId => TravelLeg.ZoneExit,
            _ => null
        };
        if (leg is { } kind && !legFought)
            localNavigation.TravelTime?.Invoke(kind, (float)((DateTime.UtcNow - legStarted).TotalSeconds - legWaited));
    }
}
