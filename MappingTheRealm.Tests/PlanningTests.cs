using System.Diagnostics;
using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class PlanningTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(200);
    private static Task<bool> Counts() => Task.FromResult(true);

    [Fact]
    public void Says_what_planning_is_doing_once_it_takes_a_moment()
    {
        Assert.Null(PlanningWatch.Describe("a flight search", 2.9f));
        Assert.Equal("A flight search, 12 s", PlanningWatch.Describe("a flight search", 12.4f));
        Assert.Equal("Trying the points around the target, 5 s",
            PlanningWatch.Describe("looking for a place to land next to the target, trying the points around the target", 5));
        Assert.Equal("Comparing ways, 5 s", PlanningWatch.Describe(null, 5));
        Assert.Equal("Waiting for the map of the zone (43%), 20 s", PlanningWatch.Describe("a walking search", 20, 0.43f));
        Assert.Equal("Waiting for the map of the zone (0%), 20 s", PlanningWatch.Describe("a walking search", 20, -1));
    }

    [Fact]
    public async Task Planning_that_is_fast_gives_its_result()
    {
        var (finished, result) = await new PlanningWatch().RunAsync(_ => Task.FromResult(7), Limit, Counts, default, Tick);
        Assert.True(finished);
        Assert.Equal(7, result);
    }

    [Fact]
    public async Task Planning_ends_at_the_limit_and_is_told_to_stop()
    {
        var stopped = false;
        var (finished, _) = await new PlanningWatch().RunAsync(async token =>
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { stopped = true; }
            return 1;
        }, Limit, Counts, default, Tick);
        Assert.False(finished);
        Assert.True(stopped);
    }

    [Fact]
    public async Task Planning_ends_even_when_something_ignores_the_limit()
    {
        var never = new TaskCompletionSource<int>();
        var time = Stopwatch.StartNew();
        var (finished, _) = await new PlanningWatch().RunAsync(_ => never.Task, Limit, Counts, default, Tick, TimeSpan.FromMilliseconds(100));
        Assert.False(finished);
        Assert.InRange(time.Elapsed.TotalSeconds, 0.15, 60);
    }

    [Fact]
    public async Task Waiting_for_the_map_does_not_count()
    {
        var ticks = 0;
        var (finished, result) = await new PlanningWatch().RunAsync(async token =>
        {
            await Task.Delay(Limit * 3, token);
            return 3;
        }, Limit, () => { ticks++; return Task.FromResult(false); }, default, Tick);
        Assert.True(finished);
        Assert.Equal(3, result);
        Assert.True(ticks > 0);
    }

    [Fact]
    public async Task Stopping_the_trip_is_not_a_timeout()
    {
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PlanningWatch().RunAsync(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 1;
        }, TimeSpan.FromMinutes(1), Counts, stop.Token, Tick));
    }

    [Fact]
    public async Task An_error_while_planning_comes_through() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PlanningWatch().RunAsync<int>(async _ =>
        {
            await Task.Yield();
            throw new InvalidOperationException();
        }, Limit, Counts, default, Tick));

    [Fact]
    public async Task An_error_because_of_the_limit_is_still_the_limit()
    {
        var (finished, _) = await new PlanningWatch().RunAsync<int>(async token =>
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { throw new InvalidOperationException("The local map is no longer available."); }
            return 1;
        }, Limit, Counts, default, Tick);
        Assert.False(finished);
    }

    [Fact]
    public async Task Knows_which_part_is_running_and_which_took_longest()
    {
        var watch = new PlanningWatch();
        PlanningPart? seen = null;
        await watch.RunAsync(async token =>
        {
            for (var i = 0; i < 3; i++)
                using (PlanningWatch.Part("points around the target"))
                using (PlanningWatch.Part("a flight search"))
                    await Task.Delay(60, token);
            using (PlanningWatch.Part("gates")) await Task.Delay(1, token);
            return true;
        }, TimeSpan.FromMinutes(1), () => { seen ??= watch.Running; return Counts(); }, default, Tick);
        Assert.Equal("points around the target, a flight search", seen?.Name);
        Assert.Null(watch.Running);
        var search = Assert.Single(watch.Parts(), p => p.Name == "points around the target, a flight search");
        Assert.Equal(3, search.Times);
        Assert.InRange(search.Seconds, 0.12f, 10);
        Assert.Equal("gates", watch.Parts()[^1].Name);
        Assert.Null(PlanningWatch.Part("nobody watches"));
    }

    [Fact]
    public void A_search_ends_at_its_limit_but_not_when_it_is_stopped()
    {
        static string Search(CancellationToken token)
        {
            while (true) { token.ThrowIfCancellationRequested(); Thread.Sleep(1); }
        }
        Assert.Equal("late", TimeLimit.Run(TimeSpan.FromMilliseconds(50), default, Search, () => "late"));
        using var stop = new CancellationTokenSource(50);
        Assert.ThrowsAny<OperationCanceledException>(() => TimeLimit.Run(TimeSpan.FromMinutes(1), stop.Token, Search, () => "late"));
    }

    [Fact]
    public void Looks_for_a_landing_from_the_end_of_the_way_back_to_its_start()
    {
        // Into a building: the last part has a roof, so the flight has to end farther out.
        Vector3[] way = [new(0, 0, 50), new(30, 0, 50)];
        var points = LandingPoints.BeforeEnd(default, way);
        Assert.Equal([new Vector3(24, 0, 50), new(18, 0, 50), new(6, 0, 50), new(0, 0, 32), new(0, 0, 0)], points.Select(p => new Vector3(
            MathF.Round(p.X, 3), p.Y, MathF.Round(p.Z, 3))));
        Assert.Equal([Vector3.Zero], LandingPoints.BeforeEnd(default, [new(3, 0, 0)]));
        Assert.Equal([Vector3.Zero], LandingPoints.BeforeEnd(default, []));
    }
}
