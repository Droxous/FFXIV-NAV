namespace MappingTheRealm.Runtime;

/// <summary>
/// Notices that the character is trying to walk its route but gets no closer to the end of it.
/// Unlike a check for standing still, this also catches sliding along a wall and jittering in a corner.
/// </summary>
public sealed class StuckDetector(float seconds = 2f, float progress = 0.5f)
{
    // A single long frame, such as a loading hitch, must not count as two seconds of trying.
    private const float LongestFrame = 0.1f;

    private float best = float.PositiveInfinity;
    private float waited;
    private bool newRoute;

    public void Reset()
    {
        best = float.PositiveInfinity;
        waited = 0;
        newRoute = false;
    }

    /// <summary>Measures against a new route, without forgetting how long the character has been trying.</summary>
    public void NewRoute() => newRoute = true;

    /// <param name="remaining">Distance left along the route.</param>
    /// <param name="elapsed">Seconds since the last frame.</param>
    public bool Observe(float remaining, float elapsed)
    {
        if (newRoute) (best, newRoute) = (remaining, false);
        if (remaining <= best - progress)
        {
            best = remaining;
            waited = 0;
            return false;
        }
        waited += Math.Clamp(elapsed, 0, LongestFrame);
        return waited >= seconds;
    }
}
