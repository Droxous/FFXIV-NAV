namespace MappingTheRealm.Runtime;

/// <summary>Decides whether a trip to another zone teleports away before the map of this zone is ready, which the teleport doesn't need.</summary>
public sealed class MapWait
{
    /// <summary>Many maps only have to be read from a file, and are there by then.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(8);
    /// <summary>When it takes no longer than that, there may be a quicker way than the teleport.</summary>
    public static readonly TimeSpan WorthWaiting = TimeSpan.FromSeconds(20);

    private DateTime? began;
    private (DateTime Time, float Progress) first;
    private float latest;

    /// <summary>To be asked all the time while the map is being built.</summary>
    /// <param name="progress">From 0 to 1, or below 0 when it isn't known.</param>
    public bool LeavesNow(DateTime now, float progress)
    {
        if (began is null || progress < latest) first = (now, progress);
        began ??= now;
        latest = progress;
        var measured = now - first.Time;
        // It may just have gone from reading to building.
        if (now - began < Shortest || measured < Shortest / 2) return false;
        var done = progress - first.Progress;
        return done <= 0 || (1 - progress) / done * measured.TotalSeconds > WorthWaiting.TotalSeconds;
    }
}
