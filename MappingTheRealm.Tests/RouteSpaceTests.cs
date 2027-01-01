using System.Diagnostics;
using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.Transfers;
using Xunit;
using Xunit.Abstractions;

namespace MappingTheRealm.Tests;

/// <summary>How much space the character has along the path it really walks, compared with the original's routes.</summary>
public sealed class RouteSpaceTests(ITestOutputHelper output)
{
    private static Vector3 At(float x, float z, float y = 0) => new(x, y, z);
    private static readonly Block[] Corner = [new(2, 30, 20, 40)];
    private static Block[] Door(float width) => [new(2, 30, 20, 21), new(30 + width, 62, 20, 21)];

    public static readonly TheoryData<string, Block[], float[], float> Places = new()
    {
        { "open corner", Corner, [20, 15, 35, 35], 0.8f },
        { "tight corner", Corner, [28, 18, 32, 38], 0.8f },
        { "around the end of a wall", [new(2, 30, 20, 20.5f)], [20, 17, 20, 24], 0.8f },
        { "pillar", [new(29, 31, 20, 22)], [30, 10, 30, 32], 0.8f },
        { "corner in a hallway of 3 yalms", [new(2, 30, 20, 40), new(33, 62, 14, 40), new(2, 62, 10, 14)], [20, 17, 31.5f, 38], 0.8f },
        { "door of 3 yalms", Door(3), [20, 15, 40, 26], 0.8f },
        { "door of 2 yalms", Door(2), [20, 15, 40, 26], 0.4f },
        { "door of 1.6 yalms", Door(1.6f), [20, 15, 40, 26], 0.2f },
        { "door of 1.4 yalms", Door(1.4f), [20, 15, 40, 26], 0.12f },
        { "door of 1.1 yalms", Door(1.1f), [20, 15, 40, 26], 0.01f },
    };

    [Theory, MemberData(nameof(Places))]
    public void Keeps_as_much_space_as_there_is(string name, Block[] walls, float[] ends, float wanted)
    {
        var (from, to) = (At(ends[0], ends[1]), At(ends[2], ends[3]));
        var before = Follow(new(walls) { MakeRoom = false }, from, to);
        var after = Follow(new(walls), from, to);
        output.WriteLine($"{name}: space {before.Space:F2} -> {after.Space:F2}, length {before.Length:F1} -> {after.Length:F1}");
        Assert.True(after.Space >= wanted, $"{after.Space}");
        Assert.True(after.Space >= before.Space);
        Assert.True(after.Length <= before.Length * 1.1f);
    }

    [Fact]
    public void Leaves_a_route_with_enough_room_alone()
    {
        var walls = new Block[] { new(10, 12, 10, 12) };
        Vector3[] points = [At(5, 30), At(30, 33), At(55, 30)];
        var wide = points;
        var none = (PathTransfer[]?)null;
        RouteRoom.Widen(ref wide, ref none, new TestScene(walls).Locator);
        Assert.Equal(points, wide);
        Assert.Null(none);
    }

    [Fact]
    public void Never_goes_closer_to_a_ledge()
    {
        // A bent walkway of 3 yalms with drops on both sides.
        Block[] walkway = [new(5, 40, 10, 13), new(37, 40, 13, 50)];
        var (from, to) = (At(6, 11.5f), At(38.5f, 48));
        var original = TestScene.WithFloors(true, walkway);
        var before = Walk(TestScene.WithFloors(false, walkway), from, to).Min(p => original.LedgeAt(p));
        var after = Walk(original, from, to).Min(p => original.LedgeAt(p));
        output.WriteLine($"distance to the drop {before:F2} -> {after:F2}");
        Assert.True(after >= before);
        Assert.True(after >= 0.8f);
    }

    [Fact]
    public void Does_not_mistake_the_seam_between_two_tiles_for_a_wall()
    {
        var open = TestScene.AcrossTiles(new Block(20, 21, 20, 21));
        Assert.False(RouteRoom.IsNearWall(open.Locator, At(64, 30)));
        Assert.False(RouteRoom.IsNearWall(open.Locator, At(63.5f, 30)));
        Assert.Equal([At(50, 30), At(80, 31)], open.Route(At(50, 30), At(80, 31))!);

        // A corner right at the seam gets its space like any other.
        var (from, to) = (At(50, 15), At(70, 38));
        var corner = TestScene.AcrossTiles(new Block(30, 64, 20, 40));
        Assert.True(Follow(corner, from, to).Space >= 0.8f);
    }

