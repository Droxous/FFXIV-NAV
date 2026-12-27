using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>An obstacle that no map knows, seen from above: everything within the radius of a line. It counts at every height.</summary>
public readonly record struct StuckWall(Vector3 Start, Vector3 End, float Radius)
{
    public bool IsCircle => Flat(End - Start).LengthSquared() < 0.01f;

    /// <summary>A smaller one around the same middle.</summary>
    public StuckWall Scale(float scale)
    {
        var (middle, half) = ((Start + End) / 2, (End - Start) / 2 * scale);
        return new(middle - half, middle + half, Radius * scale);
    }

    /// <summary>The horizontal distance between its line and the way from a to b.</summary>
    public float Distance(Vector3 a, Vector3 b)
    {
        var (p, q, r, s) = (Flat(Start), Flat(End), Flat(a), Flat(b));
        if (Cross(q - p, r - p) * Cross(q - p, s - p) < 0 && Cross(s - r, p - r) * Cross(s - r, q - r) < 0) return 0;
        return MathF.Min(MathF.Min(ToLine(r, p, q), ToLine(s, p, q)), MathF.Min(ToLine(p, r, s), ToLine(q, r, s)));
    }

    public float Distance(Vector3 point) => ToLine(Flat(point), Flat(Start), Flat(End));

    /// <summary>The two ways around it without the ends themselves, in points at the given distance from its line.</summary>
    public (List<Vector3> Left, List<Vector3> Right) WaysAround(Vector3 from, Vector3 to, float distance)
    {
        const int half = 6;
        var line = Flat(End - Start);
        var angle = line.LengthSquared() < 1e-6f ? 0 : MathF.Atan2(line.Y, line.X);
        // Corners outside the round ends, so that the straight legs between them keep the distance too.
        var reach = distance / MathF.Cos(MathF.PI / (2 * half));
        List<Vector2> points = [Flat(from), Flat(to)];
        for (var i = 0; i <= half; i++)
        {
            var turn = angle - MathF.PI / 2 + MathF.PI * i / half;
            var offset = reach * new Vector2(MathF.Cos(turn), MathF.Sin(turn));
            points.Add(Flat(End) + offset);
            points.Add(Flat(Start) - offset);
        }

        var hull = Hull(points);
        return (Between(hull, Flat(from), Flat(to), 1), Between(hull, Flat(from), Flat(to), -1));

        List<Vector3> Between(List<Vector2> around, Vector2 first, Vector2 last, int step)
        {
            var way = new List<Vector3>();
            var at = around.IndexOf(first);
            if (at < 0 || !around.Contains(last)) return way;
            for (var i = 1; i < around.Count; i++)
            {
                var point = around[(at + step * i + around.Count * i) % around.Count];
                if (point == last) break;
                way.Add(new(point.X, 0, point.Y));
            }
            // The height changes evenly along the way.
            var length = 0f;
            var total = way.Prepend(from).Zip(way.Append(to)).Sum(p => Vector2.Distance(Flat(p.First), Flat(p.Second)));
            var previous = first;
            for (var i = 0; i < way.Count; i++)
            {
                length += Vector2.Distance(previous, Flat(way[i]));
                previous = Flat(way[i]);
                way[i] = way[i] with { Y = from.Y + (to.Y - from.Y) * length / total };
            }
            return way;
        }
    }

    private static List<Vector2> Hull(List<Vector2> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        var hull = new List<Vector2>();
        foreach (var way in new[] { sorted, Enumerable.Reverse(sorted).ToList() })
        {
            var start = hull.Count;
            foreach (var point in way)
            {
                while (hull.Count >= start + 2 && Cross(hull[^1] - hull[^2], point - hull[^2]) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(point);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    private static float ToLine(Vector2 point, Vector2 a, Vector2 b)
    {
        var length = (b - a).LengthSquared();
        var t = length < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(point - a, b - a) / length, 0, 1);
        return Vector2.Distance(point, a + (b - a) * t);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    private static Vector2 Flat(Vector3 point) => new(point.X, point.Z);
}
