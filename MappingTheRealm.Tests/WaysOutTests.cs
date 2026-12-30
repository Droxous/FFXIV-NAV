using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace MappingTheRealm.Tests;

public sealed class WaysOutTests(ITestOutputHelper output)
{
    private const uint Zone = 140;
    private static readonly Vector3 Place = new(57.3f, 17.5f, 92.8f);
    private readonly WaysOut ways = new();
    private DateTime now = new(2026, 1, 1);
    private static Vector3 At(float x, float z) => new(x, 0, z);

    private WayOut Stuck(bool mayFly, Vector3? at = null, uint zone = Zone)
    {
        now = now.AddSeconds(5);
        return ways.Stuck(zone, at ?? Place, mayFly, now);
    }

    [Fact]
    public void Flies_out_after_three_failures_in_one_place()
    {
        Assert.Equal([WayOut.None, WayOut.None, WayOut.Fly, WayOut.Walk, WayOut.Walk, WayOut.Fly], Enumerable.Range(0, 6).Select(_ => Stuck(true)));
        Assert.Equal(6, ways.Times);
        Assert.Equal(2, ways.Tried(WayOut.Fly));
        Assert.Equal(2, ways.Tried(WayOut.Walk));
    }

    [Fact]
    public void Leaves_on_foot_where_it_cannot_fly() =>
        Assert.Equal([WayOut.None, WayOut.None, WayOut.None, WayOut.Walk, WayOut.Walk], Enumerable.Range(0, 5).Select(_ => Stuck(false)));

    [Theory, InlineData(true), InlineData(false)]
    public void Never_does_the_same_all_night(bool mayFly)
    {
        // Nobody helps, and whoever asked for the move asks again and again.
        var all = Enumerable.Range(0, 200).Select(_ => Stuck(mayFly)).ToArray();
        for (var i = 3; i + 4 <= all.Length; i++) Assert.Contains(all[i..(i + 4)], w => w != WayOut.None);
        // But it also gives whoever asked a chance to try something else.
        for (var i = 0; i + 10 <= all.Length; i++) Assert.Contains(WayOut.None, all[i..(i + 10)]);
    }

    [Fact]
    public void Counts_every_place_on_its_own_and_forgets()
    {
        Stuck(true);
        Stuck(true);
        Assert.Equal(WayOut.None, Stuck(true, Place + new Vector3(20, 0, 0)));
        Assert.Equal(WayOut.None, Stuck(true, Place + new Vector3(0, 10, 0)));
        Assert.Equal(WayOut.None, Stuck(true, zone: 138));
        Assert.Equal(WayOut.Fly, Stuck(true, Place + new Vector3(2, 0, 1)));
        now = now.AddMinutes(11);
        Assert.Equal(WayOut.None, Stuck(true));
        Stuck(true);
        ways.Clear();
        Assert.Equal(WayOut.None, Stuck(true));
    }

    [Fact]
    public void Lands_farther_on_along_the_way()
    {
        Vector3[] way = [At(0, 5), At(0, 40)];
        Assert.Equal(At(0, 8), LandingPoints.Past(default, way, 8, 80, p => p));
        // Water from 8 to 20 yalms.
        Assert.InRange(LandingPoints.Past(default, way, 8, 80, p => p.Z < 20 ? null : p)!.Value.Z, 20, 21.5f);
        Assert.Null(LandingPoints.Past(default, way, 8, 80, _ => null));
        Assert.Null(LandingPoints.Past(default, [At(0, 200)], 8, 80, p => p.Z < 90 ? null : p));
        // The goal is in reach before that.
        Assert.Equal(At(0, 7), LandingPoints.Past(default, [At(0, 7)], 8, 80, p => p));
    }

    [Fact]
    public void Lands_beside_the_place_when_the_goal_is_right_there()
    {
        var goal = new Vector3(59.5f, 17.5f, 92.5f);
        Assert.Null(LandingPoints.Past(Place, [goal], 8, 80, p => p));
        var landing = LandingPoints.Beside(Place, goal, 8, p => p)!.Value;
        Assert.Equal(8, WalkedTrail.Horizontal(landing, Place), 0.01f);
        Assert.InRange(WalkedTrail.Horizontal(landing, goal), 5, 7);
        Assert.True(LandingPoints.Beside(Place, goal, 8, p => p.X < Place.X ? p : null)!.Value.X < Place.X);
        Assert.Null(LandingPoints.Beside(Place, goal, 8, _ => null));
    }

    [Fact]
    public void Every_try_on_foot_leaves_in_another_direction()
    {
        var open = new TestScene([]);
        var points = Enumerable.Range(0, 6).Select(i => StepAway.Out(open.Locator, open.Collision, At(30, 30), new(0, 1), i)!.Value).ToArray();
        Assert.All(points, p => Assert.True(p.Free));
        Assert.True(points[0].Point.Z < 21);
        Assert.Equal(6, points.Select(p => p.Point).Distinct().Count());
    }

    [Fact]
    public void Leaves_through_the_only_opening()
    {
        // Closed in on three sides, and trying to go into the wall at the end.
        var pocket = new TestScene([new(28, 29, 20, 31), new(31, 32, 20, 31), new(28, 32, 31, 32)]);
        for (var tried = 0; tried < 4; tried++)
        {
            var (point, free) = StepAway.Out(pocket.Locator, pocket.Collision, At(30, 30), new(0, 1), tried)!.Value;
            Assert.True(free);
            Assert.True(point.Z < 28, $"{point}");
        }
    }

