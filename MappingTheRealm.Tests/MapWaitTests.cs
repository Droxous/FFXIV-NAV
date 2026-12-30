using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class MapWaitTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <returns>After how many seconds it leaves, or null.</returns>
    private static double? Leaves(Func<double, float> progress, double until = 120)
    {
        var wait = new MapWait();
        for (var seconds = 0.0; seconds < until; seconds += 0.25)
            if (wait.LeavesNow(Start.AddSeconds(seconds), progress(seconds))) return seconds;
        return null;
    }

    [Fact]
    public void It_leaves_when_the_map_takes_long()
    {
        Assert.InRange(Leaves(seconds => (float)seconds / 120)!.Value, 8, 9);
        Assert.InRange(Leaves(_ => 0.3f)!.Value, 8, 9);
        Assert.InRange(Leaves(_ => -1)!.Value, 8, 9);
    }

    [Fact]
    public void It_waits_when_the_map_is_ready_soon() => Assert.Null(Leaves(seconds => (float)seconds / 25, 25));

    [Fact]
    public void Building_is_judged_apart_from_reading()
    {
        // Reading is over after ten seconds, and building takes two minutes.
        Assert.InRange(Leaves(seconds => (float)(seconds < 10 ? seconds / 10 : (seconds - 10) / 120))!.Value, 14, 15);
    }
}
