using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// After a long frame the character may already be well past the goal. It walks back once, so that a slow game cannot make it
/// go back and forth.
/// </summary>
public sealed class Overshoot
{
    private const float Far = 0.5f;
    private static readonly TimeSpan LongFrame = TimeSpan.FromSeconds(0.2);

    private bool walkedBack;
    private TimeSpan last, before;

    /// <summary>The step of a long frame shows only in the frame after it, so two of them are kept.</summary>
    public void Frame(TimeSpan length) => (before, last) = (last, length);

    /// <summary>Called when the last frame went past the goal.</summary>
    /// <returns>Whether to walk back to it instead of stopping here.</returns>
    public bool WalkBack(Vector3 position, Vector3 goal)
    {
        if (walkedBack || last < LongFrame && before < LongFrame || Vector2.Distance(new(position.X, position.Z), new(goal.X, goal.Z)) <= Far) return false;
        return walkedBack = true;
    }
}
