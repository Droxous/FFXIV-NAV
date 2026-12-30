using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace MappingTheRealm.Tests;

public sealed class GettingUnstuckTests(ITestOutputHelper output)
{
    private static readonly DateTime Now = new(2026, 1, 1);
    private sealed record Found(GroundPath Path);
    private static Vector3 At(float x, float z, float y = 0) => new(x, y, z);

    public static readonly TheoryData<string, Block[], Block, float[]> Obstacles = new()
    {
        { "post at a corner", [new(20, 40, 20, 40)], new(19.0f, 19.4f, 19.0f, 19.4f), [18.5f, 38, 38, 18.5f] },
        { "crate at the end of a wall", [new(30, 30.4f, 2, 40)], new(29.6f, 31, 40.6f, 41.4f), [28, 10, 32.4f, 10] },
        { "frame of a wide door", [new(2, 30, 30, 30.5f), new(33, 62, 30, 30.5f)], new(29.9f, 30.6f, 29.5f, 30), [12, 25, 48, 36] },
        { "hooked corner that traps", [new(20, 40, 20, 40)], new(18.6f, 18.8f, 18.8f, 20.6f), [19.4f, 38, 38, 18.5f] },
    };

    [Theory, MemberData(nameof(Obstacles))]
    public void Gets_past_an_obstacle_the_navmesh_does_not_know(string name, Block[] walls, Block unseen, float[] ends)
    {
        var scene = new TestScene(walls, unseen);
        var (from, to) = (At(ends[0], ends[1]), At(ends[2], ends[3]));
        var before = Walker.Walk(scene, from, to, new(), recover: false);
        var after = Walker.Walk(scene, from, to, new());
        output.WriteLine($"{name}: without recovery {before}\n  with recovery {after}");
        Assert.True(after.Arrived);
        Assert.InRange(after.LongestStandstill, 0, 3.5f);
    }

    [Theory]
    [InlineData(0.6f, 0.7f)]
    [InlineData(1.2f, 1.2f)]
    [InlineData(3f, 0.7f)]
    [InlineData(3f, 1.2f)]
    public void Gets_past_something_right_in_front_of_the_start(float width, float distance)
    {
        // After a teleport there is no way it came that it could walk back.
        var scene = new TestScene([], new Block(30 - width / 2, 30 + width / 2, 20 + distance, 20.5f + distance));
        var result = Walker.Walk(scene, At(30, 20), At(30, 50), new());
        output.WriteLine(result.ToString());
        Assert.True(result.Arrived);
        Assert.InRange(result.TimesStuck, 1, 2);
    }

    [Theory]
    [InlineData(1.5f, 0.65f)]
    [InlineData(3f, 0.8f)]
    [InlineData(4f, 1.2f)]
    public void Comes_from_another_side_when_something_blocks_the_goal(float width, float distance)
    {
        var scene = new TestScene([], new Block(30 - width / 2, 30 + width / 2, 40 - distance - 0.3f, 40 - distance));
        var result = Walker.Walk(scene, At(30, 20), At(30, 40), new());
        output.WriteLine(result.ToString());
        Assert.True(result.Arrived);
        Assert.InRange(result.TimesStuck, 1, 3);
    }

    [Fact]
    public void Steps_away_only_over_free_ground()
    {
        var corridor = new TestScene([new(2, 29.4f, 10, 30), new(30.6f, 62, 10, 30)]);
        var back = StepAway.Find(corridor.Locator, corridor.Collision, At(30, 20), new(0, 1));
        Assert.Equal(17, back!.Value.Z, 0.1f);

        var alcove = new TestScene([new(28, 32, 18, 19), new(28, 29.3f, 19, 30), new(30.7f, 32, 19, 30)]);
        Assert.Null(StepAway.Find(alcove.Locator, alcove.Collision, At(30, 20), new(0, 1)));
        Assert.Null(StepAway.Find(TestScene.WithFloors(true, new Block(20, 21.5f, 20, 21.5f)).Locator, null, At(20.7f, 20.7f), new(0, 1)));

        var asked = StepAway.Find(new TestScene([]).Locator, null, At(30, 20), new(0, 1), p => p.X > 31);
        Assert.True(asked!.Value.X > 31);
    }

