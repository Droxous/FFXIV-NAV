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
