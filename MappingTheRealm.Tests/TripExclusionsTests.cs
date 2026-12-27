using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class TripExclusionsTests
{
    [Fact]
    public void A_trip_survives_four_failed_transitions()
    {
        var trip = new TripExclusions();
        Assert.Empty(trip.Current);
        for (var i = 1u; i <= 4; i++) Assert.True(trip.Add(i));
        Assert.False(trip.Add(5));
        Assert.Equal([1, 2, 3, 4], trip.Current);
    }

    [Fact]
    public void The_same_transition_does_not_fail_twice()
    {
        var trip = new TripExclusions();
        Assert.True(trip.Add(7));
        Assert.False(trip.Add(7));
        Assert.False(trip.Add(0));
        Assert.Equal([7ul], trip.Current);
    }

    [Fact]
    public void The_way_out_of_the_water_does_not_count()
    {
        var trip = new TripExclusions();
        trip.AddArrival(9);
        for (var i = 1u; i <= 4; i++) Assert.True(trip.Add(i));
        Assert.Equal([1, 2, 3, 4, 9], trip.Current);
    }

    [Fact]
    public void Planning_ends()
    {
        var trip = new TripExclusions();
        var plans = 0;
        while (plans < 1000 && trip.NextPlan()) plans++;
        Assert.Equal(TripExclusions.MostPlans, plans);
    }
}
