using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// A cutscene or a talk in the middle of a walk keeps the character where it is, which does not mean that it is stuck.
/// </summary>
public struct HeldWatch
{
    // A talk that nobody answers must not keep a walk alive forever.
    private const float Longest = 180;

    // A loading hitch must not count as a long time.
    private const float LongestFrame = 0.25f;

    /// <summary>A scene can leave the character somewhere else, and the way from before does not fit there.</summary>
    private const float MovedAway = 5;

    private float seconds;
    private Vector3? since;

    /// <summary>The character is held, and that is no reason to give up.</summary>
    public bool Waits { get; private set; }

    /// <param name="held">The character is busy with something that lets it go again.</param>
    /// <param name="inScene">Scenes always end, however long they are.</param>
    /// <returns>Whether it was let go somewhere else than where it was held.</returns>
    public bool Observe(bool held, bool inScene, Vector3 position, float elapsed)
    {
        if (!held)
        {
            var moved = since is { } from && Vector3.Distance(from, position) > MovedAway;
            this = default;
            return moved;
        }
        since ??= position;
        if (!inScene) seconds += MathF.Min(elapsed, LongestFrame);
        Waits = seconds < Longest;
        return false;
    }
}
