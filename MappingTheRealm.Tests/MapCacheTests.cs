using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.IO;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Scene;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>Saved tiles of a room that is divided by a wall with a gate.</summary>
public class MapCacheTests
{
    private const ulong Gate = 4;
    private static readonly ulong[] NoNeighbours = new ulong[8];
    private static readonly Vector3 Closed = default, Raised = new(0, 6, 0);

    [Fact]
    public void Gate_that_moved_since_the_last_visit_gets_a_new_mesh()
    {
        Assert.Equal(Reuse.Rebuild, Decide(Raised, Closed));
        Assert.Equal(Reuse.Rebuild, Decide(Closed, Raised));
        Assert.Equal(Reuse.Rebuild, Decide(Raised, new(0, 3, 0)));
    }

    [Fact]
    public void Gate_that_stands_where_it_was_keeps_its_mesh()
    {
        Assert.Equal(Reuse.All, Decide(Closed, Closed));
        Assert.Equal(Reuse.All, Decide(Raised, Raised));
        Assert.Equal(Reuse.All, Decide(Raised, Raised + new Vector3(0, 0.02f, 0)));
        Assert.Equal(Reuse.All, Decide(Closed, new(0, 0.02f, 0)));
    }

    [Fact]
    public void Part_that_moves_all_the_time_keeps_its_mesh()
    {
        var (saved, now) = (Fingerprint(Raised), Fingerprint(new(0, 3, 0)));
        Assert.True(TileReuse.Matches(saved, now, new HashSet<ulong> { Gate }));
        Assert.False(TileReuse.Matches(saved, now, new HashSet<ulong> { 3 }));
    }

    [Fact]
    public void Earlier_places_of_a_lift_are_kept_but_not_without_end()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var header = GroundTiles.Header(1, 1);
            var ground = GroundTiles.CacheFiles(folder.FullName, "zone").Ground;
            NavTile? mesh = null;
            for (var visit = 0; visit < 12; visit++)
            {
                var room = Room(new(0, visit, 0));
                mesh = GroundTiles.BuildMesh(GroundTiles.Soup(room, 0, 0), 0, 0, default, out _);
                var entries = new Dictionary<(int X, int Z), TileEntry>
                    { [(0, 0)] = new(GroundTiles.Fingerprint(room, 0, 0), GroundTiles.MeshHash(mesh!), NoNeighbours) };
                GroundVariants.Preserve(ground, header, entries, default);
                GroundTiles.Write(folder.FullName, "zone", header, null, [(0, 0, mesh)], entries);
            }
            using var variants = GroundVariants.Open(ground, header)!;
            Assert.Equal(Enumerable.Range(3, 8), Enumerable.Range(0, 12).Where(visit =>
                GroundVariants.TryRestore(variants, (0, 0), Fingerprint(new(0, visit, 0)), out _, out _, out _)));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void Mirrored_parts_are_counted_with_a_few_places()
    {
        var parts = new List<SoupInput>();
        for (var i = 0; i < 8; i++)
            foreach (var (kind, side) in new[] { (InstanceKind.FileMesh, -1f), (InstanceKind.FileMesh, 1f), (InstanceKind.Box, -1f) })
                parts.Add(new(new SceneInstance(1, kind, "", Matrix4x4.CreateScale(side, 2, 3) * Matrix4x4.CreateTranslation(i, 0, 0), Aabb.Empty,
                    0x2000, 0xFFFFFFFF, InstanceSource.BgPart), null, 0, 0, null));
        var (count, places) = GroundTiles.MirroredParts(parts);
        Assert.Equal(8, count);
        Assert.Equal(Enumerable.Range(0, 5).Select(i => new Vector3(i, 0, 0)), places);
    }

    [Fact]
    public void Tiles_built_again_get_the_jumps_over_wide_gaps_in_the_second_step()
    {
        List<SoupInput> inputs = [Part(1, new(2, 62, 2, 26), -1, 0), Part(2, new(2, 62, 32, 62), -1, 0)];
        (int, int)[] tiles = [(0, 0)];
        var soup = GroundTiles.Soup(inputs, 0, 0);
        var mesh = GroundTiles.BuildMesh(soup, 0, 0, default, out _)!;
        var existing = new Dictionary<(int X, int Z), NavTile?> { [(0, 0)] = mesh };
        var (near, state) = GroundTiles.GenerateTransfers(soup, mesh, [], default);
        var far = GroundTiles.GenerateExtendedTransfers(soup, mesh, [], state, default);
        Assert.True(far.Count > near.Count);

        Assert.Equal(far.Count, Built(null, null));
        var cache = new GroundTiles.LiveCache();
        List<(int X, int Z)> unfinished = [];
        Assert.Equal(near.Count, Built(cache, unfinished));
        Assert.Equal([(0, 0)], unfinished);
        Assert.Equal(far.Count, Built(cache, null));
        // Now they are known, so nothing is missing any more.
        unfinished.Clear();
        Assert.Equal(far.Count, Built(cache, unfinished));
        Assert.Empty(unfinished);

        int Built(GroundTiles.LiveCache? known, List<(int X, int Z)>? withoutFar) => GroundTiles.RebuildTouched(inputs, tiles, existing, true,
            known, 1, out _, out _, default, withoutFar: withoutFar).Single().Mesh.Transfers.Count;
    }

    private static Reuse Decide(Vector3 saved, Vector3 now) =>
        TileReuse.Decide(new TileEntry(Fingerprint(saved), 1, NoNeighbours), Fingerprint(now), NoNeighbours);

    private static TileFingerprint Fingerprint(Vector3 gate) => GroundTiles.Fingerprint(Room(gate), 0, 0);

    private static List<SoupInput> Room(Vector3 gate) =>
    [
        Part(1, new(2, 62, 2, 62), -1, 0),
        Part(2, new(1, 28, 31.5f, 32.5f), 0, 4),
        Part(3, new(36, 63, 31.5f, 32.5f), 0, 4),
        Part(Gate, new(28, 36, 31.5f, 32.5f), 0, 4, gate)
    ];

    private static SoupInput Part(ulong key, Block b, float y0, float y1, Vector3 moved = default)
    {
        var placed = Matrix4x4.CreateScale((b.X1 - b.X0) / 2, (y1 - y0) / 2, (b.Z1 - b.Z0) / 2) *
            Matrix4x4.CreateTranslation((b.X0 + b.X1) / 2, (y0 + y1) / 2, (b.Z0 + b.Z1) / 2);
        var live = placed * Matrix4x4.CreateTranslation(moved);
        var bounds = Aabb.Empty;
        foreach (var corner in AnalyticMeshes.Create(InstanceKind.Box, live).Vertices) bounds = bounds.Encapsulate(corner);
        return new(new SceneInstance(key, InstanceKind.Box, "", live, bounds, 0x2000, 0xFFFFFFFF, InstanceSource.BgPart)
            { LayoutTransform = placed }, null, 0, 0, null);
    }
}
