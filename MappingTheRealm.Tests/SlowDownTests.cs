using MappingTheRealm.Navigation.Terrain;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>Sprinting toward a jump that was planned without Sprint.</summary>
public class SlowDownTests
{
    private const float Frame = 1 / 30f;

    [Fact]
    public void TurnsSprintOffWithoutStopping()
    {
        var slow = new SlowDown();
        Assert.Equal(SlowDownStep.TurnOff, slow.Update(true, 9, Frame));
        // It takes the server a moment.
        Assert.Equal(SlowDownStep.None, slow.Update(true, 8.8f, Frame));
        Assert.Equal(SlowDownStep.None, slow.Update(false, 8.6f, Frame));
        Assert.False(slow.Waiting);
    }

    [Fact]
    public void WaitsAtTheTakeoffWhenItStaysOn()
    {
        var slow = new SlowDown();
        slow.Update(true, 3, Frame);
        Assert.Equal(SlowDownStep.Stop, slow.Update(true, 3, Frame));
        Assert.True(slow.Waiting);
        Assert.Equal(SlowDownStep.None, slow.Update(false, 3, Frame));
        Assert.False(slow.Waiting);
    }

    [Fact]
    public void NeverWaitsForever()
    {
        var slow = new SlowDown();
        var waited = 0f;
        for (var t = 0f; t < 60; t += Frame)
            if (slow.Update(true, 3, Frame) != SlowDownStep.None) waited += Frame;
        Assert.InRange(waited, 20, 30);
        Assert.Equal(SlowDownStep.None, slow.Update(true, 3, Frame));
    }

    [Fact]
    public void AsksAgainOnlyNowAndThen()
    {
        var slow = new SlowDown();
        var asked = 0;
        for (var i = 0; i < 60; i++)
            if (slow.Update(true, 9, Frame) == SlowDownStep.TurnOff) asked++;
        Assert.InRange(asked, 3, 5);
    }
}
