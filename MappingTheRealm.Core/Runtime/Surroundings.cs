using System.IO.Compression;
using System.Numerics;
using MappingTheRealm.Geometry;

namespace MappingTheRealm.Runtime;

/// <summary>
/// The loaded collision around a place as a short text, so that a problem report has what is needed to build the place again
/// in a test. The coordinates in it are relative to the place, in centimetres.
/// </summary>
public static class Surroundings
{
    public const float Reach = 12;
    public const float Below = 4, Above = 5;
    public const int MostTriangles = 500;
    private const byte Version = 1;
    private const float Unit = 0.01f;
    private const int MostBytes = 1 << 20;

    public static Aabb Around(Vector3 place) => new(place - new Vector3(Reach, Below, Reach), place + new Vector3(Reach, Above, Reach));

    /// <summary>The triangles closest to the place, or null when there are none.</summary>
    public static string? Write(CollisionSoup soup, Vector3 place)
    {
        ArgumentNullException.ThrowIfNull(soup);
        var box = Around(place);
        var near = new List<(float Distance, int Index)>();
        for (var i = 0; i < soup.Count; i++)
        {
            var bounds = soup.TriangleBounds[i];
            if (bounds.Max.X < box.Min.X || bounds.Min.X > box.Max.X || bounds.Max.Y < box.Min.Y || bounds.Min.Y > box.Max.Y ||
                bounds.Max.Z < box.Min.Z || bounds.Min.Z > box.Max.Z) continue;
            near.Add((Vector3.DistanceSquared(place, Vector3.Clamp(place, bounds.Min, bounds.Max)), i));
        }
        if (near.Count == 0) return null;
        near.Sort();
        if (near.Count > MostTriangles) near.RemoveRange(MostTriangles, near.Count - MostTriangles);
        // Neighbours in the collision share corners, which makes the text shorter.
        near.Sort((a, b) => a.Index.CompareTo(b.Index));

        var (corners, faces, numbers, materials) = (new MemoryStream(), new MemoryStream(), new Dictionary<(int, int, int), int>(), new List<ulong>());
        var last = (X: 0, Y: 0, Z: 0);
        foreach (var (_, i) in near)
        {
            Corner(soup.A[i]);
            Corner(soup.B[i]);
            Corner(soup.C[i]);
            faces.WriteByte((byte)soup.Flags[i]);
            var material = materials.IndexOf(soup.Material[i]);
            if (material < 0)
            {
                material = materials.Count;
                materials.Add(soup.Material[i]);
            }
            Number(faces, (ulong)material);
        }
        var all = new MemoryStream();
        Number(all, (ulong)materials.Count);
        foreach (var material in materials) Number(all, material);
        Number(all, (ulong)numbers.Count);
        corners.WriteTo(all);
        Number(all, (ulong)near.Count);
        faces.WriteTo(all);

        var packed = new MemoryStream();
        packed.WriteByte(Version);
        using (var deflate = new DeflateStream(packed, CompressionLevel.SmallestSize, true)) all.WriteTo(deflate);
        return Convert.ToBase64String(packed.ToArray());

        void Corner(Vector3 world)
        {
            var at = (world - place) / Unit;
            var key = (X: (int)MathF.Round(at.X), Y: (int)MathF.Round(at.Y), Z: (int)MathF.Round(at.Z));
            if (numbers.TryGetValue(key, out var number)) Number(faces, (ulong)(numbers.Count - number));
            else
            {
                Number(faces, 0);
                numbers.Add(key, numbers.Count);
                Signed(corners, key.X - last.X);
                Signed(corners, key.Y - last.Y);
                Signed(corners, key.Z - last.Z);
                last = key;
            }
        }
    }

    /// <summary>The triangles of a text, moved so that the place is where the caller wants it.</summary>
    /// <exception cref="FormatException">The text is damaged.</exception>
    public static List<CollisionTriangle> Read(string text, Vector3 place)
    {
        ArgumentNullException.ThrowIfNull(text);
        var packed = Convert.FromBase64String(text);
        if (packed.Length < 2 || packed[0] != Version) throw new FormatException("The surroundings are from another version.");
        try
        {
            using var deflate = new DeflateStream(new MemoryStream(packed, 1, packed.Length - 1), CompressionMode.Decompress);
            var all = new byte[MostBytes];
            var length = deflate.ReadAtLeast(all, all.Length, throwOnEndOfStream: false);
            var data = new MemoryStream(all, 0, length);
            var materials = new ulong[Count()];
            for (var i = 0; i < materials.Length; i++) materials[i] = Number(data);
            var corners = new Vector3[Count()];
            var last = (X: 0L, Y: 0L, Z: 0L);
            for (var i = 0; i < corners.Length; i++)
            {
                last = (last.X + Signed(data), last.Y + Signed(data), last.Z + Signed(data));
                corners[i] = place + new Vector3(last.X, last.Y, last.Z) * Unit;
            }
            var triangles = new List<CollisionTriangle>(Count());
            var known = 0;
            for (var i = 0; i < triangles.Capacity; i++)
            {
                var (a, b, c) = (Corner(), Corner(), Corner());
                var flags = data.ReadByte();
                if (flags < 0) throw new EndOfStreamException();
                triangles.Add(new(a, b, c, materials[(int)Number(data)], 0, (TriangleFlags)flags));
            }
            return triangles;

            int Count() => Number(data) is <= MostBytes and var count ? (int)count : throw new FormatException("The surroundings are damaged.");

            // Zero is the next new corner, and anything else says how far back the corner is.
            Vector3 Corner() => Number(data) is var back && back == 0 ? corners[known++] : corners[known - checked((int)back)];
        }
        catch (Exception e) when (e is IndexOutOfRangeException or EndOfStreamException or InvalidDataException or ArgumentOutOfRangeException or OverflowException)
        {
            throw new FormatException("The surroundings are damaged.", e);
        }
    }

    private static void Signed(MemoryStream to, long value) => Number(to, (ulong)(value << 1 ^ value >> 63));
    private static long Signed(MemoryStream from) => Number(from) is var n ? (long)(n >> 1) ^ -(long)(n & 1) : 0;

    private static void Number(MemoryStream to, ulong value)
    {
        for (; value >= 0x80; value >>= 7) to.WriteByte((byte)(value | 0x80));
        to.WriteByte((byte)value);
    }

    private static ulong Number(MemoryStream from)
    {
        var value = 0ul;
        for (var shift = 0; shift < 70; shift += 7)
        {
            var next = from.ReadByte();
            if (next < 0) throw new EndOfStreamException();
            value |= (ulong)(next & 0x7f) << shift;
            if (next < 0x80) return value;
        }
        throw new InvalidDataException();
    }
}
