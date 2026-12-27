using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class FlightTests
{
    private const float Frame = 1 / 60f;

    [Theory]
    [InlineData(1 / 144f)]
    [InlineData(1 / 60f)]
    [InlineData(1 / 15f)]
    public void Standing_still_takes_the_same_time_at_every_frame_rate(float frame)
    {
        var timer = new StandstillTimer();
        var seconds = 0f;
        do seconds += frame;
        while (!timer.Observe(0, frame, 0.05f, 1.5f) && seconds < 5);
        Assert.InRange(seconds, 1.45f, 1.5f + 1.5f * frame);
    }

    [Fact]
    public void One_long_frame_is_not_standing_still()
    {
        var timer = new StandstillTimer();
        Assert.False(timer.Observe(0, 1.9f, 0.05f, 1.5f));
        Assert.False(timer.Observe(0.3f, Frame, 0.05f, 1.5f));
        for (var i = 0; i < 80; i++) Assert.False(timer.Observe(0, Frame, 0.05f, 1.5f));
    }

    [Theory]
    [InlineData(0f, 0.25f)]
    [InlineData(0.1f, 0.25f)]
    [InlineData(1.33f, 1.33f)]
    [InlineData(30f, 2f)]
    public void A_fast_flight_passes_points_with_more_room(float moved, float radius) => Assert.Equal(radius, FlightRules.PassRadius(moved));

    [Fact]
    public void A_flight_takes_off_even_when_it_starts_downwards()
    {
        var roof = new Vector3(0, 25, 0);
        Assert.True(FlightRules.TakesOff(roof, new(30, 24, 0), new(150, 0, 0)));
        Assert.True(FlightRules.TakesOff(roof, new(30, 25, 0), new(150, 0, 0)));
        Assert.True(FlightRules.TakesOff(roof, new(0, 26, 0), new(1, 26, 0)));
        // It has just landed.
        Assert.False(FlightRules.TakesOff(roof, new(1, 24.8f, 0), new(1, 24.8f, 0)));
    }
}