    [Fact]
    public void Tries_a_jump_when_no_direction_is_free()
    {
        // Something low that only the game's collision shows is all around.
        var scene = new TestScene([], new(29, 31, 28.9f, 29.4f), new(29, 31, 30.6f, 31.1f), new(28.9f, 29.4f, 29, 31), new(30.6f, 31.1f, 29, 31));
        var way = StepAway.Out(scene.Locator, scene.Collision, At(30, 30), new(0, 1), 0)!.Value;
        Assert.False(way.Free);
        Assert.Equal(3, WalkedTrail.Horizontal(way.Point, At(30, 30)), 0.01f);
        Assert.Null(StepAway.Out(scene.Locator, scene.Collision, At(30, 30), new(0, 1), 0, _ => false));
    }

    [Fact]
    public void Goes_on_farther_away_when_the_way_back_was_short()
    {
        var open = new TestScene([]);
        var point = StepAway.Farther(open.Locator, open.Collision, At(30, 30), At(30, 27.3f), 7)!.Value;
        Assert.Equal(7, WalkedTrail.Horizontal(point, At(30, 30)), 0.3f);
        Assert.Null(StepAway.Farther(open.Locator, open.Collision, At(30, 30), At(30, 23.2f), 7));
        // A wall behind: around to the side, never back past the place.
        var walled = new TestScene([new(20, 40, 25, 26)]);
        var side = StepAway.Farther(walled.Locator, walled.Collision, At(30, 30), At(30, 27.3f), 7)!.Value;
        Assert.True(WalkedTrail.Horizontal(side, At(30, 30)) > 3.7f && side.Z < 30, $"{side}");
    }

    [Fact]
    public void Gets_past_something_unknown_right_after_the_start_with_fewer_tries()
    {
        // Western La Noscea: it could only walk back 2.7 yalms, so every new route went past the same place again.
        var (before, after) = (0, 0);
        foreach (var width in (float[])[6, 10, 14, 20])
            foreach (var gap in (float[])[0.7f, 3.2f])
                foreach (var deep in (float[])[0, 5])
                {
                    float x0 = 30 - width / 2, x1 = 30 + width / 2, z = 20 + gap;
                    var wall = new Block(x0, x1, z, z + 0.5f);
                    var scene = deep == 0 ? new TestScene([], wall)
                        : new TestScene([], wall, new(x0, x0 + 0.4f, z - deep, z), new(x1 - 0.4f, x1, z - deep, z));
                    var (old, now) = (Tries(scene, false), Tries(scene, true));
                    output.WriteLine($"width {width}, distance {gap}, sides {deep}: stuck {old} times before, {now} now");
                    Assert.InRange(now, 1, 8);
                    before += old;
                    after += now;
                }
        output.WriteLine($"{before} before, {after} now");
        Assert.True(after < before * 0.8f);

        static int Tries(TestScene scene, bool improved)
        {
            var (spots, ways, at, stuck) = (new StuckSpots(), new WaysOut(), At(30, 20), 0);
            // Whoever asked for the move asks again every time it gives up.
            for (var move = 1; move <= 6; move++)
            {
                var result = Walker.Walk(scene, at, At(30, 50), spots, move, farther: improved, ways: improved ? ways : null, outline: false);
                (at, stuck) = (result.End, stuck + result.TimesStuck);
                if (result.Arrived) return stuck;
            }
            return 100;
        }
    }

    [Fact]
    public void Gets_out_when_every_new_route_goes_the_same_way()
    {
        // Something low to the front and left. The routes ignore what it learned, like in Western Thanalan.
        var scene = new TestScene([], new Block(26, 30.6f, 21, 21.5f));
        Vector3 to = At(30, 40);
        var tries = 0;
        Vector3[]? Same(StuckCircle[] _) => [to];
        var before = Walker.Walk(scene, At(30, 20), to, new(), plan: Same, outline: false);
        Assert.False(before.Arrived);
        // Whoever asked for the move asks again every time it gives up.
        var (spots, at, arrived) = (new StuckSpots(), At(30, 20), false);
        for (; tries < 6 && !arrived; tries++)
        {
            var result = Walker.Walk(scene, at, to, spots, move: tries + 1, ways: ways, plan: Same, limit: 60);
            (at, arrived) = (result.End, result.Arrived);
            output.WriteLine(result.ToString());
        }
        Assert.True(arrived);
    }

    [Fact]
    public void Remembers_a_place_it_could_not_walk_back_from()
    {
        // The record of the place does not depend on walking back, so the next route keeps away from it.
        var scene = new TestScene([]);
        var spots = new StuckSpots();
        spots.Hit(Zone, At(30, 30), new(0, 1), 1, now);
        var circles = spots.Active(Zone, now);
        Assert.Single(circles);
        var route = scene.Route(At(30, 20), At(30, 50), circles)!;
        Assert.True(route.Zip(route.Prepend(At(30, 20))).Min(leg => Distance(circles[0].Center, leg.Second, leg.First)) > 1);

        static float Distance(Vector3 p, Vector3 a, Vector3 b)
        {
            var t = Math.Clamp(Vector3.Dot(p - a, b - a) / MathF.Max(1e-6f, (b - a).LengthSquared()), 0, 1);
            return Vector3.Distance(p, a + (b - a) * t);
        }
    }
}
