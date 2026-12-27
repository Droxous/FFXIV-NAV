using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Transfers;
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

    /// <summary>A slanted wall across the border at x 64, with a door in it. Counts the borders that a walk can cross.</summary>
    private static (int Open, int Tries, double Milliseconds) SlantedDoors(float width)
    {
        var (open, tries, time) = (0, 0, 0d);
        for (var turn = 1; turn <= 3; turn++)
            for (var shift = 0; shift < 4; shift++, tries++)
            {
                var soup = new CollisionSoup.Builder();
                Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(62, 0.5f, 30) * Matrix4x4.CreateTranslation(64, -0.5f, 32));
                var middle = new Vector3(63.8f + shift * 0.13f, 1.5f, 32 + shift * 0.07f);
                var turned = Matrix4x4.CreateRotationY(turn * MathF.PI / 8) * Matrix4x4.CreateTranslation(middle);
                foreach (var side in (float[])[-1, 1])
                    Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(0.2f, 2, 40) * Matrix4x4.CreateTranslation(0, 0, side * (40 + width / 2)) * turned);
                var built = soup.Build(TestScene.Body);
                var queries = new BodyQueries(built, new CollisionBvh(built), TestScene.Body);
                var tiles = new[] { 0, 1 }.Select(x => new TileBuilder(queries, TestScene.Body, TestScene.Settings).Build(x, 0, -2, 8).Tile!).ToArray();
                NavTile Link(int own)
                {
                    var world = NavWorld.WithSeams([tiles[own], tiles[1 - own]], TileLinker.Link([tiles[own], tiles[1 - own]], TestScene.Settings.SeamHeightTolerance));
                    var start = System.Diagnostics.Stopwatch.GetTimestamp();
                    var walks = BorderWalks.Find(tiles[own], world, new PointLocator(world), queries, TestScene.Body, TestScene.Settings, null, default);
                    time += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    return tiles[own].WithTransfers(TileTransfers.Group(tiles[own].PolyCount, walks));
                }
                var world = new WorldBuilder(TestScene.Settings.SeamHeightTolerance);
                world.Add([((0, 0), Link(0)), ((1, 0), Link(1))]);
                var locator = world.Locator!;
                var ahead = Vector3.TransformNormal(Vector3.UnitX, turned) * 5;
                Vector3 a = (middle - ahead) with { Y = 0 }, b = (middle + ahead) with { Y = 0 };
                var ways = new[] { (a, b), (b, a) }.Count(w => new PolyanyaSearch().Find(world.World!, w.Item1, locator.Locate(w.Item1, 0.5f), w.Item2,
                    locator.Locate(w.Item2, 0.5f), static (_, _) => true) is { Found: true, Length: < 14 });
                Assert.NotEqual(1, ways);
                open += ways / 2;
            }
        return (open, tries, time / tries / 2);
    }

    [Fact]
    public void Slanted_doors_stay_when_only_one_tile_is_built_again()
    {
        var soup = new CollisionSoup.Builder();
        Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(62, 0.5f, 30) * Matrix4x4.CreateTranslation(64, -0.5f, 32));
        var turned = Matrix4x4.CreateRotationY(MathF.PI / 4) * Matrix4x4.CreateTranslation(63.93f, 1.5f, 32.07f);
        foreach (var side in (float[])[-1, 1])
            Add(soup, InstanceKind.Box, Matrix4x4.CreateScale(0.2f, 2, 40) * Matrix4x4.CreateTranslation(0, 0, side * 40.625f) * turned);
        var built = soup.Build(TestScene.Body);
        var queries = new BodyQueries(built, new CollisionBvh(built), TestScene.Body);
        var tiles = new[] { 0, 1 }.Select(x => new TileBuilder(queries, TestScene.Body, TestScene.Settings).Build(x, 0, -2, 8).Tile!).ToArray();
        var (normal, state) = GroundTiles.GenerateTransfers(built, tiles[0], [tiles[1]], default);
        Assert.Equal(1, Links(GroundTiles.GenerateWaveTransfers(queries, tiles[0], [tiles[1]], [.. Enumerable.Repeat(true, tiles[0].PolyCount)], default)));
        Assert.Equal(1, Links(normal));
        Assert.Equal(1, Links(GroundTiles.GenerateExtendedTransfers(built, tiles[0], [tiles[1]], state, default)));
        Assert.Equal(0, Links(GroundTiles.GenerateWaveTransfers(queries, tiles[0], [tiles[1]], new bool[tiles[0].PolyCount], default)));

        static int Links(TileTransfers transfers) => transfers.Kind.Count(k => k == TransferKind.Link);
    }

    [Fact]
    public void Slanted_doors_on_a_tile_border_are_found()
    {
        var (open, tries, _) = SlantedDoors(1.25f);
        Assert.Equal(tries, open);
        // The character is 1 wide.
        Assert.Equal(0, SlantedDoors(0.95f).Open);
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
