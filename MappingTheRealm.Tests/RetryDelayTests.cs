using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class RetryDelayTests
{
    [Fact]
    public void Waits_longer_after_every_failure_but_never_gives_up()
    {
        var retry = new RetryDelay();
        var now = 1_000_000L;
        Assert.True(retry.Ready(now));
        foreach (var seconds in (int[])[30, 120, 600, 600, 600])
        {
            Assert.Equal(seconds, retry.Failed(now));
            Assert.False(retry.Ready(now + seconds * 1000 - 1));
            Assert.True(retry.Ready(now += seconds * 1000));
        }
    }

    [Fact]
    public void Starts_over_after_a_success()
    {
        var retry = new RetryDelay();
        retry.Failed(0);
        retry.Failed(0);
        retry.Reset();
        Assert.True(retry.Ready(0));
        Assert.Equal(30, retry.Failed(0));
    }
}
