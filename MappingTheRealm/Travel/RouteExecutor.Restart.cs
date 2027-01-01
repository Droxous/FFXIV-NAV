using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Runtime;
using MappingTheRealm.WorldTravel.Models;

namespace MappingTheRealm;

// The last resort of a trip that does not get anywhere: teleport to an aetheryte and start over.
internal sealed partial class RouteExecutor
{
    private readonly TripWatch tripWatch = new();
    private bool watchTrip;

    /// <summary>Ends the current plan when the trip as a whole has not got anywhere for too long.</summary>
    private bool TripStalled()
    {
        if (!watchTrip || Svc.Objects.LocalPlayer is not { } player) return false;
        // The other steps have their own time limits, and without a map of the ground a step can only wait.
        var counts = activeCommand is { Type: MappingCommandType.Move } && IsReadyForMovement() && !Svc.Condition[ConditionFlag.InCombat] &&
            (localNavigation.IsPathRunning || localNavigation.MeshStatus() is not { GroundReady: false, IsBuilding: true });
        tripWatch.Observe(Svc.ClientState.TerritoryType, player.Position, CurrentRouteStepIndex, counts,
            (float)Svc.Framework.UpdateDelta.TotalSeconds, DateTime.UtcNow);
        if (!counts || !tripWatch.Stalled || routeCompletion is not { } completion) return false;

        var message = FormattableString.Invariant($"The trip did not get anywhere for {TripWatch.Limit / 60:F0} minutes, near {player.Position:F1}.");
        Svc.Log.Warning("Tireless Navigation: {Reason:l}", message);
        RecordRouteActivity("The trip does not get anywhere", message);
        StopInteractionLanding();
        CancelGroundExitPath();
        localNavigation.StopMovement();
        CompleteCommand(false);
        core.CancelExecution();
        activeCommand = null;
        commandIssued = false;
        commandPhase = 0;
        IsExecuting = false;
        completion.TrySetException(new RouteStepFailedException(message) { NoProgress = true });
        return true;
    }

    /// <returns>The aetheryte to start over from, or null when that is not possible or was tried already.</returns>
    private async Task<TeleportChoice?> FindRestartAsync(uint from, Vector3 start, uint goalTerritory, Vector3? goal, CancellationToken token)
    {
        var teleports = useAetherytes
            ? await RunSnapshotQueryAsync(from, start, snapshot => core.GetTeleports(snapshot, movementConfiguration), token).ConfigureAwait(false) : [];
        if (movementConfiguration.StayInZone) teleports = Array.FindAll(teleports, a => a.Territory == from);
        var choice = tripWatch.Restart(teleports, from, start, goalTerritory, goal, DateTime.UtcNow);
        if (choice is { } crystal)
        {
            if (ActiveReport is { } report) report.Restarts++;
            RecordRouteActivity("Teleporting to start over", $"Aetheryte {crystal.Id} in {TerritoryLabels.ForLog(crystal.Territory)}");
            Svc.Log.Warning("Tireless Navigation teleports to aetheryte {Id} in {Territory:l} to start the trip over", crystal.Id,
                TerritoryLabels.ForLog(crystal.Territory));
        }
        else Svc.Log.Warning("Tireless Navigation has no aetheryte left to start the trip over from");
        return choice;
    }

    private async Task<bool> BeginRestartAsync(uint from, Vector3 start, TeleportChoice crystal, CancellationToken token)
    {
        var started = await Svc.Framework.RunOnFrameworkThread(() =>
        {
            token.ThrowIfCancellationRequested();
            return Svc.ClientState.TerritoryType == from &&
                core.BeginTeleportExecution(from, start, crystal.Territory, crystal.Position, crystal.Id, 0, crystal.Fare);
        }).WaitAsync(token).ConfigureAwait(false);
        await ResetExecutionStateAsync(started, token).ConfigureAwait(false);
        return started;
    }
}
