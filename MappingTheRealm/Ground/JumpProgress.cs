using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using MappingTheRealm.IO;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Navigation.Terrain;

/// <summary>
/// The jumps of maps that are not finished yet. The file is only written at the end, so without this a build that ends early,
/// for example because the character leaves the zone, would start from nothing the next time.
/// </summary>
internal sealed class JumpProgress(int limit)
{
    private readonly List<Zone> zones = [];

    internal Zone Get(ZoneFileHeader header)
    {
        lock (zones)
        {
            var zone = zones.Find(z => z.Header == header) ?? new Zone(header);
            zones.Remove(zone);
            zones.Add(zone);
            if (zones.Count > limit) zones.RemoveAt(0);
            return zone;
        }
    }

    internal void Forget(ZoneFileHeader header)
    {
        lock (zones) zones.RemoveAll(z => z.Header == header);
    }

    internal sealed class Zone(ZoneFileHeader header)
    {
        private readonly Dictionary<(int X, int Z), (byte[] Inputs, List<(bool[] Mask, TileTransfers Jumps)> Parts)> tiles = [];
        internal ZoneFileHeader Header => header;
        internal int Count { get { lock (tiles) return tiles.Count; } }

        /// <param name="mask">The polygons whose jumps were looked for. The caller may change it afterwards.</param>
        internal void Add((int X, int Z) tile, byte[] inputs, bool[] mask, TileTransfers jumps)
        {
            lock (tiles)
            {
                if (!tiles.TryGetValue(tile, out var kept) || !kept.Inputs.AsSpan().SequenceEqual(inputs))
                    tiles[tile] = kept = (inputs, []);
                kept.Parts.Add(((bool[])mask.Clone(), jumps));
            }
        }

        internal TileTransfers? Find((int X, int Z) tile, byte[] inputs, bool[] mask)
        {
            lock (tiles)
            {
                if (!tiles.TryGetValue(tile, out var kept) || !kept.Inputs.AsSpan().SequenceEqual(inputs)) return null;
                foreach (var (done, jumps) in kept.Parts)
                    if (done.AsSpan().SequenceEqual(mask)) return jumps;
                return null;
            }
        }
    }

    /// <summary>What the jumps of a tile depend on: its own collision and mesh, and the meshes around it.</summary>
    internal static byte[] Inputs(TileEntry entry)
    {
        using var buffer = new MemoryStream();
        TileReuse.WriteEntries(buffer, new Dictionary<(int, int), TileEntry> { [default] = entry });
        return SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }
}
