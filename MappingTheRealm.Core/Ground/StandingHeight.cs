using System.Numerics;
using MappingTheRealm.Geometry;

namespace MappingTheRealm.Ground;

/// <summary>
/// Where the character's feet really are. The navmesh is exact on even floor, but at steps, curbs and rocks it can be
/// more than a yalm off.
/// </summary>
public static class StandingHeight
{
    private const float EdgeReach = 0.6f;

    /// <param name="floor">A point on the navmesh.</param>
    public static Vector3 Correct(BodyQueries body, Vector3 floor)
    {
        if (body.HighestSupport(floor, body.Parameters.StepHeight, out var ground) && body.Clear(floor with { Y = ground }))
            return floor with { Y = ground };
        // No room on the ground there, so the edge next to it holds the body.
        return body.GroundSphereSupport(floor, EdgeReach, out var held) && body.Clear(floor with { Y = held }, -0.02f) ? floor with { Y = held } : floor;
    }
}
