using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace MappingTheRealm.Tests;

public sealed class OutlineWalkTests(ITestOutputHelper output)
{
    private static readonly Vector3 Start = new(30, 0, 20), Goal = new(30, 0, 50);

    private static (WalkResult Result, StuckSpots Spots) Walk(TestScene scene, bool outline = true, float speed = 6, Vector3? start = null, Vector3? goal = null)
    {
        var spots = new StuckSpots();
        return (Walker.Walk(scene, start ?? Start, goal ?? Goal, spots, ways: new WaysOut(), speed: speed, outline: outline), spots);
    }

    /// <summary>Unknown walls and pockets of several sizes, with something else next to them.</summary>
    private static IEnumerable<TestScene> Shapes()
    {
        foreach (var width in new[] { 6f, 10, 14, 20 })
            foreach (var offset in new[] { 0f, width / 3, -width / 3 })
                foreach (var depth in new[] { 0f, 2, 5 })
                {
                    var (x0, x1) = (30 - width / 2 + offset, 30 + width / 2 + offset);
                    var parts = new List<Block> { new(x0, x1, 35, 35.5f), new(x1 + 2.5f, x1 + 5.5f, 34, 36) };
                    if (depth > 0) parts.AddRange([new(x0, x0 + 0.5f, 35 - depth, 35), new(x1 - 0.5f, x1, 35 - depth, 35)]);
                    yield return new([], [.. parts]);
                }
    }

    [Theory]
    [InlineData(6)]
    [InlineData(13)]
    public void Gets_around_unknown_shapes_in_much_less_time(float speed)
    {
        var scenes = Shapes().ToArray();
        var runs = scenes.Select(s => (With: Walk(s, true, speed).Result, Without: Walk(s, false, speed).Result)).ToArray();
        var (with, without) = (runs.Sum(r => r.With.Seconds), runs.Sum(r => r.Without.Seconds));
        output.WriteLine($"with {with:F0} s, stuck {runs.Sum(r => r.With.TimesStuck)}, worst {runs.Max(r => r.With.Seconds):F0} s; " +
            $"without {without:F0} s, stuck {runs.Sum(r => r.Without.TimesStuck)}, arrived {runs.Count(r => r.Without.Arrived)}/{runs.Length}");
        Assert.All(runs, r => Assert.True(r.With.Arrived));
        Assert.True(with < without * 0.65f);
    }

    [Fact]
    public void The_next_trip_passes_the_obstacle_without_touching_it()
    {
        var scene = new TestScene([], new Block(23, 37, 35, 35.5f), new Block(23, 23.5f, 30, 35), new Block(36.5f, 37, 30, 35));
        var (first, spots) = Walk(scene);
        Assert.True(first is { Arrived: true, TimesStuck: 1 }, $"{first}");
        foreach (var (from, to) in new[] { (Start, Goal), (Goal, Start) })
        {
            var next = Walker.Walk(scene, from, to, spots, 2);
            output.WriteLine($"{next}");
            Assert.True(next is { Arrived: true, TimesStuck: 0, Seconds: < 12 }, $"{next}");
        }
    }

    [Fact]
    public void Turns_to_the_other_way_out_when_known_walls_close_the_side()
    {
        // The obstacle fills the corridor on one side up to the wall, so only the other side is open.
        foreach (var open in new[] { 1, -1 })
        {
            Block[] walls = [new(18, 20, 20, 50), new(40, 42, 20, 50)];
            var unknown = open > 0 ? new Block(20, 36, 35, 35.5f) : new Block(24, 40, 35, 35.5f);
            var (result, _) = Walk(new(walls, unknown), start: new(30, 0, 25), goal: new(30, 0, 48));
            output.WriteLine($"{result}");
            Assert.True(result.Arrived && result.Seconds < 40, $"{result}");
        }
    }

    [Fact]
    public void Takes_the_other_hand_after_one_led_nowhere_and_then_something_else()
    {
        var (spots, now) = (new StuckSpots(), new DateTime(2026, 1, 1));
        spots.Hit(1, Start, new(0, 1), 1, now);
        Assert.Equal(1, spots.SideToTry(1));
        spots.Trace([Start], 1, false);
        spots.Hit(1, Start, new(0, 1), 1, now);
        Assert.Equal(-1, spots.SideToTry(1));
        spots.Trace([Start], -1, false);
        Assert.Equal(0, spots.SideToTry(1));
        spots.Hit(1, Start, new(0, 1), 1, now);
        Assert.Equal(0, spots.SideToTry(1));
        // The next move may try again.
        spots.Hit(1, Start, new(0, 1), 2, now);
        Assert.Equal(1, spots.SideToTry(1));
    }

    [Fact]
    public void The_outline_is_saved_and_forgotten_with_the_place()
    {
        var (spots, now) = (new StuckSpots(), new DateTime(2026, 1, 1));
        spots.Hit(1, Start, new(0, 1), 1, now);
        spots.Trace([.. Enumerable.Range(0, 100).Select(i => Start + new Vector3(0.5f * i, 0, 0))], 1, true);
        var saved = System.Text.Json.JsonSerializer.Serialize(spots.Save(now), new System.Text.Json.JsonSerializerOptions { IncludeFields = true });
        var loaded = new StuckSpots();
        loaded.Load(System.Text.Json.JsonSerializer.Deserialize<StuckPlace[]>(saved, new System.Text.Json.JsonSerializerOptions { IncludeFields = true })!, now);
        Assert.Equal(spots.Active(1, now), loaded.Active(1, now));
        Assert.Equal(25, loaded.Active(1, now).Length);
        for (var z = 15f; z < 25; z += 0.1f) loaded.Walked(1, new(30, 0, z));
        Assert.Empty(loaded.Active(1, now));
    }

    [Fact]
    public void Many_outlines_do_not_make_planning_slow()
    {
        var scene = new TestScene([new(20, 22, 10, 40), new(38, 40, 25, 55)]);
        var circles = Enumerable.Range(0, 5).SelectMany(k => Enumerable.Range(0, 24).Select(i => new StuckCircle(new(5 + 2 * i, 0, 12 + 9 * k), 1.25f))).ToArray();
        scene.Route(Start, Goal, circles);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var route = scene.Route(Start, Goal, circles);
        output.WriteLine($"{circles.Length} circles: {watch.ElapsedMilliseconds} ms, {route?.Length} points");
        Assert.NotNull(route);
        Assert.True(watch.ElapsedMilliseconds < 1000);
    }

    [Fact]
    public void Never_leaves_the_walkable_area()
    {
        // A bridge of 6 yalms with something across most of it.
        var scene = TestScene.WithFloors(true, [new(2, 62, 2, 25), new(27, 33, 25, 45), new(2, 62, 45, 62)]);
        var walk = new Ground.OutlineWalk(scene.Locator, new(30, 0, 35), new(0, 1), 1);
        var position = new Vector3(30, 0, 35);
        for (var i = 0; i < 2000 && walk.Next(position, 1 / 60f) is { } target; i++)
        {
            var next = position + Vector3.Normalize(target - position) * 0.1f;
            // Nothing may be passed at this height, whatever it tries.
            if (next.Z < 35.2f) position = next;
            Assert.NotEqual(Ground.PolyRef.None, scene.Locator.Locate(position, 1));
        }
        Assert.NotEqual(Ground.OutlineWalk.End.No, walk.Ended);
        Assert.NotEmpty(walk.Outline);
    }
}