    [Fact]
    public void Goes_wider_when_it_gets_stuck_twice_in_the_same_place()
    {
        // Wide enough that the first, small detour runs into it again.
        var scene = new TestScene([], new Block(27, 33, 29.8f, 30.2f));
        var result = Walker.Walk(scene, At(30, 10), At(30, 50), new(), outline: false);
        output.WriteLine(result.ToString());
        Assert.True(result.Arrived);
        Assert.InRange(result.TimesStuck, 2, 3);
    }

    [Fact]
    public void Gives_up_in_time_when_the_only_door_is_blocked()
    {
        var scene = new TestScene([new(2, 30, 30, 30.5f), new(31.6f, 62, 30, 30.5f)], new Block(30.5f, 31, 30, 30.5f));
        var spots = new StuckSpots();
        var first = Walker.Walk(scene, At(12, 25), At(48, 36), spots, move: 1);
        var second = Walker.Walk(scene, At(12, 25), At(48, 36), spots, move: 2);
        output.WriteLine($"{first}\n{second}");
        Assert.False(first.Arrived);
        Assert.Equal(4, first.TimesStuck);
        Assert.InRange(first.Seconds, 0, 40);
        // A later move does not start the whole routine over.
        Assert.Equal(2, second.TimesStuck);
    }

    [Fact]
    public void Walks_through_a_narrow_door_and_around_a_tight_corner_without_getting_stuck()
    {
        var door = new TestScene([new(2, 30, 30, 30.5f), new(31.2f, 62, 30, 30.5f)]);
        var corner = new TestScene([new(20, 40, 20, 40)]);
        foreach (var result in (WalkResult[])[Walker.Walk(door, At(12, 25), At(48, 36), new()),
                     Walker.Walk(corner, At(18.9f, 38), At(22, 19), new())])
            Assert.True(result is { Arrived: true, TimesStuck: 0 }, result.ToString());
    }

    [Fact]
    public void Still_uses_a_door_where_it_got_stuck_when_there_is_no_other_way()
    {
        var scene = new TestScene([new(2, 30, 30, 30.5f), new(31.6f, 62, 30, 30.5f)]);
        Assert.NotNull(scene.Route(At(12, 25), At(48, 36), new StuckCircle(At(30.8f, 30), 4)));
    }

    [Fact]
    public void Takes_a_second_door_when_there_is_one()
    {
        var scene = new TestScene([new(2, 20, 30, 30.5f), new(21.6f, 40, 30, 30.5f), new(41.6f, 62, 30, 30.5f)]);
        var from = At(20.8f, 20);
        var to = At(20.8f, 40);
        Assert.DoesNotContain(scene.Route(from, to)!, p => p.X > 30);
        Assert.Contains(scene.Route(from, to, new StuckCircle(At(20.8f, 30), 1.5f))!, p => p.X > 30);
    }

    [Fact]
    public void Can_still_jump_when_a_takeoff_is_avoided()
    {
        var scene = TestScene.WithGap(30, 31.5f);
        var (from, to) = (At(30, 20), At(30, 42));
        var normal = scene.Find(scene.World, scene.Locator, from, to);
        Assert.True(normal.Found && normal.Transfers!.Length == 1);
        var takeoff = normal.Points[normal.Transfers![0].Takeoff];

        var detour = StuckDetour.Plan(scene.World, scene.Locator, [new(takeoff, 2)], from, to, TestScene.Settings.SeamHeightTolerance,
            (world, locator) => scene.Find(world, locator, from, to) is { Found: true } path ? new Found(path) : null,
            found => (found.Path.Points, found.Path.Transfers is { Length: > 0 }))!.Path;
        var other = detour.Points[detour.Transfers![0].Takeoff];
        Assert.True(Vector3.Distance(takeoff, other) > 1.5f, $"{takeoff} -> {other}");
    }

