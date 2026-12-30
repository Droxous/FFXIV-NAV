using System.Numerics;

namespace MappingTheRealm.Runtime;

public static class FlightRules
{
    private const float Exact = 0.25f;
    private const float WidestPass = 2f;
    private const float LandingDistance = 5f;
    /// <summary>
    /// Seconds that a flight waits for a mount. Some plugins start the flight first and mount right after, and there is
    /// also a gap between the end of the cast and sitting on the mount.
    /// </summary>
    public const float MountGap = 3f;

    /// <summary>Seconds that a flight waits at most while the character is getting on a mount.</summary>
    public const float LongestMounting = 10f;

    /// <summary>
    /// How close to a point on the way counts as reaching it. In one frame the character moves farther than the exact
    /// tolerance when it is fast, and would then fly back and forth past the point.
    /// </summary>
    /// <param name="moved">Distance since the last frame.</param>
    public static float PassRadius(float moved) => Math.Clamp(moved, Exact, WidestPass);

    /// <summary>Whether a mounted character on the ground should take off for the way ahead.</summary>
    /// <param name="end">Where the flight ends. Close to it, the character has landed and stays on the ground.</param>
    public static bool TakesOff(Vector3 position, Vector3 next, Vector3 end) =>
        next.Y > position.Y || Vector3.Distance(position, end) > LandingDistance;

    /// <summary>Whether a flight cannot start because the character has no mount and is not getting on one. The last few steps it can walk.</summary>
    public static bool LacksMount(Vector3 position, Vector3 end, bool mounted, bool inAir, bool inWater, bool mounting) =>
        Vector3.Distance(position, end) > LandingDistance && !mounted && !inAir && !inWater && !mounting;
}
