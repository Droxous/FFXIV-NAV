using System.Numerics;

namespace MappingTheRealm.Runtime;

public enum JumpResult { None, Worked, TooLow }

/// <summary>
/// Judges a jump or drop once the character is back on the ground. A route goes on to its next point earlier than
/// that, often while the character is still falling.
/// </summary>
public sealed class JumpWatch
{
    private const float Height = 1.5f;
    // The floor can go down behind the landing point.
    private const float Slope = 0.5f;
    private const float TooFar = 15f;
    private const float Settled = 0.1f;
    private const float Forget = 5f;

    private Vector3 takeoff, landing;
    private float seconds;
    private int frames;

    public bool Active { get; private set; }

    /// <summary>The character passed the takeoff.</summary>
    public void Left(Vector3 from, Vector3 to) => (takeoff, landing, seconds, frames, Active) = (from, to, 0, 0, true);

    public void End() => Active = false;

    /// <summary>Whether the character is on the other side already.</summary>
    public bool Reached(Vector3 position) => FailedJumps.Reached(takeoff, landing, position);

    public JumpResult Observe(Vector3 position, bool onGround, float elapsed)
    {
        if (!Active) return JumpResult.None;
        var away = WalkedTrail.Horizontal(position, landing);
        if (away > TooFar + WalkedTrail.Horizontal(takeoff, landing)) End();
        if (!Active || !onGround)
        {
            (seconds, frames) = (0, 0);
            return JumpResult.None;
        }
        seconds += elapsed;
        if (++frames < 3 || seconds < Settled) return JumpResult.None;

        var below = landing.Y - position.Y;
        if (below > Height + Slope * away)
        {
            End();
            return JumpResult.TooLow;
        }
        if (below >= -Height && Reached(position))
        {
            End();
            return JumpResult.Worked;
        }
        if (seconds > Forget) End();
        return JumpResult.None;
    }
}
