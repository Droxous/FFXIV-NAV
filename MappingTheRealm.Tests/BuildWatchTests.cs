using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class BuildWatchTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_build_without_progress_counts_as_stalled_after_ten_minutes()
    {
        var watch = new BuildWatch();
        for (var s = 0; s < 600; s++) watch.Observe((1, 5), Start.AddSeconds(s));
        Assert.False(watch.Stalled);
        watch.Observe((1, 5), Start.AddSeconds(600));
        Assert.True(watch.Stalled);
        watch.Observe((1, 6), Start.AddSeconds(601));
        Assert.False(watch.Stalled);
    }

    [Fact]
    public void A_slow_build_never_counts_as_stalled()
    {
        var watch = new BuildWatch();
        for (var s = 0; s < 6 * 3600; s++)
        {
            watch.Observe(s / 500, Start.AddSeconds(s));
            Assert.False(watch.Stalled);
        }
    }

    [Fact]
    public void Time_without_the_game_running_does_not_count()
    {
        var watch = new BuildWatch();
        watch.Observe(1, Start);
        watch.Observe(1, Start.AddHours(8));
        Assert.False(watch.Stalled);
        watch.Observe(null, Start.AddHours(9));
        watch.Observe(1, Start.AddHours(9).AddSeconds(1));
        Assert.False(watch.Stalled);
    }
}
