using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class HeldWatchTests
{
    private static HeldWatch Hold(float seconds, bool inScene)
    {
        var watch = new HeldWatch();
        for (var i = 0; i < seconds * 10; i++) watch.Observe(true, inScene, default, 0.1f);
        return watch;
    }

    [Theory]
    [InlineData(60, false, true)]
    [InlineData(200, false, false)]
    [InlineData(900, true, true)]
    public void WaitsForTalksAndScenes(float seconds, bool inScene, bool waits) => Assert.Equal(waits, Hold(seconds, inScene).Waits);

    [Theory]
    [InlineData(1, false)]
    [InlineData(30, true)]
    public void ASceneCanLeaveTheCharacterElsewhere(float distance, bool elsewhere)
    {
        var watch = Hold(10, true);
        Assert.Equal(elsewhere, watch.Observe(false, false, new Vector3(distance, 0, 0), 0.1f));
        Assert.False(watch.Waits);
        Assert.False(watch.Observe(false, false, default, 0.1f));
    }
}
