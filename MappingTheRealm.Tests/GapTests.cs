using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>Places where the map breaks off, but not the ground. In all of them the break is at Z 30.</summary>
public class GapTests
{
    private static readonly Vector3 South = new(32, 0, 10), North = new(32, 0, 50);
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static (Vector3 From, Vector3 To)? Find(TestScene scene, Vector3 from, Vector3 to, float maxDrop = float.PositiveInfinity,
        Func<Vector3, Vector3, bool>? allows = null) =>
        GroundRoutes.FindGap(scene.World, scene.Locator, from, to, _ => scene.Collision, maxDrop, allows ?? ((_, _) => true));

    [Theory]
    [InlineData(0.8f, true)]
    [InlineData(1.5f, false)]
    public void A_small_ledge_is_climbed(float height, bool crosses)
    {
        var gap = Find(TestScene.WithCliff(height, false), North, South with { Y = height });
        Assert.Equal(crosses, gap.HasValue);
        if (gap is not var (from, to)) return;
        Assert.InRange(from.Z, 29.9f, 31.5f);
        Assert.InRange(from.Y, -0.1f, 0.1f);
        Assert.InRange(to.Z, 28, 30);
        Assert.InRange(to.Y, height - 0.1f, height + 0.1f);
    }

    [Fact]
    public void Only_a_drop_that_does_not_hurt_is_taken()
    {
        Assert.NotNull(Find(TestScene.WithCliff(5, false), South with { Y = 5 }, North));
        Assert.Null(Find(TestScene.WithCliff(5, false), South with { Y = 5 }, North, maxDrop: 3));
        Assert.Null(Find(TestScene.WithCliff(12, false), South with { Y = 12 }, North));
    }

    [Fact]
    public void Nothing_to_cross_where_it_can_be_walked() =>
        Assert.Null(Find(TestScene.WithCliff(0.8f, true), North, South with { Y = 0.8f }));

    [Fact]
    public void A_hole_without_ground_is_not_crossed()
    {
        Assert.Null(Find(TestScene.WithGap(29, 31), South, North));
        // Only a crack that the body can't fall into.
        Vector3 near = new(32, 0, 29.8f), far = new(32, 0, 31.1f);
        Assert.True(GroundRoutes.IsSafeGap(TestScene.WithGap(30, 30.2f).Collision, near, far));
        Assert.False(GroundRoutes.IsSafeGap(TestScene.WithGap(30, 31).Collision, near, far));
    }

    [Theory]
    [InlineData(TriangleFlags.None, true)]
    [InlineData(TriangleFlags.ForceUnwalkable, false)]
    [InlineData(TriangleFlags.Water, false)]
    public void Ground_that_is_left_out_on_purpose_is_not_crossed(TriangleFlags flags, bool crosses)
    {
        var soup = new CollisionSoup.Builder();
        Add(0, 64, -0.5f, TriangleFlags.None);
        Add(29, 31, 0, flags);
        Add(0, 29, 0, TriangleFlags.None);
        Add(31, 64, 0, TriangleFlags.None);
        var built = soup.Build(TestScene.Body);
        Assert.Equal(crosses, GroundRoutes.IsSafeGap(new BodyQueries(built, new CollisionBvh(built), TestScene.Body), new(32, 0, 28.9f), new(32, 0, 31.1f)));

        void Add(float z0, float z1, float y, TriangleFlags flags)
        {
            soup.Add(new(0, y, z0), new(0, y, z1), new(64, y, z0), 0x2000, 0, flags);
            soup.Add(new(64, y, z0), new(0, y, z1), new(64, y, z1), 0x2000, 0, flags);
        }
    }

    [Fact]
    public void A_wall_is_not_crossed()
    {
        var scene = new TestScene([new(1, 63, 29.9f, 30.1f)]);
        Assert.Null(Find(scene, South, North));
        Assert.False(GroundRoutes.IsSafeGap(scene.Collision, new(32, 0, 29.4f), new(32, 0, 30.6f)));
        Assert.True(GroundRoutes.IsSafeGap(new TestScene([]).Collision, new(32, 0, 29.4f), new(32, 0, 30.6f)));
    }

