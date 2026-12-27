namespace MappingTheRealm.Runtime;

/// <summary>Notices a build that says it is busy, but gets nothing done any more.</summary>
public sealed class BuildWatch
{
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);
    // The game was paused or the computer slept.
    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(5);

    private object? last;
    private DateTime seen;
    private TimeSpan idle;

    public bool Stalled => idle >= Limit;

    /// <param name="progress">Anything that changes with every part that gets done. Null while nothing is being built.</param>
    public void Observe(object? progress, DateTime now)
    {
        if (progress == null || !progress.Equals(last)) idle = TimeSpan.Zero;
        else if (now > seen) idle += now - seen < LongestGap ? now - seen : LongestGap;
        (last, seen) = (progress, now);
    }
}