    [Fact]
    public void Leaves_the_way_to_a_jump_alone()
    {
        var scene = TestScene.WithGap(30, 33);
        Vector3[] points = [At(20, 10), At(30, 28), At(30, 29.8f), At(30, 33.2f), At(30, 34.5f), At(45, 50)];
        var before = (Vector3[])points.Clone();
        PathTransfer[]? transfers = [new(2, TransferKind.Jump, new Vector2(0, 1), 0, 0)];
        RouteRoom.Widen(ref points, ref transfers, scene.Locator);
        var takeoff = transfers![0].Takeoff;
        Assert.Equal(before[2], points[takeoff]);
        Assert.Equal(before[3], points[takeoff + 1]);
        Assert.Equal(before[4], points[takeoff + 2]);
        Assert.Equal(before[1], points[takeoff - 1]);
    }

    [Fact]
    public void Plans_around_something_the_navmesh_does_not_know()
    {
        // A lamp post in the middle of the way.
        var post = new Block(29.9f, 30.1f, 29.9f, 30.1f);
        var scene = new TestScene([], post);
        var (from, to) = (At(30, 10), At(30, 50));
        var plain = scene.Route(from, to)!;
        Assert.NotNull(Check(scene, from, plain));
        var route = RouteCheck.Plan([], circles => scene.Route(from, to, circles), r => Check(scene, from, r))!;
        Assert.Null(Check(scene, from, route));
        Assert.True(Follow(scene, from, to, route).Space > 0.3f);
        var walk = Walker.Walk(scene, from, to, new(), check: true);
        Assert.True(walk is { Arrived: true, TimesStuck: 0 }, walk.ToString());
    }

    [Fact]
    public void Still_goes_around_something_when_the_goal_is_inside_a_wall()
    {
        // The last steps to such a goal are off the mesh, which is no reason to give up the detour.
        var post = new Block(29.9f, 30.1f, 17.9f, 18.1f);
        var scene = new TestScene([new(28.5f, 31.5f, 28.5f, 31.5f)], post);
        var (from, beside, goal) = (At(30, 10), At(30, 27.9f), At(30, 30));
        var plans = 0;
        var route = RouteCheck.Plan([], circles => { plans++; return (Vector3[])[.. scene.Route(from, beside, circles)!, goal]; },
            r => Check(scene, from, r))!;
        Assert.Null(Check(scene, from, route));
        Assert.Equal(2, plans);
        Assert.True(Follow(scene, from, beside, route[..^1]).Space >= 0);
    }

    [Fact]
    public void Keeps_the_best_detour_when_the_goal_cannot_be_reached_freely()
    {
        // A post on the way, and later a door that is really shut.
        var scene = new TestScene(Door(1.6f), new Block(24.9f, 25.1f, 16.6f, 17.4f), new Block(30.4f, 31.2f, 20, 21));
        var (from, to) = (At(20, 15), At(40, 26));
        var first = Check(scene, from, scene.Route(from, to)!)!.Value;
        var best = Check(scene, from, RouteCheck.Plan([], circles => scene.Route(from, to, circles), r => Check(scene, from, r))!)!.Value;
        output.WriteLine($"first hit at {first.Position}, then at {best.Position}");
        Assert.True(best.Left < first.Left - 3);
    }

    [Fact]
    public void Leaves_the_end_alone_when_a_jump_follows()
    {
        var scene = new TestScene([new(31.2f, 40, 20, 40)]);
        Vector3[] points = [At(20, 10), At(30.6f, 30)];
        var (free, kept) = (points, points);
        PathTransfer[]? none = null;
        Assert.True(RouteRoom.Widen(ref free, ref none, scene.Locator));
        RouteRoom.Widen(ref kept, ref none, scene.Locator, RouteRoom.Ends.Takeoff);
        // The last 3 yalms still lead straight to the takeoff.
        var (a, b) = (kept[^2], kept[^1]);
        Assert.Equal(points[1], b);
        Assert.True(Vector3.Distance(a, b) >= 2.9f);
        var straight = Vector3.Normalize(points[1] - points[0]);
        Assert.True(Vector3.Dot(Vector3.Normalize(b - a), straight) > 0.999f);
    }

    [Fact]
    public void Keeps_the_route_when_there_is_no_way_around()
    {
        var scene = new TestScene(Door(1.6f), new Block(30.4f, 31.2f, 20, 21));
        var (from, to) = (At(20, 15), At(40, 26));
        var plans = 0;
        var route = RouteCheck.Plan([], circles => { plans++; return scene.Route(from, to, circles); }, r => Check(scene, from, r));
        Assert.Equal(scene.Route(from, to), route);
        Assert.InRange(plans, 2, 4);
    }

