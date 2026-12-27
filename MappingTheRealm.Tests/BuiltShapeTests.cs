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
    private static PointLocator House(bool door)
    {
        var soup = new CollisionSoup.Builder();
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
