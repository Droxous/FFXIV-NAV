using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.Transfers;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>Routes near places where something moved and the navmesh is not up to date yet.</summary>
public class ChangedAreaTests
{
    private static readonly Vector3 From = new(24, 0, 20), To = new(24, 0, 45);
    private static readonly (Vector2 Min, Vector2 Max) NearDoor = (new(19, 30.5f), new(25, 33.5f)), FarDoor = (new(39, 30.5f), new(45, 33.5f));

    // Doors at x 20 to 24 and at x 40 to 44.
    private static readonly TestScene Doors = new([new(2, 20, 31.5f, 32.5f), new(24, 40, 31.5f, 32.5f), new(44, 62, 31.5f, 32.5f)]);

    private static WalkRoute Walk(TestScene scene, Vector3 from, Vector3 to, params (Vector2 Min, Vector2 Max)[] changed) =>
        GroundRoutes.FindWalk(scene.World, scene.Locator, GroundRoutes.NewSearch(), from, to, changed, default);

    [Fact]
    public void Takes_the_other_door_when_something_moved_at_the_nearest_one()
    {
        var direct = Walk(Doors, From, To);
        Assert.False(direct.AroundChanges);
        var route = Walk(Doors, From, To, NearDoor);
        Assert.True(route.Found, route.Reason);
        Assert.True(route.AroundChanges);
        Assert.InRange(route.Length, direct.Length + 5, 50);
        AssertClear(route.Points, NearDoor);
        Assert.Contains(route.Points, p => p.X is > 40 and < 44);
    }

    [Fact]
    public void Every_kind_of_walk_goes_around()
    {
        (Vector2, Vector2)[] changed = [NearDoor];
        var search = GroundRoutes.NewSearch();
        foreach (var route in (WalkRoute[])
        [
            GroundRoutes.FindWalkNear(Doors.World, Doors.Locator, search, From, To, 3, changed, default),
            GroundRoutes.FindWalkToInteraction(Doors.World, Doors.Locator, search, From, To, changed, default),
            GroundRoutes.FindWalkAvoiding(Doors.World, Doors.Locator, search, From, To, new(5, 0, 25), 3, changed, default),
            GroundRoutes.FindWalkOutside(Doors.World, Doors.Locator, search, From, To, _ => null, changed, default)
        ])
        {
            Assert.True(route.Found, route.Reason);
            AssertClear(route.Points, NearDoor);
        }
        var destination = Destination(Doors, From, To, changed);
        Assert.True(destination.Found, destination.Reason);
        Assert.True(destination.AroundChanges);
        AssertClear(destination.Points, NearDoor);
    }

    [Fact]
    public void Goes_around_an_avoided_place_on_the_side_where_nothing_moved()
    {
        var scene = new TestScene([new(0, 1, 0, 1)]);
        foreach (var changed in ((Vector2 Min, Vector2 Max)[])[(new(34, 28), new(37, 36)), (new(27, 28), new(30, 36))])
        {
            var route = GroundRoutes.FindWalkAvoiding(scene.World, scene.Locator, GroundRoutes.NewSearch(), new(32.5f, 0, 20),
                new(32.5f, 0, 45), new(32, 0, 32), 4, [changed], default);
            Assert.True(route.Found, route.Reason);
            AssertClear(route.Points, changed);
        }
    }

    [Fact]
    public void Fails_when_there_is_no_other_way()
    {
        foreach (var route in (WalkRoute[])[Walk(Doors, From, To, NearDoor, FarDoor), Walk(Doors, new(22, 0, 32), To, NearDoor),
            Walk(Doors, From, new(22, 0, 32), NearDoor)])
        {
            Assert.False(route.Found);
            Assert.Equal("crosses collider change", route.Reason);
        }
    }

    [Fact]
    public void Jumps_on_the_way_around_keep_the_ids_of_the_navmesh()
    {
        var scene = TestScene.WithGap(30, 32);
        var (from, to) = (new Vector3(20, 0, 20), new Vector3(20, 0, 45));
        var direct = Destination(scene, from, to, []);
        var jump = Assert.Single(direct.Transfers);
        var takeoff = direct.Points[jump.Takeoff];
        var changed = (Min: new Vector2(takeoff.X - 4, 24), Max: new Vector2(takeoff.X + 4, 38));
        var route = Destination(scene, from, to, [changed]);
        Assert.True(route.Found, route.Reason);
        AssertClear(route.Points, changed);
        var around = Assert.Single(route.Transfers);
        Assert.Equal(route.Points[around.Takeoff], scene.World.Tiles[around.Tile].Transfers.Takeoff[around.Index]);
    }

    private static RouteResult Destination(TestScene scene, Vector3 from, Vector3 to, (Vector2, Vector2)[] changed) =>
        GroundRoutes.FindDestination(scene.World, scene.Locator, from, to, changed, true, _ => scene.Collision, TestScene.Body,
            new JumpPhysics(), [60], null, 9, null, false, default);

    private static void AssertClear(Vector3[] points, (Vector2 Min, Vector2 Max) area) => Assert.All(points.Zip(points.Skip(1)), leg =>
        Assert.False(GroundRoutes.SegmentCrossesRect(new(leg.First.X, leg.First.Z), new(leg.Second.X, leg.Second.Z), area.Min, area.Max)));
}
