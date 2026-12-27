using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class LoadRetryTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The seconds at which a map that never loads is tried again.</summary>
    private static List<int> Tries(LoadRetry retry, int seconds, Func<int, string>? map = null)
    {
        var tries = new List<int>();
        for (var s = 0; s <= seconds; s++)
            if (retry.Due(map?.Invoke(s) ?? "zone", true, false, Start.AddSeconds(s))) tries.Add(s);
        return tries;
    }

    [Fact]
    public void A_failed_map_is_tried_again_less_and_less_often()
    {
        var tries = Tries(new(), 3600);
        Assert.Equal([30, 151, 752, 1353, 1954, 2555, 3156], tries);
    }

    [Fact]
    public void Another_zone_starts_from_the_beginning() =>
        Assert.Equal([30, 151, 230], Tries(new(), 240, s => s < 200 ? "one" : "two"));

    [Fact]
    public void The_next_try_waits_until_the_character_stands_still()
    {
        var retry = new LoadRetry();
        for (var s = 0; s < 100; s++) Assert.False(retry.Due("zone", true, false, Start.AddSeconds(s), later: true));
        Assert.True(retry.Due("zone", true, false, Start.AddSeconds(100)));
    }

    [Fact]
    public void Only_a_try_within_three_minutes_is_worth_waiting_for()
    {
        var retry = new LoadRetry();
        List<int> soon = [];
        for (var s = 0; s <= 700; s += 10)
        {
            if (retry.Soon("zone", Start.AddSeconds(s))) soon.Add(s);
            retry.Due("zone", true, false, Start.AddSeconds(s));
        }
        // The third try comes ten minutes after the second one at 160 seconds.
        Assert.Equal([.. Enumerable.Range(0, 17).Select(i => i * 10), .. Enumerable.Range(59, 12).Select(i => i * 10)], soon);
        Assert.True(retry.Soon("another zone", Start));
        Assert.False(retry.Soon("", Start));
    }

    [Fact]
    public void A_map_that_loads_is_left_alone()
    {
        var retry = new LoadRetry();
        Assert.False(retry.Due("zone", true, false, Start));
        Assert.True(retry.Due("zone", true, false, Start.AddSeconds(30)));
        // It is being loaded, and then it is there.
        Assert.False(retry.Due("zone", false, false, Start.AddSeconds(300)));
        Assert.False(retry.Due("zone", false, true, Start.AddSeconds(301)));
        Assert.Equal(0, retry.Tries);
        // Nothing to load, such as while logged out.
        Assert.False(retry.Due("", true, false, Start.AddSeconds(400)));
        Assert.False(retry.Due("", true, false, Start.AddSeconds(4000)));
    }
}
