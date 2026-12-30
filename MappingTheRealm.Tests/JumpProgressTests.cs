using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.IO;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.Scene;
using MappingTheRealm.Transfers;
using Xunit;

namespace MappingTheRealm.Tests;

public class JumpProgressTests
{
    private static ZoneFileHeader Zone(uint territory) => GroundTiles.TransferHeader(territory, 1);

    [Fact]
    public void Build_that_ended_early_goes_on_and_finds_the_same_jumps()
    {
        var island = new Islands();
        var whole = new JumpProgress(1).Get(Zone(1));
        var (calculated, all) = island.Build(whole, int.MaxValue);
        Assert.True(calculated >= 4, $"{calculated} parts");
        Assert.True(all > 0);

        var kept = new JumpProgress(1);
        Assert.Equal(calculated - 1, island.Build(kept.Get(Zone(1)), calculated - 1).Calculated);
        Assert.Equal((1, all), island.Build(kept.Get(Zone(1)), int.MaxValue));
        Assert.Equal((0, all), island.Build(kept.Get(Zone(1)), int.MaxValue));
    }

    [Fact]
    public void Part_that_changed_is_calculated_again()
    {
        var zone = new JumpProgress(1).Get(Zone(1));
        bool[] mask = [true, false];
        var jumps = TileTransfers.Empty(2);
        zone.Add((0, 0), [1], mask, jumps);
        mask[1] = true;
        Assert.Same(jumps, zone.Find((0, 0), [1], [true, false]));
        Assert.Null(zone.Find((0, 0), [1], mask));
        Assert.Null(zone.Find((0, 0), [2], [true, false]));
        Assert.Null(zone.Find((1, 0), [1], [true, false]));
    }

    [Fact]
    public void Only_the_last_zones_are_kept()
    {
        var progress = new JumpProgress(2);
        foreach (var territory in (uint[])[1, 2, 1, 3]) progress.Get(Zone(territory)).Add((0, 0), [1], [true], TileTransfers.Empty(1));
        Assert.Equal((0, 1), (progress.Get(Zone(2)).Count, progress.Get(Zone(3)).Count));
        progress.Forget(Zone(3));
        Assert.Equal(0, progress.Get(Zone(3)).Count);
    }

    // Platforms in a row over three tiles, with gaps that only a jump crosses.
    private sealed class Islands
    {
        private readonly BodyQueries queries;
        private readonly NavTile[] tiles;

        internal Islands()
        {
            var soup = new CollisionSoup.Builder();
            for (var x = 4f; x < 188; x += 23)
            {
                var mesh = AnalyticMeshes.Create(InstanceKind.Box, Matrix4x4.CreateScale(10, 0.5f, 6) * Matrix4x4.CreateTranslation(x + 10, -0.5f, 32));
                foreach (var t in mesh.Triangles)
                    soup.Add(mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C], 0x2000, 0, TriangleFlags.OneSided);
            }
            var built = soup.Build(TestScene.Body);
            queries = new(built, new CollisionBvh(built), TestScene.Body);
            tiles = [.. Enumerable.Range(0, 3).Select(x => new TileBuilder(queries, TestScene.Body, TestScene.Settings).Build(x, 0, -2, 8).Tile!)];
        }

        internal (int Calculated, int Jumps) Build(JumpProgress.Zone kept, int most)
        {
            var waves = new ReachableWaves([(0, 0), (1, 0), (2, 0)], [new(10, 0, 32)], GroundTiles.TileSize, TestScene.Settings.SeamHeightTolerance, TestScene.Body);
            waves.RequestAllMeshes();
            waves.CompleteMeshes(tiles);
            Assert.False(waves.RequestNearbyMeshes());
            var calculated = 0;
            while (waves.BeginWave().Tiles > 0)
            {
                var results = new Dictionary<int, TileTransfers>();
                foreach (var (i, _) in waves.Jobs)
                {
                    if (kept.Find((i, 0), [1], waves.Mask(i)) is not { } jumps)
                    {
                        if (calculated == most) return (calculated, 0);
                        calculated++;
                        jumps = GroundTiles.GenerateWaveTransfers(queries, tiles[i], [.. tiles.Where((_, n) => Math.Abs(n - i) == 1)], waves.Mask(i), default);
                        kept.Add((i, 0), [1], waves.Mask(i), jumps);
                    }
                    results.Add(i, jumps);
                }
                foreach (var (i, jumps) in results) waves.AddResult(i, jumps);
            }
            return (calculated, Enumerable.Range(0, 3).Sum(i => waves.Generated(i)!.Count));
        }
    }
}
