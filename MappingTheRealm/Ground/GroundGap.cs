using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Navigation.Terrain;

/// <summary>Where two parts of the ground that aren't connected come closest, to tell what is wrong with a map.</summary>
internal static class GroundGap
{
    private const float Spacing = 1;
    private static readonly float[] Cells = [2, 8, 32, 128];

    /// <returns>The nearest points of the ground that can be walked to and of the ground around the goal, or null.</returns>
    internal static (Vector3 From, Vector3 To)? Find(NavWorld world, long start, long goal, CancellationToken cancel = default)
    {
        var reach = PieceReach.Get(world);
        var near = Outline(world, reach, reach.WalkingFrom([start], cancel), cancel);
        var far = Outline(world, reach, reach.WalkingFrom([goal], cancel), cancel);
        if (near.Count == 0 || far.Count == 0) return null;
        foreach (var cell in Cells)
        {
            var buckets = new Dictionary<(int X, int Z), List<Vector3>>();
            foreach (var point in far)
            {
                if (!buckets.TryGetValue(Key(point, cell), out var bucket)) buckets[Key(point, cell)] = bucket = [];
                bucket.Add(point);
            }
            (Vector3 From, Vector3 To)? best = null;
            // Farther ones may be missed with cells of this size.
            var least = cell * cell;
            foreach (var from in near)
            {
                cancel.ThrowIfCancellationRequested();
                var (x, z) = Key(from, cell);
                for (var i = x - 1; i <= x + 1; i++)
                    for (var j = z - 1; j <= z + 1; j++)
                    {
                        if (!buckets.TryGetValue((i, j), out var bucket)) continue;
                        foreach (var to in bucket)
                            if (Vector3.DistanceSquared(from, to) is var distance && distance <= least)
                                (least, best) = (distance, (from, to));
                    }
            }
            if (best != null) return best;
        }
        return null;
    }

    /// <summary>Places where the two parts are close to each other, the closest first and not next to each other.</summary>
    /// <param name="rise">How much higher the other side may be, and with <paramref name="drop"/> how much lower.</param>
    internal static List<(Vector3 From, Vector3 To)> Small(NavWorld world, long start, long goal, float width, float rise, float drop, int most,
        CancellationToken cancel = default)
    {
        var reach = PieceReach.Get(world);
        var buckets = new Dictionary<(int X, int Z), List<Vector3>>();
        foreach (var point in Outline(world, reach, reach.WalkingFrom([goal], cancel), cancel))
        {
            if (!buckets.TryGetValue(Key(point, width), out var bucket)) buckets[Key(point, width)] = bucket = [];
            bucket.Add(point);
        }
        var found = new List<(float Distance, Vector3 From, Vector3 To)>();
        foreach (var from in Outline(world, reach, reach.WalkingFrom([start], cancel), cancel))
        {
            cancel.ThrowIfCancellationRequested();
            var (x, z) = Key(from, width);
            (float Distance, Vector3 To)? best = null;
            for (var i = x - 1; i <= x + 1; i++)
                for (var j = z - 1; j <= z + 1; j++)
                    if (buckets.TryGetValue((i, j), out var bucket))
                        foreach (var to in bucket)
                            if (to.Y - from.Y <= rise && from.Y - to.Y <= drop && Vector2.Distance(new(from.X, from.Z), new(to.X, to.Z)) <= width &&
                                Vector3.Distance(from, to) is var distance && (best is not { } other || distance < other.Distance))
                                best = (distance, to);
            if (best is { } closest) found.Add((closest.Distance, from, closest.To));
        }
        found.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        List<(Vector3 From, Vector3 To)> places = [];
        foreach (var (_, from, to) in found)
        {
            if (places.Count == most) break;
            if (!places.Exists(place => Vector3.Distance(place.From, from) < 2 * Spacing)) places.Add((from, to));
        }
        return places;
    }

    private static (int X, int Z) Key(Vector3 point, float cell) => ((int)MathF.Floor(point.X / cell), (int)MathF.Floor(point.Z / cell));

    private static List<Vector3> Outline(NavWorld world, PieceReach reach, bool[] pieces, CancellationToken cancel)
    {
        var points = new List<Vector3>();
        for (var t = 0; t < world.Tiles.Count; t++)
        {
            cancel.ThrowIfCancellationRequested();
            var tile = world.Tiles[t];
            for (var p = 0; p < tile.PolyCount; p++)
            {
                if (!pieces[reach.PieceOf(PolyRef.Make(t, p))]) continue;
                var (first, end) = (tile.PolyStart[p], tile.PolyStart[p + 1]);
                for (var e = first; e < end; e++)
                {
                    if (tile.EdgeKinds[e] == EdgeKind.Internal) continue;
                    var (a, b) = (Vertex(tile, e), Vertex(tile, e + 1 < end ? e + 1 : first));
                    var parts = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(a, b) / Spacing));
                    for (var i = 0; i < parts; i++) points.Add(Vector3.Lerp(a, b, (float)i / parts));
                }
            }
        }
        return points;
    }

    private static Vector3 Vertex(NavTile tile, int edge)
    {
        var v = tile.PolyVerts[edge];
        return new(tile.X[v], tile.Y[v], tile.Z[v]);
    }
}
