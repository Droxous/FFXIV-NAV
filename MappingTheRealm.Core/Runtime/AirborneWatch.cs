using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// Notices when the game says that the character jumps or falls, but it hangs somewhere. Everything that waits for
/// the landing would wait forever then.
/// </summary>
public sealed class AirborneWatch
{
    private const float Still = 0.3f;
    private const float Hanging = 2f;
    // No drop takes this long.
    private const float Longest = 10f;
    // A single long frame, such as a loading hitch, must not count as hanging.
    private const float LongestFrame = 0.1f;

    private Vector3 anchor;
    private float still, total;

    /// <returns>Whether it is really in the air.</returns>
    public bool Observe(Vector3 position, bool airborne, float elapsed)
    {
        if (!airborne)
        {
            (anchor, still, total) = (position, 0, 0);
            return false;
        }
        elapsed = Math.Clamp(elapsed, 0, LongestFrame);
        if (Vector3.Distance(position, anchor) > Still) (anchor, still) = (position, 0);
        still += elapsed;
        total += elapsed;
        return still < Hanging && total < Longest;
    }
}
