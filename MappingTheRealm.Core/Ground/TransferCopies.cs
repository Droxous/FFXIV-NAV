using System.Numerics;

namespace MappingTheRealm.Ground;

/// <summary>
/// Cutting an area out of the ground copies the jumps of the affected polygons into new tiles, under new ids.
/// This matches them up again, so a jump that failed is recognised in both.
/// </summary>
public static class TransferCopies
{
    /// <summary>Adds the ids that the given transfers have in the cut world.</summary>
    public static void AddCopies(HashSet<(int Tile, int Index)>? ids, NavWorld original, NavWorld cut)
    {
        if (ids is not { Count: > 0 } || ReferenceEquals(original, cut)) return;
        foreach (var (tile, index) in ids.ToArray())
        {
            if ((uint)tile >= (uint)original.Tiles.Count || original.Tiles[tile].Transfers is var known && (uint)index >= (uint)known.Count)
                continue;
            for (var t = original.Tiles.Count; t < cut.Tiles.Count; t++)
                if (IndexOf(cut.Tiles[t].Transfers, known.Takeoff[index], known.Landing[index]) is >= 0 and var copy)
                    ids.Add((t, copy));
        }
    }

    /// <summary>The id in the original world of a transfer in a cut one.</summary>
    public static (int Tile, int Index)? Original(NavWorld original, NavWorld cut, int copyTile, int copyIndex)
    {
        if (copyTile < original.Tiles.Count) return (copyTile, copyIndex);
        if (copyTile >= cut.Tiles.Count || cut.Tiles[copyTile].Transfers is var copies && copyIndex >= copies.Count) return null;
        var (takeoff, landing) = (copies.Takeoff[copyIndex], copies.Landing[copyIndex]);
        for (var t = 0; t < original.Tiles.Count; t++)
        {
            var tile = original.Tiles[t];
            if (takeoff.X < tile.BoundsMin.X - 1 || takeoff.X > tile.BoundsMax.X + 1 ||
                takeoff.Z < tile.BoundsMin.Z - 1 || takeoff.Z > tile.BoundsMax.Z + 1) continue;
            if (IndexOf(tile.Transfers, takeoff, landing) is >= 0 and var index) return (t, index);
        }
        return null;
    }

    private static int IndexOf(TileTransfers transfers, Vector3 takeoff, Vector3 landing)
    {
        for (var i = 0; i < transfers.Count; i++)
            if (transfers.Takeoff[i] == takeoff && transfers.Landing[i] == landing) return i;
        return -1;
    }
}
