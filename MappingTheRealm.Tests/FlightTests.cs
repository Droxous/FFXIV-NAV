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

    [Fact]
    public void Only_a_flight_from_the_ground_needs_a_mount()
    {
        Assert.True(Lacks());
        Assert.False(Lacks(mounted: true));
        Assert.False(Lacks(inAir: true));
        Assert.False(Lacks(inWater: true));
        Assert.False(Lacks(mounting: true));
        Assert.False(FlightRules.LacksMount(default, new(3, 0, 0), false, false, false, false));

        static bool Lacks(bool mounted = false, bool inAir = false, bool inWater = false, bool mounting = false) =>
            FlightRules.LacksMount(default, new(100, 0, 0), mounted, inAir, inWater, mounting);
    }

    [Fact]
    public void Planning_ends_after_the_limit()
    {
        var result = TimeLimit.Run(TimeSpan.FromMilliseconds(50), default, Endless, () => "late");
        Assert.Equal("late", result);
        Assert.Equal("done", TimeLimit.Run(TimeSpan.FromSeconds(10), default, _ => "done", () => "late"));

        using var cancelled = new CancellationTokenSource(50);
        Assert.ThrowsAny<OperationCanceledException>(() => TimeLimit.Run(TimeSpan.FromSeconds(10), cancelled.Token, Endless, () => "late"));

        static string Endless(CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Thread.Sleep(5);
            }
        }
    }

    [Fact]
    public void The_trail_leads_back_and_forgets_circles()
    {
        var trail = new FlownTrail();
        for (var x = 0f; x <= 40; x += 0.3f) trail.Observe(new(x, 10, 0), Frame, true);
        for (var angle = 0f; angle < 60; angle += 0.1f) trail.Observe(new(40 + 3 * MathF.Sin(angle), 10, 3 - 3 * MathF.Cos(angle)), Frame, true);
        Assert.True(trail.Points.Count < 65);

        var position = new Vector3(40, 10, 0);
        var way = trail.Back(position, 13);
        Assert.InRange(Vector3.Distance(way[^1], position), 13, 14.5f);
        Assert.All(way.Zip(way.Skip(1)), pair => Assert.True(Vector3.Distance(pair.First, pair.Second) < 6));

        trail.Observe(new(500, 10, 0), Frame, true);
        Assert.Single(trail.Points);
        trail.Observe(new(501, 10, 0), Frame, false);
        Assert.Empty(trail.Points);
    }

    [Fact]
    public void Flying_back_ends_at_the_end_and_when_blocked()
    {
        List<Vector3> path = [new(-3, 0, 0), new(-8, 1, 0)];
        var way = new FlyBack(path);
        var position = Vector3.Zero;
        var frames = 0;
        while (way.Next(position, Frame, 0.33f) is { } target)
        {
            position += Vector3.Normalize(target - position) * 20 * Frame;
            Assert.True(++frames < 60);
        }
        Assert.True(Vector3.Distance(position, path[^1]) <= 0.5f);

        way = new(path);
        for (frames = 0; way.Next(default, Frame, 0) != null; frames++) Assert.True(frames < 60);
        Assert.Null(new FlyBack([]).Next(default, Frame, 0));
    }

    [Fact]
    public void Every_try_at_the_same_obstacle_goes_farther_around_and_then_it_gives_up()
    {
        var trouble = new FlightTrouble();
        var goal = new Vector3(0, 0, 500);
        var (back, longest) = (0f, 0f);
        var tries = 0;
        while (trouble.Hit(new(tries * 6, 10, 0), Vector3.UnitZ, 1) is { } far)
        {
            var area = trouble.Area(goal, 1)!.Value;
            var length = Vector3.Distance(area.Start, area.End);
            Assert.True(far >= back && length > longest);
            // The area starts where the character is after going back.
            Assert.True(area.Radius < far);
            (back, longest) = (far, length);
            Assert.True(++tries < 10);
        }
        Assert.InRange(tries, 3, 5);
        Assert.Null(trouble.Area(goal, 1));
        Assert.NotNull(trouble.Hit(default, Vector3.UnitZ, 2));
    }

    [Fact]
    public void Many_different_places_also_end_the_move()
    {
        var trouble = new FlightTrouble();
        var tries = 0;
        while (trouble.Hit(new(tries % 2 * 300, 10, 0), Vector3.UnitZ, 1) != null) Assert.True(++tries < 20);
        Assert.InRange(tries, 5, 10);
    }

    [Fact]
    public void The_area_leaves_the_goal_free_and_ends_with_the_move()
    {
        var trouble = new FlightTrouble();
        trouble.Hit(default, Vector3.UnitZ, 1);
        Assert.True(trouble.Area(new(0, 0, 5), 1)!.Value.Radius < 4.5f);
        Assert.Null(trouble.Area(new(0, -20, 1), 1));
        Assert.Null(trouble.Area(new(0, 0, 500), 2));
    }

    [Fact]
    public void A_given_path_is_joined_behind_the_obstacle()
    {
        var trouble = new FlightTrouble();
        Vector3[] path = [new(0, 0, 3), new(0, 0, 5), new(0, 0, 30), new(0, 0, 60)];
        Assert.Equal(0, trouble.JoinAfter(path, 1));
        trouble.Hit(default, Vector3.UnitZ, 1);
        Assert.Equal(2, trouble.JoinAfter(path, 1));
    }

    [Fact]
    public void Without_a_trail_there_are_ways_to_the_sides_and_up()
    {
        var ways = FlightTrouble.WaysOut(default, new(0, -1, 5), 7);
        Assert.True(ways[0].Z < -6.9f);
        Assert.Contains(ways, p => p.X > 6.9f);
        Assert.Contains(ways, p => p.X < -6.9f);
        Assert.Contains(ways, p => p.Y > 6.9f);
        Assert.DoesNotContain(ways, p => p.Z > 0.01f || p.Y < -0.01f);
    }

    // Fast flights past points with a late reaction, and a wall that no map knows.
    [Fact]
    public void Circling_a_point_counts_as_stuck()
    {
        var stuck = new StuckDetector(4);
        var frames = 0;
        for (var angle = 0f; !stuck.Observe(50 + 3 * MathF.Sin(angle), Frame); angle += 0.1f) Assert.True(++frames < 60 * 8);
        Assert.True(frames > 60 * 3);

        stuck.Reset();
        for (var remaining = 100f; remaining > 0; remaining -= 0.5f * Frame) Assert.False(stuck.Observe(remaining, Frame));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(12)]
    public void A_flight_gets_around_a_wall_that_the_map_lacks(float halfWidth)
    {
        var goal = new Vector3(0, 10, 100);
        var position = new Vector3(0, 10, -60);
        List<Vector3> route = [goal];
        var (stuck, trail, trouble) = (new StuckDetector(4), new FlownTrail(), new FlightTrouble());
        FlyBack? back = null;
        for (var frame = 0; frame < 60 * 60; frame++)
        {
            trail.Observe(position, Frame, true);
            Vector3 target;
            if (back != null)
            {
                if (back.Next(position, Frame, 20 * Frame) is { } point) target = point;
                else
                {
                    back = null;
                    route = Around(position, goal, trouble.Area(goal, 1)!.Value);
                    stuck.Reset();
                    continue;
                }
            }
            else
            {
                while (route.Count > 1 && Vector3.Distance(position, route[0]) < 0.5f) route.RemoveAt(0);
                if (Vector3.Distance(position, goal) < 0.5f) return;
                target = route[0];
                var remaining = Vector3.Distance(position, target) + route.Zip(route.Skip(1)).Sum(p => Vector3.Distance(p.First, p.Second));
                if (stuck.Observe(remaining, Frame))
                {
                    var far = trouble.Hit(position, target - position, 1);
                    Assert.NotNull(far);
                    back = new(trail.Back(position, far.Value));
                    continue;
                }
            }
            var next = position + Vector3.Normalize(target - position) * 20 * Frame;
            // Held at the wall, without sliding off it.
            if (MathF.Sign(next.Z) == MathF.Sign(position.Z) || MathF.Abs(next.X) > halfWidth) position = next;
        }
        Assert.Fail($"Still at {position}");

        static List<Vector3> Around(Vector3 from, Vector3 to, StuckWall area) => [.. area.WaysAround(from, to, area.Radius).Left, to];
    }

    [Fact]
    public void An_obstacle_remembers_every_place_and_its_slant()
    {
        var trouble = new FlightTrouble();
        trouble.Hit(new(0, 10, 0), Vector3.UnitZ, 1);
        trouble.Hit(new(10, 10, 8), Vector3.UnitZ, 1);
        var wall = trouble.Area(new(0, 10, 200), 1)!.Value;
        foreach (var place in (Vector3[])[new(0, 0, 0), new(10, 0, 8), new(15, 0, 12), new(-5, 0, -4)])
            Assert.True(wall.Distance(place) < 1);
        // Next to it on both sides is free soon.
        Assert.True(wall.Distance(new(-4, 0, 5)) > wall.Radius);
    }

    [Fact]
    public void A_corner_is_left_farther_than_a_straight_wall()
    {
        var (straight, corner) = (new FlightTrouble(), new FlightTrouble());
        straight.Hit(default, Vector3.UnitZ, 1);
        corner.Hit(default, Vector3.UnitZ, 1);
        var back = straight.Hit(new(10, 0, 1), Vector3.UnitZ, 1);
        Assert.True(corner.Hit(new(6, 0, -10), Vector3.UnitZ, 1) > back);
        var (wall, pocket) = (straight.Area(new(0, 0, 200), 1)!.Value, corner.Area(new(0, 0, 200), 1)!.Value);
        Assert.True(pocket.Radius > wall.Radius);
        Assert.True(pocket.Distance(new(6, 0, -10)) < pocket.Radius);
    }

    [Fact]
    public void It_notices_sooner_after_the_first_time_in_a_move()
    {
        var trouble = new FlightTrouble();
        var first = Seconds(1);
        trouble.Hit(default, Vector3.UnitZ, 1);
        var second = Seconds(1);
        Assert.InRange(first, 3.5f, 4.5f);
        Assert.InRange(second, 1.5f, 2.5f);
        Assert.Equal(first, Seconds(2));

        float Seconds(long move)
        {
            trouble.NewRoute();
            var time = 0f;
            while (!trouble.Stuck(50, Frame, move)) Assert.True((time += Frame) < 10);
            return time;
        }
    }

    [Theory]
    [InlineData(0, -30, 5, 40)]
    [InlineData(-10, -8, 0, 9)]
    [InlineData(40, 1, -50, -2)]
    public void Both_ways_around_a_wall_keep_the_distance(float x1, float z1, float x2, float z2)
    {
        var wall = new StuckWall(new(-20, 0, -3), new(25, 0, 3), 5);
        Vector3 from = new(x1, 10, z1), to = new(x2, 30, z2);
        Assert.True(wall.Distance(from, to) < wall.Radius);
        var (left, right) = wall.WaysAround(from, to, wall.Radius * 1.02f);
        foreach (var way in new[] { left, right })
        {
            Vector3[] points = [from, .. way, to];
            Assert.True(points.Length > 3);
            for (var i = 1; i < points.Length; i++)
            {
                Assert.True(wall.Distance(points[i - 1], points[i]) >= wall.Radius);
                Assert.True(points[i].Y >= points[i - 1].Y);
            }
        }
        Assert.NotEqual(left[0], right[0]);
    }
}