    [Fact]
    public void A_blocked_jump_stays_excluded_when_the_ground_around_it_is_cut()
    {
        var scene = TestScene.WithGap(30, 31.5f);
        var (from, to) = (At(30, 20), At(30, 42));
        var failed = scene.Find(scene.World, scene.Locator, from, to).Transfers![0];
        var takeoff = scene.World.Tiles[failed.Tile].Transfers.Takeoff[failed.Index];
        var cut = AvoidCut.Create(scene.World, scene.Locator, new(10, 29), 2, TestScene.Settings.SeamHeightTolerance)!;

        // The same jump comes back under another id.
        var again = scene.Find(cut.World, cut.Locator, from, to).Transfers![0];
        Assert.NotEqual((failed.Tile, failed.Index), (again.Tile, again.Index));
        Assert.Equal((failed.Tile, failed.Index), TransferCopies.Original(scene.World, cut.World, again.Tile, again.Index));

        HashSet<(int, int)> excluded = [(failed.Tile, failed.Index)];
        TransferCopies.AddCopies(excluded, scene.World, cut.World);
        var other = new PolyanyaSearch(3000000).Find(cut.World, from, cut.Locator.Locate(from), to, cut.Locator.Locate(to),
            (tile, index) => !excluded.Contains((tile, index)));
        Assert.True(other.Found);
        Assert.NotEqual(takeoff, cut.World.Tiles[other.Transfers![0].Tile].Transfers.Takeoff[other.Transfers![0].Index]);
    }

    [Fact]
    public void A_stuck_place_around_the_goal_does_not_make_it_unreachable()
    {
        var scene = new TestScene([]);
        Assert.NotNull(scene.Route(At(30, 10), At(30, 40), new StuckCircle(At(30, 39.8f), 4)));
    }

    [Fact]
    public void Notices_sliding_but_not_a_slow_walk_or_a_loading_hitch()
    {
        var sliding = new StuckDetector();
        var seconds = 0f;
        while (!sliding.Observe(20 + 0.1f * MathF.Sin(seconds * 9), 1 / 60f)) seconds += 1 / 60f;
        Assert.InRange(seconds, 1.8f, 2.1f);

        var walking = new StuckDetector();
        for (var i = 0; i < 600; i++) Assert.False(walking.Observe(20 - i / 60f, 1 / 60f));

        var hitch = new StuckDetector();
        Assert.False(hitch.Observe(20, 1 / 60f));
        Assert.False(hitch.Observe(20, 5));
    }

    [Fact]
    public void Waits_for_a_landing_only_while_it_really_falls()
    {
        static float Wait(Func<float, float> height)
        {
            var watch = new AirborneWatch();
            var seconds = 0f;
            watch.Observe(At(10, 10, height(0)), false, 1 / 60f);
            while (seconds < 60 && watch.Observe(At(10, 10, height(seconds)), true, 1 / 60f)) seconds += 1 / 60f;
            return seconds;
        }

        // A high drop, hanging on something, and shaking between two walls.
        Assert.InRange(Wait(t => t < 5 ? -15 * t * t : 1000), 5, 8);
        Assert.InRange(Wait(t => t < 0.5f ? -10 * t : -5), 2, 3);
        Assert.InRange(Wait(t => MathF.Sin(20 * t)), 5, 11);

        var hitch = new AirborneWatch();
        Assert.True(hitch.Observe(At(10, 10), true, 20));
        Assert.False(hitch.Observe(At(10, 10), false, 1 / 60f));
    }

    [Fact]
    public void Notices_being_stuck_behind_a_moving_target()
    {
        // Following plans a new route several times a second, each with another length.
        var detector = new StuckDetector();
        var frames = 0;
        while (!detector.Observe(20 - frames / 20 % 5, 1 / 60f))
            if (++frames % 20 == 0) detector.NewRoute();
        Assert.InRange(frames, 110, 130);
    }

    [Fact]
    public void Joins_a_supplied_path_after_the_place_where_it_got_stuck()
    {
        Vector3[] path = [At(10, 10), At(20, 10), At(30, 10), At(30, 20)];
        Assert.Equal(1, StuckDetour.JoinAfter([new(At(15, 10), 1.5f)], path));
        Assert.Equal(1, StuckDetour.JoinAfter([new(At(30, 15), 1.5f)], path[2..]));
        Assert.Equal(0, StuckDetour.JoinAfter([new(At(50, 50), 1.5f)], path));
    }

