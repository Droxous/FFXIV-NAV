using Dalamud.Game.ClientState.Conditions;
using MappingTheRealm.Navigation.Terrain;
using System.Numerics;

namespace MappingTheRealm.Navigation.Movement;

public sealed partial class RouteFollower
{
    private static bool Free(WaypointKind kind) => kind is WaypointKind.None or WaypointKind.Default or WaypointKind.Unlandable;

    /// <summary>Where this flight ends or turns into something else, or null when the route is not a flight that can take off here.</summary>
    private Vector3? FlightEnd()
    {
        if (route.Planar || route.IsGround || !Free(route[0].Type) || !Svc.Condition[ConditionFlag.Mounted] || !TravelPlayer.CanFly) return null;
        var end = route[0].Position;
        foreach (ref readonly var point in route.Remaining)
        {
            if (!Free(point.Type)) break;
            end = point.Position;
        }
        return end;
    }
}