    [Fact]
    public void Another_place_is_taken_when_the_first_was_tried()
    {
        var scene = TestScene.WithCliff(0.8f, false);
        var tries = new GapCrossing.Tries();
        var places = new List<Vector3>();
        while (Find(scene, North, South with { Y = 0.8f }, allows: tries.May) is var (from, to))
        {
            places.Add(from);
            tries.Add(from, to);
        }
        Assert.Equal(GapCrossing.Tries.MostInAll, places.Count);
        Assert.Equal(places[0], places[1]);
        Assert.True(Vector3.Distance(places[0], places[2]) >= 2);
    }

    [Fact]
    public void It_walks_over_a_step_and_arrives()
    {
        var crossing = new GapCrossing(new(0, 0.3f, 3));
        for (var i = 0; i < 24; i++) Assert.Equal(GapCrossing.Step.Walk, crossing.Observe(new(0, 0, i * 0.1f), false, Start.AddSeconds(i * 0.02)));
        Assert.Equal(GapCrossing.Step.Arrived, crossing.Observe(new(0, 0.3f, 2.6f), false, Start.AddSeconds(0.5)));
    }

    [Fact]
    public void It_jumps_at_the_edge()
    {
        var crossing = new GapCrossing(new(0, 0.9f, 3));
        Assert.Equal(GapCrossing.Step.Walk, crossing.Observe(Vector3.Zero, false, Start));
        Assert.Equal(GapCrossing.Step.Walk, crossing.Observe(new(0, 0, 1), false, Start.AddSeconds(0.2)));
        Assert.Equal(GapCrossing.Step.Jump, crossing.Observe(new(0, 0, 1.6f), false, Start.AddSeconds(0.3)));
        Assert.Equal(GapCrossing.Step.Walk, crossing.Observe(new(0, 0.5f, 1.8f), true, Start.AddSeconds(0.5)));
        // Right above the other side it isn't there yet.
        Assert.Equal(GapCrossing.Step.Walk, crossing.Observe(new(0, 1, 2.8f), true, Start.AddSeconds(0.7)));
        Assert.Equal(GapCrossing.Step.Arrived, crossing.Observe(new(0, 0.9f, 2.9f), false, Start.AddSeconds(0.8)));
    }

    [Fact]
    public void It_ends_soon_when_it_gets_nowhere()
    {
        var crossing = new GapCrossing(new(0, 0, 3));
        var at = 0f;
        while (crossing.Observe(Vector3.Zero, false, Start.AddSeconds(at)) == GapCrossing.Step.Walk) at += 0.05f;
        Assert.InRange(at, 1.4f, 1.6f);

        // Also when it gets closer, but only slowly.
        (crossing, at) = (new(new(0, 0, 9)), 0);
        while (crossing.Observe(new(0, 0, at), false, Start.AddSeconds(at)) == GapCrossing.Step.Walk) at += 0.05f;
        Assert.InRange(at, 3.9f, 4.1f);
    }

    [Fact]
    public void Waiting_for_the_jumps_of_a_map_ends()
    {
        foreach (var (jumps, limit) in new[] { (true, JumpWait.Limit), (false, JumpWait.LimitWalking) })
        {
            var wait = new JumpWait();
            Assert.False(wait.Waits(false, jumps, Start));
            Assert.True(wait.Waits(true, jumps, Start.AddHours(1)));
            Assert.True(wait.Waits(true, jumps, Start.AddHours(1) + limit - TimeSpan.FromSeconds(1)));
            Assert.False(wait.Waits(true, jumps, Start.AddHours(1) + limit));
            Assert.False(wait.IsFirst(Start.AddHours(1) + JumpWait.LimitWalking));
            wait.Reset();
            Assert.True(wait.Waits(true, jumps, Start.AddHours(2)));
            Assert.True(wait.IsFirst(Start.AddHours(2).AddSeconds(20)));
        }
    }

    [Fact]
    public void It_searches_again_when_the_map_changes_but_not_all_the_time()
    {
        var wait = new JumpWait();
        Assert.False(wait.SearchesAgain(true, Start));
        Assert.False(wait.SearchesAgain(true, Start.AddSeconds(1)));
        Assert.False(wait.SearchesAgain(false, Start.AddSeconds(5)));
        Assert.True(wait.SearchesAgain(true, Start.AddSeconds(6)));
        Assert.False(wait.SearchesAgain(true, Start.AddSeconds(7)));
        Assert.True(wait.SearchesAgain(true, Start.AddSeconds(9)));
    }
}