    [Fact]
    public void Keeps_the_rest_of_a_supplied_path_that_comes_by_the_same_place_again()
    {
        Vector3[] loop = [At(10, 10), At(20, 10), At(20, 20), At(10, 20), At(10, 10), At(20, 10)];
        Assert.Equal(1, StuckDetour.JoinAfter([new(At(15, 10), 1.5f)], loop));
    }

    [Fact]
    public void Remembers_only_the_latest_place_apart_from_the_others()
    {
        var spots = new StuckSpots();
        var now = DateTime.UnixEpoch;
        Assert.Empty(spots.Latest);
        spots.Hit(1, At(10, 10), default, 1, now);
        spots.Hit(1, At(40, 40), default, 1, now);
        Assert.Equal(At(40, 40), Assert.Single(spots.Latest).Center);
        Assert.Equal(2, spots.Active(1, now).Length);
    }

    [Fact]
    public void Walks_back_the_way_it_came()
    {
        var trail = new WalkedTrail();
        for (var i = 0; i <= 40; i++) trail.Observe(At(10, 10 + i * 0.25f), 1 / 60f, true);
        for (var i = 0; i <= 40; i++) trail.Observe(At(10 + i * 0.1f, 20), 1 / 60f, true);
        var back = trail.Back(At(14, 20), 4.5f);
        Assert.InRange(Vector3.Distance(back[^1], At(14, 20)), 4.4f, 4.9f);
        Assert.Equal(10, back[^1].X, 0.01f);
    }

    [Fact]
    public void Never_walks_back_over_a_ledge_a_jump_or_a_teleport()
    {
        // Walked off a ledge without the game calling it a jump.
        var ledge = new WalkedTrail();
        for (var i = 0; i < 20; i++) ledge.Observe(At(10 + i * 0.3f, 10, 5), 1 / 60f, true);
        for (var i = 20; i < 30; i++) ledge.Observe(At(10 + i * 0.3f, 10, 3), 1 / 60f, true);
        Assert.All(ledge.Back(At(19, 10, 3), 10), p => Assert.Equal(3, p.Y));

        var jump = new WalkedTrail();
        for (var i = 0; i < 30; i++) jump.Observe(At(10 + i * 0.3f, 10), 1 / 60f, i is < 10 or > 15);
        Assert.All(jump.Back(At(19, 10), 10), p => Assert.True(p.X > 14.4f));

        var teleport = new WalkedTrail();
        for (var i = 0; i < 20; i++) teleport.Observe(At(i < 10 ? i * 0.3f : 40 + i * 0.3f, 10), 1 / 60f, true);
        Assert.All(teleport.Back(At(46, 10), 60), p => Assert.True(p.X > 40));
    }

    [Fact]
    public void A_slope_can_be_walked_back()
    {
        var trail = new WalkedTrail();
        for (var i = 0; i < 40; i++) trail.Observe(At(10 + i * 0.3f, 10, i * 0.3f), 1 / 60f, true);
        Assert.InRange(trail.Back(At(21.7f, 10, 11.7f), 7).Count, 20, 30);
    }

    [Fact]
    public void Jittering_in_a_corner_does_not_push_the_way_back_out_of_the_trail()
    {
        var trail = new WalkedTrail();
        for (var i = 0; i <= 40; i++) trail.Observe(At(10, 10 + i * 0.25f), 1 / 60f, true);
        for (var i = 0; i < 5000; i++) trail.Observe(At(10 + 0.5f * MathF.Sin(i * 0.7f), 20), 1 / 60f, true);
        Assert.True(Vector3.Distance(trail.Back(At(10, 20), 7)[^1], At(10, 20)) >= 6.9f);
    }

    [Fact]
    public void Walking_back_ends_when_that_way_is_blocked_too()
    {
        var back = new BackWalk([At(10, 9), At(10, 5)]);
        var frames = 0;
        while (back.Next(At(10, 10), 1 / 60f) != null) frames++;
        Assert.InRange(frames, 30, 60);
    }

