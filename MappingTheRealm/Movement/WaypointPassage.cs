using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace MappingTheRealm.Navigation.Movement;

internal interface IWaypointConditions
{
    bool InFlight { get; }
    bool Diving { get; }
    bool OnClientPath { get; }
    bool IsExpired(GroundTransfer transfer);
    /// <summary>Whether a flight can go straight from one place to the other.</summary>
    bool ClearAhead(Vector3 from, Vector3 to);
}

internal readonly record struct WaypointPassage(int Passed, bool InRange = false)
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static WaypointPassage Evaluate<T>(RouteCursor route, Vector3 position, Vector3 previous,
        TimeSpan delta, float tolerance, bool nearTransfer, T conditions) where T : struct, IWaypointConditions
    {
        var path = route.Remaining;
        var current = position;
        var start = previous;
        var flat = route.Flat;
        if (flat) current.Y = start.Y = 0;
        // Something keeps the character from getting any closer, so close has to be good enough.
        var held = Vector3.Distance(position, previous) < (float)delta.TotalSeconds;
        for (int i = 0; i < path.Length; ++i)
        {
            ref readonly var point = ref path[i];
            if (point.Transfer is { Plan.WalkOffDrop: > 0 }) return new(i);
            if (point.Transfer is { Plan.Kind: not TransferKind.Drop } transfer && !conditions.IsExpired(transfer))
                return new(i);
            if (!nearTransfer && route.Range > 0 && Vector3.Distance(position, route.Goal) <= route.Range &&
                GroundTransferController.FinalHeightMatches(route.IsGround && route.HasTransfers, position, path[^1].Position) &&
                (!route.MustLand || !conditions.InFlight))
                return new(i, true);

            var last = i == path.Length - 1;
            if (last && route.ArrivalYaw.HasValue)
            {
                const float arrival = GroundRoute.FacingArrivalTolerance;
                var offset = position - point.Position;
                var atStand = offset.X * offset.X + offset.Z * offset.Z <= arrival * arrival &&
                    MathF.Abs(offset.Y) <= 0.02f && !conditions.InFlight;
                return new(atStand ? i + 1 : i);
            }
            if (last && !GroundTransferController.FinalHeightMatches(route.IsGround && route.HasTransfers, position, point.Position))
                return new(i);

            switch (point.Type)
            {
                case WaypointKind.ClientPath:
                    var distance = Vector3.Distance(position, previous);
                    var teleported = distance > 3 && distance > 50 * (float)delta.TotalSeconds;
                    return new(teleported || conditions.OnClientPath ? i + 1 : i);
                case WaypointKind.ClientPathEnd:
                    return new(conditions.OnClientPath ? i : i + 1);
                case WaypointKind.Dive:
                    return new(conditions.Diving ? i + 1 : i);
                case WaypointKind.Surface:
                    return new(conditions.Diving ? i : i + 1);
            }

            var target = point.Position;
            if (flat) target.Y = 0;
            var radius = point.BlendGround || point.NearWall && !last && !held ? Math.Min(tolerance, GroundRoute.TurnTolerance) : tolerance;
            if (nearTransfer && route.Jump == i + 1 && point.Transfer == null && !point.BlendGround &&
                Vector3.Distance(position, path[i + 1].Position) <= GroundTiles.Body.Radius)
                radius = GroundTiles.Body.Radius;
            var gap = RouteCursor.DistanceToSegment(target, current, start);
            // A fast flight can miss a point on the way. Going on is fine as long as that does not cut a corner into something.
            if (gap > radius && !last && !route.IsGround && !route.Planar && gap <= FlightRules.PassRadius(Vector3.Distance(position, previous)) &&
                path[i + 1].Type is WaypointKind.None or WaypointKind.Default && conditions.ClearAhead(position, path[i + 1].Position))
                continue;
            if (gap > radius ||
                (route.MustLand && last && conditions.InFlight) ||
                last && route.GroundLeg && route.Overshoot.WalkBack(position, point.Position))
                return new(i);
        }
        return new(path.Length);
    }
}
