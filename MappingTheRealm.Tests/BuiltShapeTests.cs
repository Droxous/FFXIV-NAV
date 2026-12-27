using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.Scene;
using Xunit;

namespace MappingTheRealm.Tests;

public class BuiltShapeTests
{
    /// <summary>Two tiles meet at x 64. The walls of the house can only be seen from outside.</summary>
    private static PointLocator House(bool door, CollisionSoup.Builder? soup = null)
    {
        soup ??= new CollisionSoup.Builder();
        Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(62, 0.5f, 30) * Matrix4x4.CreateTranslation(64, -0.5f, 32));
        Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(9, 3, 6) * Matrix4x4.CreateTranslation(64, 2.9f, 32), t => !door || !t.All(p => p.X < 55.1f));
        return Build(soup, 0, 1);
    }

    [Fact]
    public void Room_across_a_tile_border_is_complete_when_its_door_is_in_one_of_the_tiles()
    {
        var house = House(door: true);
        foreach (var x in (float[])[57, 60, 63, 65, 68, 71])
            Assert.NotEqual(PolyRef.None, house.Locate(new(x, 0, 32), 0.5f));
    }

    [Fact]
    public void Floor_inside_a_solid_across_a_tile_border_is_left_out()
    {
        var rock = House(door: false);
        foreach (var x in (float[])[57, 60, 63, 65, 68, 71])
            Assert.Equal(PolyRef.None, rock.Locate(new(x, 0, 32), 0.5f));
        Assert.NotEqual(PolyRef.None, rock.Locate(new(50, 0, 32), 0.5f));
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(20)]
    public void Pillar_is_as_round_as_in_the_game(float radius)
    {
        var mesh = AnalyticMeshes.Create(InstanceKind.Cylinder, Matrix4x4.CreateScale(radius, 2, radius));
        foreach (var t in mesh.Triangles)
        {
            var (a, b, c) = (mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C]);
            if (a.Y == b.Y && b.Y == c.Y) continue;
            foreach (var side in (Vector3[])[(a + b) / 2, (b + c) / 2, (c + a) / 2])
                Assert.InRange(new Vector2(side.X, side.Z).Length(), radius - 0.011f, radius + 0.001f);
        }
    }

    [Fact]
    public void Floor_inside_a_long_solid_is_left_out_when_its_top_is_out_of_sight_in_the_next_tile()
    {
        // The top falls from 21 at x 50 to 8 at x 73, where the solid ends.
        var soup = new CollisionSoup.Builder();
        Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(62, 0.5f, 30) * Matrix4x4.CreateTranslation(64, -0.5f, 32));
        Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(20.5f, 18, 6) * Matrix4x4.CreateRotationZ(-0.5f) * Matrix4x4.CreateTranslation(49.4f, 0.5f, 32));
        var solid = Build(soup, 0, 1);
        foreach (var x in (float[])[65, 67, 69, 71])
            Assert.Equal(PolyRef.None, solid.Locate(new(x, 0, 32), 0.5f));
        Assert.NotEqual(PolyRef.None, solid.Locate(new(78, 0, 32), 0.5f));
    }

    [Fact]
    public void Room_across_a_tile_border_is_complete_inside_a_hall()
    {
        // The roof of the hall is closed above as well, so that the floor in front of the door is not in the open.
        var soup = new CollisionSoup.Builder();
        Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(64, 18, 32) * Matrix4x4.CreateTranslation(64, 17, 32), t => !t.All(p => p.Y < 0));
        var hall = House(door: true, soup);
        foreach (var x in (float[])[50, 57, 60, 63, 65, 68, 71])
            Assert.NotEqual(PolyRef.None, hall.Locate(new(x, 0, 32), 0.5f));
    }

    private static void Add(CollisionSoup.Builder soup, InstanceKind kind, Matrix4x4 transform, Func<Vector3[], bool>? keep = null)
    {
        var mesh = AnalyticMeshes.Create(kind, transform);
        foreach (var t in mesh.Triangles)
            if (keep == null || keep([mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C]]))
                soup.Add(mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C], 0x2000, 0, TriangleFlags.OneSided);
    }

    private static PointLocator Build(CollisionSoup.Builder soup, params int[] tiles)
    {
        var built = soup.Build(TestScene.Body);
        var queries = new BodyQueries(built, new CollisionBvh(built), TestScene.Body);
        var world = new WorldBuilder(TestScene.Settings.SeamHeightTolerance);
        world.Add([.. tiles.Select(x => ((x, 0), new TileBuilder(queries, TestScene.Body, TestScene.Settings).Build(x, 0, -2, 8).Tile!))]);
        return world.Locator!;
    }
}
