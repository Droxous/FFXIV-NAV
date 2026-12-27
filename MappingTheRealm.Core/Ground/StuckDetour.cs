using System.Numerics;
using MappingTheRealm.Runtime;

namespace MappingTheRealm.Ground;

/// <summary>
/// Plans around the places where the character got stuck. The normal route is kept when it stays clear of them,
/// and also when there is no other way.
/// </summary>
public static class StuckDetour
{
    private const int Sides = 12;
    private const float Smallest = 0.6f;
    private const float Floor = 3f;
    private const float LongestDetour = 150f;
    // A large area can also block the way around something small.
    private static readonly (float Scale, float Largest)[] Sizes = [(1f, float.PositiveInfinity), (0.5f, float.PositiveInfinity), (1f, 1.5f)];

    /// <param name="plan">Plans a route on the given mesh, or returns null.</param>
    /// <param name="measure">The points of a route, without the start, and whether it needs a jump.</param>
    public static T? Plan<T>(NavWorld world, PointLocator locator, StuckCircle[] circles, Vector3 from, Vector3 to,
        double seamHeightTolerance, Func<NavWorld, PointLocator, T?> plan,
        Func<T, (IReadOnlyList<Vector3> Points, bool Jumps)> measure) where T : class
    {
        var normal = plan(world, locator);
        if (normal == null || circles.Length == 0) return normal;
        var (points, jumps) = measure(normal);
        if (!Crosses(Fit(circles, from, to, 1, float.PositiveInfinity), from, points)) return normal;

        T? withJump = null;
        var longest = Length(from, points) + LongestDetour;
        // No detour that is short enough gets as far as the others.
        var (start, end) = (from, points[^1]);
        circles = Array.FindAll(circles, c =>
            WalkedTrail.Horizontal(start, c.Center) + WalkedTrail.Horizontal(c.Center, end) - 2 * c.Radius <= longest);
        foreach (var (scale, largest) in Sizes)
        {
            if (largest < float.PositiveInfinity && !circles.Any(c => c.Radius * 0.5f > largest)) continue;
            if (Cut(world, locator, Fit(circles, from, to, scale, largest), seamHeightTolerance) is not { } cut) continue;
            if (plan(cut.World, cut.Locator) is not { } detour) continue;
            var measured = measure(detour);
            if (Length(from, measured.Points) > longest) continue;
            if (jumps || !measured.Jumps) return detour;
            withJump ??= detour;
        }
        return withJump ?? normal;
    }

    /// <summary>Where to join a path again whose next point is the first one: past the place where the character got stuck.</summary>
    /// <remarks>Only the points in and right around that place are skipped, also when the path comes by again later.</remarks>
    public static int JoinAfter(StuckCircle[] place, IReadOnlyList<Vector3> path)
    {
        var join = 0;
        while (join < path.Count - 1 && Crosses([.. place], path[join], [path[join + 1]])) join++;
        return join;
    }

    // The start and the goal must stay on the mesh, so a circle never reaches them.
    private static List<StuckCircle> Fit(StuckCircle[] circles, Vector3 from, Vector3 to, float scale, float largest)
    {
        var fitted = new List<StuckCircle>(circles.Length);
        foreach (var (center, radius) in circles)
        {
            var size = MathF.Min(radius * scale, largest);
            foreach (var point in (ReadOnlySpan<Vector3>)[from, to])
                if (MathF.Abs(point.Y - center.Y) <= Floor)
                    size = MathF.Min(size, WalkedTrail.Horizontal(point, center) - Smallest);
            if (size >= Smallest) fitted.Add(new(center, size));
        }
        return fitted;
    }

    private static AvoidCut? Cut(NavWorld world, PointLocator locator, List<StuckCircle> circles, double seamHeightTolerance)
    {
        AvoidCut? cut = null;
        foreach (var (center, radius) in circles)
        {
            var ring = new Vector2[Sides];
            for (var i = 0; i < Sides; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / Sides);
                ring[i] = new(center.X + radius * cos, center.Z + radius * sin);
            }
            cut = AvoidCut.Create(cut?.World ?? world, cut?.Locator ?? locator, ring, center.Y - Floor, center.Y + Floor,
                seamHeightTolerance, out _) ?? cut;
        }
        return cut;
    }

    private static bool Crosses(List<StuckCircle> circles, Vector3 from, IReadOnlyList<Vector3> points)
    {
        foreach (var (center, radius) in circles)
        {
            var a = from;
            foreach (var b in points)
            {
                var (start, leg) = (new Vector2(a.X, a.Z), new Vector2(b.X - a.X, b.Z - a.Z));
                var c = new Vector2(center.X, center.Z);
                var t = leg.LengthSquared() > 1e-8f ? Math.Clamp(Vector2.Dot(c - start, leg) / leg.LengthSquared(), 0, 1) : 0;
                // The cut is a polygon inside the circle, so a detour may graze the circle itself.
                if (Vector2.Distance(start + t * leg, c) < radius * 0.9f && MathF.Abs(a.Y + (b.Y - a.Y) * t - center.Y) <= Floor)
                    return true;
                a = b;
            }
        }
        return false;
    }

    private static float Length(Vector3 from, IReadOnlyList<Vector3> points)
    {
        var length = 0f;
        foreach (var point in points)
        {
            length += Vector3.Distance(from, point);
            from = point;
        }
        return length;
    }
}
