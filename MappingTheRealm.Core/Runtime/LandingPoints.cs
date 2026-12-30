using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>Finds places to land on a way that is walked, so the flight replaces as much of it as it can.</summary>
public static class LandingPoints
{
    private const float First = 6;
    private const float Spacing = 1;
    private const float Shortest = 6;

    /// <summary>
    /// Points along a way, from close to its end back to its start, with growing gaps. The end is often indoors, where
    /// no flight gets, and how far that goes is unknown.
    /// </summary>
    public static List<Vector3> BeforeEnd(Vector3 from, IReadOnlyList<Vector3> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var points = new List<Vector3>();
        var (walked, next) = (0f, First);
        for (var i = path.Count - 1; i >= 0; i--)
        {
            var (end, start) = (path[i], i == 0 ? from : path[i - 1]);
            var length = Vector3.Distance(end, start);
            for (; next <= walked + length; next *= 2)
                points.Add(Vector3.Lerp(end, start, (next - walked) / length));
            walked += length;
        }
        if (points.Count == 0 || Vector3.Distance(points[^1], from) > 1) points.Add(from);
        return points;
    }

    /// <summary>Where to land when the goal is right next to the place: somewhere around it, as close to the goal as possible.</summary>
    public static Vector3? Beside(Vector3 place, Vector3 goal, float distance, Func<Vector3, Vector3?> floor)
    {
        ArgumentNullException.ThrowIfNull(floor);
        const int sides = 12;
        return Enumerable.Range(0, sides).Select(i =>
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / sides);
                return place + new Vector3(cos, 0, sin) * distance;
            })
            .OrderBy(p => WalkedTrail.Horizontal(p, goal)).Select(floor).FirstOrDefault(p => p.HasValue);
    }

    /// <summary>
    /// Where to land to get past a place on foot: the first point farther on along the way that is far enough from it,
    /// or else the goal when that is not right next to it.
    /// </summary>
    /// <param name="distance">How far it has to be from the place.</param>
    /// <param name="floor">The ground to land on at a point, or null when there is none.</param>
    public static Vector3? Past(Vector3 place, IReadOnlyList<Vector3> path, float distance, float longest, Func<Vector3, Vector3?> floor)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(floor);
        var from = place;
        var walked = 0f;
        foreach (var to in path)
        {
            var length = Vector3.Distance(from, to);
            var parts = Math.Max(1, (int)MathF.Ceiling(length / Spacing));
            for (var i = 1; i <= parts; i++)
            {
                if (walked + length * i / parts > longest) return null;
                var point = Vector3.Lerp(from, to, (float)i / parts);
                if (WalkedTrail.Horizontal(point, place) >= distance && floor(point) is { } ground) return ground;
            }
            walked += length;
            from = to;
        }
        // The goal comes before that. A flight over a few steps would not even take off.
        return path.Count > 0 && WalkedTrail.Horizontal(path[^1], place) >= Shortest ? floor(path[^1]) : null;
    }
}
