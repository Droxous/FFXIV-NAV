namespace MappingTheRealm.Runtime;

/// <summary>Counts how long the character has been standing still.</summary>
public struct StandstillTimer
{
    // A loading hitch must not count as a long time of standing still.
    private const float LongestFrame = 0.25f;

    private float seconds;

    public void Reset() => seconds = 0;

    /// <param name="moved">Distance since the last frame.</param>
    /// <param name="elapsed">Seconds since the last frame.</param>
    /// <param name="minimumSpeed">Up to this speed it counts as standing still.</param>
    /// <returns>Whether it has been standing still for the given time.</returns>
    public bool Observe(float moved, float elapsed, float minimumSpeed, float timeout)
    {
        if (elapsed > 0)
            seconds = moved <= minimumSpeed * elapsed ? seconds + MathF.Min(elapsed, LongestFrame) : 0;
        return seconds >= timeout;
    }
}
