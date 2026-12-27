using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.Transfers;

namespace MappingTheRealm.Ground;

/// <summary>
/// Narrow openings across a tile border that fall between the samples, mostly doors that are not in line with the grid.
/// Within a tile that is what <see cref="NarrowWalks"/> are for. Between tiles they are links, which are simply walked.
/// </summary>
internal static class BorderWalks
{
    // How many samples on each side of the border it looks at.
    private const int Depth = 3;
    private const int Row = 2 * Depth;

    private readonly record struct Spot(int Along, int Across, Vector3 Position, long Poly);

    internal static List<(int Poly, Vector3 Takeoff, Vector3 Landing, int LandingTile, int LandingPoly, Vector2 Direction, TransferKind Kind,
        float Cost, float FromRest)> Find(NavTile tile, NavWorld world, PointLocator locator, BodyQueries body, BodyParams bodyParams,
        BuilderSettings settings, bool[]? takeoffMask, CancellationToken cancel)
    {
        var found = new List<(int, Vector3, Vector3, int, int, Vector2, TransferKind, float, float)>();
        var own = 0;
        while (own < world.Tiles.Count && world.Tiles[own].Id != tile.Id) own++;
        if (own == world.Tiles.Count) return found;
        var (size, spacing) = ((int)MathF.Round(settings.TileSize / settings.Spacing), settings.Spacing);
        var origin = new Vector2(tile.Id % 2048 - 1024, tile.Id / 2048 - 1024) * settings.TileSize;
        var (scratch, supports) = (new List<float>(), new List<float>());
        foreach (var (outX, outZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            cancel.ThrowIfCancellationRequested();
            var beside = TileBuilder.TileId(tile.Id % 2048 - 1024 + outX, tile.Id / 2048 - 1024 + outZ);
            var other = 0;
            while (other < world.Tiles.Count && world.Tiles[other].Id != beside) other++;
            if (other < world.Tiles.Count && Near(outX, outZ)) Border(other, outX, outZ);
        }
        return found;

        // The map is built in waves, and most of them do not get to every border.
        bool Near(int outX, int outZ)
        {
            const float reach = 1;
            for (var p = 0; p < tile.PolyCount; p++)
            {
                if (takeoffMask is not null && !takeoffMask[p]) continue;
                for (var e = tile.PolyStart[p]; e < tile.PolyStart[p + 1]; e++)
                {
                    var (x, z) = (tile.X[tile.PolyVerts[e]] - origin.X, tile.Z[tile.PolyVerts[e]] - origin.Y);
                    var away = outX > 0 ? settings.TileSize - x : outX < 0 ? x : outZ > 0 ? settings.TileSize - z : z;
                    if (away <= reach) return true;
                }
            }
            return false;
        }

        void Border(int other, int outX, int outZ)
        {
            var (low, high) = (MathF.Max(tile.BoundsMin.Y, world.Tiles[other].BoundsMin.Y), MathF.Min(tile.BoundsMax.Y, world.Tiles[other].BoundsMax.Y));
            if (low > high + bodyParams.StepHeight) return;
            var spots = new List<Spot>();
            var first = new int[size * Row + 1];
            for (var along = 0; along < size; along++)
                for (var across = 0; across < Row; across++)
                {
                    // Across counts from the inside to the outside, and the border is in the middle.
                    var steps = (across - Depth + 0.5f) * spacing;
                    var side = (along + 0.5f) * spacing;
                    var x = origin.X + (outX != 0 ? (outX > 0 ? settings.TileSize : 0) + outX * steps : side);
                    var z = origin.Y + (outZ != 0 ? (outZ > 0 ? settings.TileSize : 0) + outZ * steps : side);
                    body.Supports(x, z, low - bodyParams.StepHeight, high + bodyParams.StepHeight, supports);
                    foreach (var height in supports)
                    {
                        var position = new Vector3(x, height, z);
                        var poly = locator.Locate(position, 0.1f);
                        if (poly != PolyRef.None && PolyRef.Tile(poly) == (across < Depth ? own : other)) spots.Add(new(along, across, position, poly));
                    }
                    first[along * Row + across + 1] = spots.Count;
                }

            // Spots next to each other belong together, since a wall always takes up more room than that.
            var group = new int[spots.Count];
            for (var i = 0; i < group.Length; i++) group[i] = i;
            for (var i = 0; i < group.Length; i++)
            {
                Join(i, spots[i].Along + 1, spots[i].Across);
                Join(i, spots[i].Along, spots[i].Across + 1);
            }

            var best = new Dictionary<(int, int), (Spot From, Spot To)>();
            for (var i = 0; i < spots.Count; i++)
            {
                var from = spots[i];
                if (from.Across >= Depth) continue;
                for (var across = Depth; across < Row; across++)
                    for (var along = Math.Max(0, from.Along - 2); along <= Math.Min(size - 1, from.Along + 2); along++)
                    {
                        var (di, dj) = (across - from.Across, along - from.Along);
                        if (di * di + dj * dj is < 2 or > 5) continue;
                        for (var j = first[along * Row + across]; j < first[along * Row + across + 1]; j++)
                        {
                            var to = spots[j];
                            var key = (Root(i), Root(j));
                            if (key.Item1 == key.Item2 || MathF.Abs(to.Position.Y - from.Position.Y) > bodyParams.StepHeight) continue;
                            if (best.TryGetValue(key, out var old) &&
                                Vector3.DistanceSquared(old.From.Position, old.To.Position) <= Vector3.DistanceSquared(from.Position, to.Position)) continue;
                            if (Connectivity.SupportedWalk(body, bodyParams, from.Position, to.Position, scratch)) best[key] = (from, to);
                        }
                    }
            }
            foreach (var (from, to) in best.Values)
            {
                var poly = PolyRef.Poly(from.Poly);
                if (takeoffMask is not null && !takeoffMask[poly]) continue;
                var way = to.Position - from.Position;
                found.Add((poly, from.Position, to.Position, world.Tiles[other].Id, PolyRef.Poly(to.Poly), Vector2.Normalize(new(way.X, way.Z)),
                    TransferKind.Link, way.Length(), 0));
            }

            void Join(int i, int along, int across)
            {
                if (along >= size || across >= Row) return;
                for (var j = first[along * Row + across]; j < first[along * Row + across + 1]; j++)
                    if (MathF.Abs(spots[j].Position.Y - spots[i].Position.Y) <= bodyParams.StepHeight) group[Root(j)] = Root(i);
            }

            int Root(int i)
            {
                while (group[i] != i) i = group[i] = group[group[i]];
                return i;
            }
        }
    }
}