    [Fact]
    public void The_best_route_so_far_is_known_when_time_runs_out()
    {
        var scene = new TestScene(Door(1.6f), new Block(24.9f, 25.1f, 16.6f, 17.4f), new Block(30.4f, 31.2f, 20, 21));
        var (from, to) = (At(20, 15), At(40, 26));
        List<Vector3[]> kept = [];
        var route = RouteCheck.Plan([], circles => scene.Route(from, to, circles), r => Check(scene, from, r), kept.Add);
        Assert.Equal(scene.Route(from, to), kept[0]);
        Assert.Same(route, kept[^1]);
        Assert.True(kept.Count >= 2);
    }

    [Theory, MemberData(nameof(Places))]
    public void Does_not_report_walls_the_route_already_avoids(string name, Block[] walls, float[] ends, float wanted)
    {
        var scene = new TestScene(walls);
        var from = At(ends[0], ends[1]);
        Assert.True(Check(scene, from, scene.Route(from, At(ends[2], ends[3]))!) == null, $"{name} {wanted}");
    }

    [Theory]
    [InlineData(12, 12)]
    [InlineData(5, 20)]
    [InlineData(42, 42)]
    [InlineData(36, 50)]
    public void Goes_up_and_down_stairs_and_ramps_without_a_false_alarm(float bottom, float top)
    {
        var scene = TestScene.WithStairs();
        var (low, high) = (At(bottom, 22), At(top, 45, 3));
        foreach (var (from, to) in ((Vector3, Vector3)[])[(low, high), (high, low)])
        {
            var route = scene.Route(from, to)!;
            output.WriteLine($"line {string.Join(" ", route.Select(p => $"({p.X:F1},{p.Y:F1},{p.Z:F1})"))} old {string.Join(" ", TestScene.WithStairs(false).Route(from, to)!.Select(p => $"({p.X:F1},{p.Y:F1},{p.Z:F1})"))}");
            Assert.Equal(to, route[^1]);
            Assert.True(Check(scene, from, route) is not { } hit, $"{Check(scene, from, route)}");
            // Every point stands on the floor.
            Assert.All(route, p => Assert.True(scene.Locator.Locate(p, 0.3f) != PolyRef.None, $"{p}"));
        }
    }

    [Fact]
    public void Loads_the_same_area_only_once_until_the_scene_changes()
    {
        var scene = new TestScene(Corner);
        var (loads, version) = (0, 1);
        var cache = new CollisionCache(_ => { loads++; return scene.Collision; }, () => version);
        var from = At(20, 15);
        var route = scene.Route(from, At(35, 35))!;
        void Check() => Assert.Null(RouteCheck.FirstHit(from, route, _ => true, scene.Locator, cache.Get, TimeSpan.MaxValue));
        Check();
        var first = loads;
        Check();
        Assert.Equal(first, loads);
        version++;
        Check();
        Assert.Equal(2 * first, loads);
    }

    [Fact]
    public void Is_fast_enough_among_many_obstacles()
    {
        var random = new Random(4);
        Block[] walls = [.. Enumerable.Range(0, 60).Select(_ =>
        {
            var (x, z) = (random.NextSingle() * 50 + 5, random.NextSingle() * 50 + 5);
            return new Block(x, x + 1 + 2 * random.NextSingle(), z, z + 1 + 2 * random.NextSingle());
        })];
        var scene = new TestScene(walls);
        var (from, to) = (At(3, 3), At(61, 61));
        var (before, after) = (Follow(new(walls) { MakeRoom = false }, from, to), Follow(scene, from, to));
        for (var i = 0; i < 20; i++) scene.Route(from, to);
        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < 20; i++) scene.Route(from, to);
        var each = Stopwatch.GetElapsedTime(started).TotalMilliseconds / 20;
        output.WriteLine($"{each:F1} ms, space {before.Space:F2} -> {after.Space:F2}, length {before.Length:F1} -> {after.Length:F1}");
        Assert.True(after.Space >= before.Space);
        var route = scene.Route(from, to)!;
        Assert.DoesNotContain(route.Zip(route.Skip(1)), pair => pair.First == pair.Second);
        // Far above what it takes, so a busy computer does not fail the test.
        Assert.InRange(each, 0, 60);
    }

    private static RouteCheck.Hit? Check(TestScene scene, Vector3 from, Vector3[] route) =>
        RouteCheck.FirstHit(from, route, _ => true, scene.Locator, _ => scene.Collision, TimeSpan.MaxValue);

    private static (float Space, float Length) Follow(TestScene scene, Vector3 from, Vector3 to, Vector3[]? route = null)
    {
        var path = Walk(scene, from, to, route);
        return (path.Min(scene.SpaceAt), path.Zip(path.Skip(1), Vector3.Distance).Sum());
    }

    /// <summary>Walks like the plugin: a point counts as reached within 0.25 yalms, or 0.1 next to a wall.</summary>
    private static List<Vector3> Walk(TestScene scene, Vector3 from, Vector3 to, Vector3[]? route = null)
    {
        var points = route ?? scene.Route(from, to)!;
        var path = new List<Vector3> { from };
        var next = 0;
        while (path.Count < 5000)
        {
            var p = path[^1];
            while (next < points.Length && Vector3.Distance(p, points[next]) <= Reach(next)) next++;
            if (next == points.Length) return path;
            var way = points[next] - p;
            path.Add(p + Vector3.Normalize(way) * MathF.Min(0.1f, way.Length()));
        }
        throw new InvalidOperationException("Never arrives");

        float Reach(int i) => scene.MakeRoom && i < points.Length - 1 && RouteRoom.IsNearWall(scene.Locator, points[i]) ? 0.1f : 0.25f;
    }
}

