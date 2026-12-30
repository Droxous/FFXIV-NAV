using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Runtime;
using MappingTheRealm.Transfers;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class MemoryTests : IDisposable
{
    private const uint Zone = 145;
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly (Vector3 Takeoff, Vector3 Landing) Jump = (new(30, 0, 29.4f), new(30, 0, 32));
    private readonly string folder = Directory.CreateTempSubdirectory("trouble").FullName;
    private string File => Path.Combine(folder, "sub", "trouble-spots.json");

    public void Dispose() => Directory.Delete(folder, true);

    private static Vector3 At(float x, float z, float y = 0) => new(x, y, z);

    private static GroundPath Find(TestScene scene, AvoidedJumps avoided, Vector3 from, Vector3 to)
    {
        HashSet<(int, int)> ids = [];
        avoided.AddIds(ids, scene.World);
        return new PolyanyaSearch(3000000).Find(scene.World, from, scene.Locator.Locate(from), to, scene.Locator.Locate(to),
            (tile, index) => !ids.Contains((tile, index)));
    }

    /// <summary>The order in which the plugin tries to find a route.</summary>
    private static (Vector3 Takeoff, Vector3 Landing)? NextJump(TestScene scene, FailedJumps jumps, DateTime now, Vector3 from, Vector3 to)
    {
        var levels = jumps.Avoided(Zone, now);
        foreach (var avoided in (AvoidedJumps[])[levels.Wide, levels.Exact, levels.Paused])
            if (Find(scene, avoided, from, to) is { Found: true, Transfers: [var transfer, ..] } path)
                return (path.Points[transfer.Takeoff], path.Points[transfer.Takeoff + 1]);
        return null;
    }

    private TroubleMemory Restart(TroubleMemory memory, DateTime now)
    {
        memory.Save(now);
        memory.Dispose();
        return new(File, now, e => throw e);
    }

    [Fact]
    public void A_blocked_jump_is_not_repeated_in_the_next_move_or_after_a_restart()
    {
        var (from, to) = (At(30, 20), At(30, 42));
        var memory = new TroubleMemory(File, Now, e => throw e);
        var first = NextJump(TestScene.WithGap(30, 31.5f), memory.Jumps, Now, from, to)!.Value;
        memory.Jumps.Failed(Zone, first.Takeoff, first.Landing, Now);
        memory = Restart(memory, Now);

        // The map is built again, and an entry in another zone changes nothing.
        memory.Jumps.Failed(1, At(30, 10), At(30, 12), Now);
        var second = NextJump(TestScene.WithGap(30, 31.5f), memory.Jumps, Now.AddHours(1), from, to)!.Value;
        Assert.True(Vector3.Distance(first.Takeoff, second.Takeoff) > 0.5f, $"{first} -> {second}");
    }

    [Fact]
    public void A_long_obstacle_is_passed_in_a_few_tries()
    {
        // A rope along the first part of the gap, which the map does not know.
        var scene = TestScene.WithGap(30, 31.5f);
        var (from, to) = (At(30, 20), At(30, 42));
        var jumps = new FailedJumps();
        var tries = 0;
        while (NextJump(scene, jumps, Now, from, to) is { } next && next.Takeoff.X is > 24 and < 36)
        {
            jumps.Failed(Zone, next.Takeoff, next.Landing, Now);
            Assert.InRange(++tries, 1, 10);
        }
        Assert.NotNull(NextJump(scene, jumps, Now, from, to));
    }

    [Fact]
    public void The_only_jump_is_still_used_and_paused_after_six_failures_in_a_row()
    {
        var jumps = new FailedJumps();
        for (var i = 1; i <= 6; i++)
        {
            Assert.False(jumps.Avoided(Zone, Now).Paused.Contains(Jump.Takeoff, Jump.Landing));
            Assert.True(jumps.Avoided(Zone, Now) is { HasLastResort: var last } && last == i > 1);
            jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now);
        }
        Assert.True(jumps.Avoided(Zone, Now.AddMinutes(9)).Paused.Contains(Jump.Takeoff, Jump.Landing));
        Assert.False(jumps.Avoided(Zone, Now.AddMinutes(11)).Paused.Contains(Jump.Takeoff, Jump.Landing));
        Assert.True(jumps.Avoided(Zone, Now.AddMinutes(11)).Exact.Contains(Jump.Takeoff, Jump.Landing));
        // One more try, then it waits again.
        jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now.AddMinutes(11));
        Assert.True(jumps.Avoided(Zone, Now.AddMinutes(20)).Paused.Contains(Jump.Takeoff, Jump.Landing));
    }

    [Fact]
    public void A_jump_that_works_is_forgotten_and_ends_the_row_of_the_ones_around_it()
    {
        var jumps = new FailedJumps();
        var other = At(2, 0);
        for (var i = 0; i < 3; i++) jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now);
        for (var i = 0; i < 2; i++) jumps.Failed(Zone, Jump.Takeoff + other, Jump.Landing + other, Now);
        Assert.True(jumps.Worked(Zone, Jump.Takeoff + other, Jump.Landing + other));
        Assert.Equal(1, jumps.Count);
        for (var i = 0; i < 5; i++)
        {
            Assert.False(jumps.Avoided(Zone, Now).Paused.Contains(Jump.Takeoff, Jump.Landing));
            jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now);
        }
        Assert.False(jumps.Worked(1, Jump.Takeoff, Jump.Landing));
        Assert.True(jumps.Worked(Zone, Jump.Takeoff, Jump.Landing));
        Assert.Same(AvoidedJumpLevels.None, jumps.Avoided(Zone, Now));
    }

    [Fact]
    public void Jumping_back_is_another_jump()
    {
        var jumps = new FailedJumps();
        for (var i = 0; i < 3; i++) jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now);
        Assert.False(jumps.Avoided(Zone, Now).Wide.Contains(Jump.Landing, Jump.Takeoff));
    }

    [Fact]
    public void Bouncing_off_a_rope_does_not_count_as_landing()
    {
        Assert.False(FailedJumps.Reached(Jump.Takeoff, Jump.Landing, At(30, 29.9f)));
        Assert.True(FailedJumps.Reached(Jump.Takeoff, Jump.Landing, At(30.4f, 31.5f)));
        Assert.True(FailedJumps.Reached(Jump.Takeoff, Jump.Landing, At(30, 34)));
        // Down on the right floor, but short of the landing point.
        Assert.True(FailedJumps.Reached(At(0, 0, 3), At(0, 2.4f), At(0, 1)));
        // Straight up onto something.
        Assert.True(FailedJumps.Reached(At(5, 5), At(5.2f, 5, 1), At(5, 5, 1)));
    }

    [Theory]
    [InlineData(3, 7.8f)]
    [InlineData(8, 6)]
    [InlineData(9.5f, 7.8f)]
    [InlineData(20, 12)]
    [InlineData(0.6f, 6)]
    public void A_drop_that_works_is_judged_on_the_ground(float drop, float speed) =>
        Assert.Equal(JumpResult.Worked, Fall(drop, speed, floor: 0));

    [Fact]
    public void Falling_past_the_landing_is_a_failure() => Assert.Equal(JumpResult.TooLow, Fall(5, 6, floor: -5));

    [Fact]
    public void A_drop_that_a_railing_stops_stays_open_until_it_gets_stuck()
    {
        var watch = new JumpWatch();
        watch.Left(At(0, 0, 5), At(0, 3));
        for (var i = 0; i < 150; i++) Assert.Equal(JumpResult.None, watch.Observe(At(0, 0.3f, 5), true, 1 / 60f));
        Assert.True(watch.Active && !watch.Reached(At(0, 0.3f, 5)));
        // Teleported.
        Assert.Equal(JumpResult.None, watch.Observe(At(200, 0, -40), true, 1 / 60f));
        Assert.False(watch.Active);
    }

    /// <summary>Walks off an edge at a height, with the landing point at height 0.</summary>
    private static JumpResult Fall(float drop, float speed, float floor)
    {
        const float dt = 1 / 60f;
        var time = MathF.Sqrt(2 * drop / 25);
        var watch = new JumpWatch();
        var position = At(0, 0, drop);
        watch.Left(position, At(0, 6 * time + 0.5f));
        for (var (t, fall) = (0f, 0f); t < 5; t += dt)
        {
            position.Z += speed * dt;
            // The first half yalm is still floor.
            var falling = position.Z > 0.5f && position.Y > floor;
            if (falling) position.Y = MathF.Max(floor, position.Y - (fall += 25 * dt) * dt);
            if (watch.Observe(position, !falling, dt) is not JumpResult.None and var result) return result;
        }
        return JumpResult.None;
    }

    [Fact]
    public void A_detour_does_not_lead_through_another_remembered_place()
    {
        // Two openings in a long wall, far from each other. Both are remembered.
        var scene = TestScene.AcrossTiles([new(2, 5.2f, 30, 30.5f), new(6.8f, 77, 30, 30.5f), new(80, 126, 30, 30.5f)]);
        StuckCircle[] places = [new(At(6, 30.2f), 1.5f), new(At(78.5f, 30.2f), 1)];
        var route = scene.Route(At(6, 20), At(6, 40), places)!;
        Assert.DoesNotContain(route.Zip(route.Skip(1)), leg => Enumerable.Range(0, 50).Any(i =>
            Vector3.Distance(Vector3.Lerp(leg.First, leg.Second, i / 50f), places[1].Center) < 0.7f));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 7)]
    [InlineData(3, 30)]
    [InlineData(5, 30)]
    public void Expires_after_a_time_that_depends_on_how_often_it_happened(int times, int days)
    {
        var memory = new TroubleMemory(null, Now);
        for (var i = 0; i < times; i++)
        {
            memory.Jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now);
            memory.Places.Hit(Zone, At(10, 10), new(0, 1), i, Now);
        }
        var before = Now.AddDays(days).AddMinutes(-1);
        Assert.True(memory.Jumps.Avoided(Zone, before).Exact.Contains(Jump.Takeoff, Jump.Landing));
        Assert.NotEmpty(memory.Places.Active(Zone, before));
        var after = Now.AddDays(days).AddMinutes(1);
        Assert.Same(AvoidedJumpLevels.None, memory.Jumps.Avoided(Zone, after));
        Assert.Empty(memory.Places.Active(Zone, after));
        Assert.Equal(0, memory.Count);
    }

    [Fact]
    public void Places_that_come_with_the_plugin_are_avoided_until_it_walks_through()
    {
        KnownPlace[] known = [new(Zone, At(30, 30)), new(Zone, At(50, 50)), new(1, At(30, 30))];
        TroubleMemory New(DateTime now) => new(File, now, e => throw e, known);
        var memory = New(Now);
        Assert.Equal([new(At(30, 30), 1.5f), new StuckCircle(At(50, 50), 1.5f)], memory.Places.Active(Zone, Now));
        // They are not what the user can see and clear, and they do not expire.
        Assert.Equal(0, memory.Count);
        memory.Clear();
        Assert.Equal(2, memory.Places.Active(Zone, Now.AddYears(1)).Length);

        // Getting stuck there makes it one of its own, which replaces the one that came with the plugin.
        memory.Places.Hit(Zone, At(50, 49.5f), new(0, 1), 1, Now);
        Assert.Equal(1, memory.CountIn(Zone));
        for (var z = 25f; z < 35; z += 0.1f) memory.Places.Walked(Zone, At(30, z));
        Assert.Equal([At(50, 50)], memory.Places.Active(Zone, Now).Select(c => c.Center));
        memory.Save(Now);
        memory.Dispose();
        memory = New(Now);
        Assert.Equal([At(50, 50)], memory.Places.Active(Zone, Now).Select(c => c.Center));
        Assert.Single(memory.Places.Active(1, Now));
        memory.Dispose();
        Assert.All(KnownTrouble.Places, p => Assert.True(p.Zone != 0 && TroubleMemory.Valid(p.Center)));
    }

    [Fact]
    public void A_place_where_it_got_stuck_is_avoided_after_a_restart()
    {
        // The nearest of two doors is blocked, which the map does not know.
        var scene = new TestScene([new(2, 20, 30, 30.5f), new(21.6f, 40, 30, 30.5f), new(41.6f, 62, 30, 30.5f)], new Block(20.5f, 21, 30, 30.5f));
        var (from, to) = (At(20.8f, 20), At(20.8f, 40));
        var memory = new TroubleMemory(File, Now, e => throw e);
        var first = Walker.Walk(scene, from, to, memory.Places);
        Assert.True(first.Arrived && first.TimesStuck > 0, first.ToString());
        memory = Restart(memory, Now);
        var second = Walker.Walk(scene, from, to, memory.Places);
        Assert.True(second is { Arrived: true, TimesStuck: 0 }, second.ToString());
    }

    [Fact]
    public void A_place_is_forgotten_only_when_the_character_gets_straight_through()
    {
        var places = new StuckSpots();
        places.Hit(Zone, At(10, 9.5f), new(0, 1), 1, Now);
        bool Walk(params Vector3[] way)
        {
            var forgot = false;
            for (var i = 1; i < way.Length; i++)
                for (var t = 0f; t <= 1; t += 0.02f) forgot |= places.Walked(Zone, Vector3.Lerp(way[i - 1], way[i], t));
            return forgot;
        }
        // Back from where it got stuck, up to it and back, past it, above it, and teleporting away from it.
        Assert.False(Walk(At(10, 9.6f), At(10, 5)));
        Assert.False(Walk(At(10, 5), At(10, 9.7f), At(10, 5)));
        Assert.False(Walk(At(9.2f, 5), At(9.2f, 15)));
        Assert.False(Walk(At(10, 5, 6), At(10, 15, 6)));
        Assert.False(Walk(At(10, 5), At(10, 10)));
        places.Walked(1, At(0, 0));
        Assert.False(Walk(At(50, 50), At(50, 60)));
        Assert.Equal(1, places.Count);
        Assert.True(Walk(At(10, 5), At(10, 15)));
        Assert.Equal(0, places.Count);
    }

    [Fact]
    public void Coming_back_later_starts_with_more_room_but_does_not_give_up_early()
    {
        var places = new StuckSpots();
        for (var i = 0; i < 3; i++) places.Hit(Zone, At(10, 10), new(0, 1), 1, Now);
        var later = Now.AddHours(3);
        Assert.Equal(7f, places.Hit(Zone, At(10, 10), new(0, 1), 2, later));
        Assert.Equal(10f, places.Hit(Zone, At(10, 10), new(0, 1), 2, later));
        Assert.Null(places.Hit(Zone, At(10, 10), new(0, 1), 2, later));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"Version\": 1, \"Places\": [")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    [InlineData("{ \"Version\": 2, \"Places\": 5 }")]
    [InlineData("{ \"Version\": 1, \"Places\": [null, { \"Zone\": 1 }], \"Jumps\": [null] }")]
    [InlineData("{ \"Version\": 1 }")]
    public void A_damaged_file_only_means_starting_over(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, content);
        var memory = new TroubleMemory(File, Now);
        Assert.Equal(0, memory.Count);
        memory.Jumps.Failed(Zone, Jump.Takeoff, Jump.Landing, Now);
        Assert.Equal(1, Restart(memory, Now).Count);
    }

    [Fact]
    public void Clears_one_zone_or_everything()
    {
        var memory = new TroubleMemory(File, Now, e => throw e);
        foreach (var zone in (uint[])[Zone, 1])
        {
            memory.Jumps.Failed(zone, Jump.Takeoff, Jump.Landing, Now);
            memory.Places.Hit(zone, At(10, 10), new(0, 1), 1, Now);
        }
        memory.Clear(Zone);
        Assert.Equal((0, 2), (memory.CountIn(Zone), memory.Count));
        memory = Restart(memory, Now);
        Assert.Equal((0, 2), (memory.CountIn(Zone), memory.Count));
        memory.Clear();
        Assert.Equal(0, Restart(memory, Now).Count);
    }

    [Fact]
    public void Stays_small_and_drops_the_oldest_first()
    {
        var memory = new TroubleMemory(null, Now);
        for (var i = 0; i < 300; i++)
        {
            memory.Jumps.Failed(Zone, At(i * 10, 0), At(i * 10, 3), Now.AddSeconds(i));
            memory.Places.Hit(Zone, At(i * 20, 0), new(0, 1), i, Now.AddSeconds(i));
        }
        Assert.InRange(memory.CountIn(Zone), 100, 150);
        Assert.True(memory.Jumps.Avoided(Zone, Now).Exact.Contains(At(2990, 0), At(2990, 3)));
        Assert.False(memory.Jumps.Avoided(Zone, Now).Exact.Contains(At(0, 0), At(0, 3)));
    }

    [Fact]
    public void A_jump_worked_out_on_the_spot_does_not_repeat_a_failed_one()
    {
        var scene = TestScene.WithGap(30, 31.5f);
        var target = At(30, 32.5f);
        var jumps = new FailedJumps();
        List<long> floor = [scene.Locator.Locate(At(30, 25))];
        (Vector3 Takeoff, long Poly, JumpPlan Plan)? Plan(AvoidedJumps avoided) =>
            new TransferGenerator(scene.Collision, TestScene.Body, new JumpPhysics()) { Avoided = avoided }
                .JumpTo(scene.World, scene.Locator, floor, target, 0.5f, [60], 3000, false, default);
        var first = Plan(AvoidedJumps.None)!.Value.Takeoff;
        jumps.Failed(Zone, first, target, Now);
        var second = Plan(jumps.Avoided(Zone, Now).Wide)!.Value.Takeoff;
        Assert.True(Vector3.Distance(first, second) > 0.5f, $"{first} -> {second}");
    }
}
