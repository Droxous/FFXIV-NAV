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
        if (!Crosses(Fit(circles, from, to, 1, float.PositiveInfinity), from, points) &&
            !Bars(circles, from, to, 1, float.PositiveInfinity).Exists(bar => Crosses(bar, from, points))) return normal;

        T? withJump = null;
        var longest = Length(from, points) + LongestDetour;
        // No detour that is short enough gets as far as the others.
        var (start, end) = (from, points[^1]);
        circles = Array.FindAll(circles, c =>
            WalkedTrail.Horizontal(start, c.Center) + WalkedTrail.Horizontal(c.Center, end) - 2 * c.Radius <= longest);
        foreach (var (scale, largest) in Sizes)
        {
            if (largest < float.PositiveInfinity && !circles.Any(c => c.Radius * 0.5f > largest)) continue;
            if (Cut(world, locator, Fit(circles, from, to, scale, largest), Bars(circles, from, to, scale, largest), seamHeightTolerance)
                is not { } cut) continue;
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

    /// <summary>
    /// What blocks the way right before the goal is no place for a circle. Instead, a line across the way it came,
    /// longer every time, makes it come from another side.
    /// </summary>
    private static List<Bar> Bars(StuckCircle[] circles, Vector3 from, Vector3 to, float scale, float largest)
    {
        var bars = new List<Bar>();
        foreach (var (center, radius) in circles)
        {
            var size = MathF.Min(radius * scale, largest);
            var way = new Vector2(to.X - center.X, to.Z - center.Z);
            var distance = way.Length();
            if (MathF.Abs(to.Y - center.Y) > Floor || distance - Smallest >= size || distance < 0.1f) continue;
            way /= distance;
            var middle = new Vector2(center.X, center.Z) - way * BeforeObstacle;
            var bar = new Bar(middle, new(-way.Y, way.X), size, center.Y);
            if (bar.Distance(new(from.X, from.Z)) > Smallest || MathF.Abs(from.Y - center.Y) > Floor) bars.Add(bar);
        }
        return bars;
    }

    // Where the character stood, compared to the middle of the place.
    private const float BeforeObstacle = 0.4f;
    private const float HalfThickness = 0.15f;

    private readonly record struct Bar(Vector2 Middle, Vector2 Along, float Half, float Y)
    {
        internal Vector2 A => Middle - Along * Half;
        internal Vector2 B => Middle + Along * Half;
        internal float Distance(Vector2 point) => Vector2.Distance(point, Middle + Along * Math.Clamp(Vector2.Dot(point - Middle, Along), -Half, Half));
    }

    private static bool Crosses(Bar bar, Vector3 from, IReadOnlyList<Vector3> points)
    {
        static float Side(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
        var a = from;
        foreach (var b in points)
        {
            var (p, q) = (new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
            if (Side(bar.A, bar.B, p) * Side(bar.A, bar.B, q) < 0 && Side(p, q, bar.A) * Side(p, q, bar.B) < 0 &&
                MathF.Min(MathF.Abs(a.Y - bar.Y), MathF.Abs(b.Y - bar.Y)) <= Floor) return true;
            a = b;
        }
        return false;
    }

    private static AvoidCut? Cut(NavWorld world, PointLocator locator, List<StuckCircle> circles, List<Bar> bars, double seamHeightTolerance)
    {
        AvoidCut? cut = null;
        foreach (var bar in bars)
        {
            var across = new Vector2(-bar.Along.Y, bar.Along.X) * HalfThickness;
            cut = AvoidCut.Create(cut?.World ?? world, cut?.Locator ?? locator, [bar.A - across, bar.B - across, bar.B + across, bar.A + across],
                bar.Y - Floor, bar.Y + Floor, seamHeightTolerance, out _) ?? cut;
        }
        for (var first = 0; first < circles.Count; first++)
        {
            // An outline is a row of circles. Cutting along a straight part of it at once is much faster.
            var (center, radius) = circles[first];
            var last = first;
            while (last + 1 < circles.Count && InRow(circles, first, last + 1)) last++;
            var end = circles[last].Center;
            first = last;
            var way = new Vector2(end.X - center.X, end.Z - center.Z);
            // One half of the ring around each end.
            var turn = MathF.Atan2(way.Y, way.X) + MathF.PI / 2;
            var ring = new List<Vector2>();
            for (var i = 0; i < Sides; i++)
            {
                var (sin, cos) = MathF.SinCos(turn + MathF.Tau * (i + 0.5f) / Sides);
                var around = i < Sides / 2 ? center : end;
                ring.Add(new(around.X + radius * cos, around.Z + radius * sin));
            }
            cut = AvoidCut.Create(cut?.World ?? world, cut?.Locator ?? locator, ring, center.Y - Floor, center.Y + Floor,
                seamHeightTolerance, out _) ?? cut;
        }
        return cut;
    }

    private static bool InRow(List<StuckCircle> circles, int first, int last)
    {
        var (a, b) = (circles[first], circles[last]);
        var leg = new Vector2(b.Center.X - a.Center.X, b.Center.Z - a.Center.Z);
        if (leg.LengthSquared() < 1e-4f || b.Radius != a.Radius || MathF.Abs(b.Center.Y - a.Center.Y) > Floor / 3 ||
            WalkedTrail.Horizontal(circles[last - 1].Center, b.Center) > 1.7f * a.Radius) return false;
        var length = leg.Length();
        var along = leg / length;
        var before = -1f;
        for (var i = first; i <= last; i++)
        {
            var p = new Vector2(circles[i].Center.X - a.Center.X, circles[i].Center.Z - a.Center.Z);
            var at = Vector2.Dot(p, along);
            if (at < before || MathF.Abs(p.X * along.Y - p.Y * along.X) > 0.25f) return false;
            before = at;
        }
        return true;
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