public class LastStretchTests
{
    private static bool Walkable(TestScene scene, Vector3 from, Vector3 goal) => LastStretch.Walkable(scene.Collision, from, goal);

    [Fact]
    public void GoesOnToAGoalWithFloorAllTheWay()
    {
        var scene = new TestScene([new(30, 34, 2, 30)]);
        Assert.True(Walkable(scene, new(20, 0, 20), new(23, 0, 20)));
        // The height of a goal is often rough.
        Assert.True(Walkable(scene, new(20, 0, 20), new(20, 1.2f, 24)));
    }

    [Fact]
    public void ClimbsAStep() => Assert.True(Walkable(TestScene.WithStairs(), new(12, 0, 29), new(12, 0.9f, 31.2f)));

    [Theory]
    [InlineData(31, 0)]
    [InlineData(34.5f, 0)]
    [InlineData(32, -1.5f)]
    public void StopsAtALedge(float z, float y)
    {
        var scene = TestScene.WithFloors(true, new Block(2, 62, 2, 30));
        Assert.False(Walkable(scene, new(20, 0, 29.9f), new(20, y, z)));
        Assert.False(Walkable(scene, new(20, 0, 30.3f), new(20, y, z)));
    }

    [Fact]
    public void StopsAtAGapWithFloorBehindIt()
    {
        var scene = TestScene.WithFloors(true, new Block(2, 62, 2, 30), new Block(2, 62, 31, 62));
        Assert.False(Walkable(scene, new(20, 0, 29.9f), new(20, 0, 32)));
    }

    [Fact]
    public void StopsAtSomethingInTheWay()
    {
        var scene = new TestScene([new(30, 31, 2, 62)]);
        Assert.False(Walkable(scene, new(29.4f, 0, 20), new(32, 0, 20)));
        Assert.False(Walkable(scene, new(29.4f, 0, 20), new(30.5f, 0, 20)));
    }

    [Fact]
    public void KnowsAGoalBesideTheFloorAfterARescueJump()
    {
        var scene = TestScene.WithCliff(6, false);
        var goal = new Vector3(63.5f, 0, 45);
        var route = GroundRoutes.FindRescue(scene.World, scene.Locator, GroundRoutes.NewSearch(), new(40, 6, 29.5f), goal, [],
            _ => scene.Collision, TestScene.Body, new JumpPhysics(), [60], default, 9);
        Assert.True(route.Found, route.Reason);
        Assert.True(route.Beside);
        Assert.False(Walkable(scene, route.Points[^2], goal));
    }

    [Fact]
    public void SaysWhenItEndsTooFarAway()
    {
        Assert.False(LastStretch.FallsShort(new(20, 0, 20), new(20.4f, 1, 20), 0));
        Assert.True(LastStretch.FallsShort(new(20, 0, 20), new(22, 0, 20), 0));
        Assert.False(LastStretch.FallsShort(new(20, 0, 20), new(22, 0, 20), 3));
        Assert.True(LastStretch.FallsShort(new(20, 0, 20), new(20, 4, 20), 3));
        // A route to within 3 yalms may stop a little before its last point.
        Assert.False(LastStretch.FallsShort(new(20, 0, 20), new(23.24f, 0, 20), 3));
        Assert.True(LastStretch.FallsShort(new(20, 0, 20), new(23.4f, 0, 20), 3));
    }
}
