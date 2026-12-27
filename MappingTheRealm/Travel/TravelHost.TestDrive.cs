using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using MappingTheRealm.Ipc;
using MappingTheRealm.Runtime;

namespace MappingTheRealm;

internal sealed partial class TravelHost
{
    /// <summary>One trip of a test drive. It stays in the zone and never teleports or pays.</summary>
    internal Task TestDriveAsync(uint territory, Vector3 goal, DriveKind kind, TimeSpan limit) =>
        RunRouteAsync(UiOwner, "Test drive", $"{TerritoryLabels.ForLog(territory)}, position {goal}", async (nav, token) =>
        {
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
            timer.CancelAfter(limit);
            try
            {
                await nav.PathToAsync(territory, goal, timer.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException(FormattableString.Invariant($"Not there after {limit.TotalSeconds:F0} seconds."));
            }
        }, new()
        {
            StayInZone = true,
            UseAetherytes = false,
            UseAethernet = false,
            UseWarps = false,
            UseChocoboPorter = false,
            LandAndDismount = true,
            UseJumps = true,
            UseMount = kind is DriveKind.Ride or DriveKind.Fly,
            UseFlight = kind == DriveKind.Fly,
            MinMountDistance = kind == DriveKind.Ride ? 0 : null
        });
}
