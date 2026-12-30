using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class TripWatchTests
{
    private const uint Zone = 140, Other = 141;
    private const string Goal = "Western Thanalan <300, 0, 0>";
    private const float Frame = 0.5f;
    private readonly TripWatch watch = new();
    private DateTime now = new(2026, 1, 1);

    private static readonly TeleportChoice Near = new(1, Zone, new(60, 0, 0), 100), Far = new(2, Zone, new(280, 0, 0), 100),
        Here = new(3, Zone, new(5, 0, 5), 0), Away = new(4, Other, default, 300);

    /// <returns>After how many seconds it counts as stalled, or null.</returns>
    private float? Run(Func<float, Vector3> way, float seconds, bool counts = true, Func<float, int>? step = null)
    {
        for (var t = 0f; t < seconds; t += Frame)
        {
            now = now.AddSeconds(Frame);
            watch.Observe(Zone, way(t), step?.Invoke(t) ?? 0, counts, Frame, now);
            if (watch.Stalled) return t;
        }
        return null;
    }

    [Fact]
    public void Notices_going_back_and_forth_in_one_place()
    {
        watch.Begin(Goal, now);
        var at = Run(t => new(10 * MathF.Sin(t / 3), 0, 8 * MathF.Cos(t / 7)), 600);
        Assert.InRange(at!.Value, TripWatch.Limit, TripWatch.Limit + 60);
    }

    [Fact]
    public void A_long_way_that_leads_away_from_the_goal_is_fine()
    {
        watch.Begin(Goal, now);
        Assert.Null(Run(t => new(-2 * t, t / 10, 0), 900));
    }

    [Fact]
    public void Waiting_does_not_count_and_a_finished_step_starts_again()
    {
        watch.Begin(Goal, now);
        Assert.Null(Run(_ => default, 900, counts: false));
        Assert.Null(Run(_ => default, 900, step: t => (int)(t / 100)));
    }

    [Fact]
    public void Goes_on_counting_when_the_same_trip_is_asked_for_again()
    {
        // It gives up every 40 seconds, and whoever asked tries again.
        for (var tries = 0; tries < 5 && !watch.Stalled; tries++)
        {
            watch.Begin(Goal, now);
            Run(_ => default, 40);
            now = now.AddSeconds(5);
        }
        Assert.True(watch.Stalled);
        watch.Begin("somewhere else", now);
        Assert.Equal(0, watch.Seconds);
        Run(_ => default, 100);
        now = now.AddMinutes(3);
        watch.Begin("somewhere else", now);
        Assert.Equal(0, watch.Seconds);
        Run(_ => default, 100);
        watch.Arrived();
        watch.Begin("somewhere else", now);
        Assert.Equal(0, watch.Seconds);
    }

    [Fact]
    public void Also_counts_trips_that_never_find_a_route()
    {
        for (var i = 0; i < 20 && !watch.Stalled; i++)
        {
            watch.Begin(Goal, now);
            now = now.AddSeconds(20);
        }
        Assert.True(watch.Stalled);
    }

    [Fact]
    public void Starts_over_from_the_aetheryte_closest_to_the_goal_and_takes_another_one_the_next_time()
    {
        TeleportChoice[] all = [Here, Near, Away, Far];
        TeleportChoice? Restart(Vector3? goal = null) => watch.Restart(all, Zone, default, Zone, goal ?? new(300, 0, 0), now);
        watch.Begin(Goal, now);
        Run(_ => default, 400);
        Assert.Equal(Far, Restart());
        Assert.False(watch.Stalled);
        Assert.Equal(Near, Restart());
        Assert.Null(Restart());
        // Half an hour later it may try again.
        now = now.AddMinutes(31);
        Assert.Equal(Far, Restart());
        watch.Begin("another goal", now);
        Assert.Equal(Near, Restart(new(50, 0, 0)));
    }

    [Fact]
    public void Starts_over_in_its_own_zone_when_the_goal_has_no_aetheryte()
    {
        watch.Begin(Goal, now);
        Assert.Equal(Near, watch.Restart([Away, Far, Near, Here], Zone, default, 999, null, now));
        Assert.Null(watch.Restart([Here], Zone, default, Zone, null, now));
        Assert.Null(watch.Restart([], Zone, default, Zone, null, now));
        // The aetheryte in another zone is only good when the goal is there.
        watch.Begin("elsewhere", now);
        Assert.Null(watch.Restart([Away], Zone, default, 999, null, now));
        Assert.Equal(Away, watch.Restart([Away], Zone, default, Other, null, now));
    }
}