    [Fact]
    public void Goes_farther_back_each_time_and_remembers_across_moves()
    {
        var spots = new StuckSpots();
        float? Hit(long move, double minutes = 0, uint zone = 1) => spots.Hit(zone, At(10, 10), new(1, 0), move, Now.AddMinutes(minutes));
        Assert.Equal([4.5f, 7, 10, null], (float?[])[Hit(1), Hit(1), Hit(1), Hit(1)]);
        Assert.Equal(4, spots.Active(1, Now)[0].Radius);
        Assert.Equal([10, null], (float?[])[Hit(2), Hit(2)]);
        Assert.Equal(4.5f, Hit(2, zone: 2));
        Assert.Empty(spots.Active(1, Now.AddDays(31)));
        Assert.Equal(4.5f, Hit(3, 31 * 24 * 60));
    }

    [Theory]
    [InlineData(20, 5)]
    [InlineData(30, 6)]
    public void Finds_the_end_of_something_wide(float width, int most)
    {
        var scene = new TestScene([], new Block(32 - width / 2, 32 + width / 2, 30, 31));
        var result = Walker.Walk(scene, At(32, 10), At(32, 50), new());
        output.WriteLine(result.ToString());
        Assert.True(result.Arrived);
        Assert.InRange(result.TimesStuck, 1, most);
    }

    [Fact]
    public void Goes_on_only_while_it_finds_other_parts_of_the_obstacle()
    {
        var spots = new StuckSpots();
        float? Hit(float x, long move = 1) => spots.Hit(1, At(x, 10), new(0, 1), move, Now);
        Assert.Equal([4.5f, 7, 10, 10, 10, null], (float?[])[Hit(10), Hit(12), Hit(15), Hit(19), Hit(6), Hit(26)]);
        Assert.Equal([10, null], (float?[])[Hit(12, 2), Hit(12, 2)]);
    }

    [Fact]
    public void A_wide_area_does_not_block_the_way_around_something_small()
    {
        // The other door is inside the area, but not right at the place.
        var scene = new TestScene([new(2, 28, 30, 30.5f), new(29.6f, 33, 30, 30.5f), new(34.6f, 62, 30, 30.5f)]);
        var (from, to) = (At(28.8f, 20), At(28.8f, 40));
        Assert.Contains(scene.Route(from, to, new StuckCircle(At(28.8f, 30), 9))!, p => p.X > 32.5f);
    }

    [Fact]
    public void Plans_around_a_wide_wall_that_only_the_collision_shows()
    {
        var scene = new TestScene([], new Block(27, 37, 30, 31));
        var result = Walker.Walk(scene, At(32, 10), At(32, 50), new(), check: true);
        Assert.True(result is { Arrived: true, TimesStuck: 0 }, result.ToString());
    }

    [Fact]
    public void Replans_in_one_place_only_so_often()
    {
        var limit = new ReplanLimit();
        // Loading: many in a few seconds. A long way: one every few yalms, for minutes.
        for (var i = 0; i < 30; i++) Assert.True(limit.TryAgain(At(10, 10), Now.AddSeconds(i * 0.5)));
        for (var i = 0; i < 200; i++) Assert.True(limit.TryAgain(At(20 + i * 4, 10), Now.AddSeconds(20 + i)));

        // Back and forth between two places without end.
        limit.Reset();
        var tries = 0;
        while (tries < 1000 && limit.TryAgain(At(tries % 2 * 8, 10), Now.AddSeconds(tries * 2))) tries++;
        Assert.InRange(tries, 15, 25);
    }

    [Fact]
    public void Walks_back_once_when_a_long_frame_went_past_the_goal()
    {
        var (goal, frame) = (At(10, 10), TimeSpan.FromSeconds(1 / 60f));
        var overshoot = new Overshoot();
        overshoot.Frame(frame);
        Assert.False(overshoot.WalkBack(At(10, 12), goal));
        overshoot.Frame(frame * 21);
        overshoot.Frame(frame);
        Assert.False(overshoot.WalkBack(At(10, 10.4f), goal));
        Assert.True(overshoot.WalkBack(At(10, 12), goal));
        overshoot.Frame(frame * 21);
        Assert.False(overshoot.WalkBack(At(10, 8), goal));
    }

    [Fact]
    public void One_move_cannot_bounce_between_places_forever()
    {
        var spots = new StuckSpots();
        var tries = 0;
        while (spots.Hit(1, At(tries * 20, 0), default, 1, Now) != null) tries++;
        Assert.Equal(12, tries);
    }
}
