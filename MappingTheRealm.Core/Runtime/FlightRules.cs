using System.Numerics;

namespace MappingTheRealm.Runtime;

public static class FlightRules
{
    private const float Exact = 0.25f;
    private const float WidestPass = 2f;

    /// <summary>
    /// How close to a point on the way counts as reaching it. In one frame the character moves farther than the exact
    /// tolerance when it is fast, and would then fly back and forth past the point.
    /// </summary>
    /// <param name="moved">Distance since the last frame.</param>
    public static float PassRadius(float moved) => Math.Clamp(moved, Exact, WidestPass);
}
