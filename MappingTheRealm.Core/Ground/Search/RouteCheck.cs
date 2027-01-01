using System.Diagnostics;
using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Runtime;

namespace MappingTheRealm.Ground.Search;

/// <summary>Checks planned routes against the scene's collision, because the mesh can miss something thin or new.</summary>
public static class RouteCheck
{
    private const float Step = 0.25f;
    private const float Stretch = 12f;
    // The mesh ends exactly one body radius before a wall, so touching it is normal.
    private const float Touching = -0.05f;
    // The character already stands at the start, and a goal is often right next to something.
    private const float Ends = 1f;
    private const float Around = 1.2f;
    private const float NextTo = 2f;
    private const int MostDetours = 3;

    /// <summary>Where the body hits something on the way, and the horizontal direction it was going.</summary>
    /// <param name="Left">How much of the route is left from there.</param>
    public readonly record struct Hit(Vector3 Position, Vector2 Heading, float Left);

    /// <param name="walks">Whether the way to a point, by its index, is walked. Jumps have their own checks.</param>
    /// <param name="budget">Time after which the rest of the route is taken as it is.</param>
    public static Hit? FirstHit(Vector3 from, IReadOnlyList<Vector3> points, Func<int, bool> walks, PointLocator locator,
        Func<Aabb, BodyQueries?> collision, TimeSpan budget, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(walks);
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(collision);
        if (points.Count == 0) return null;
        var started = Stopwatch.GetTimestamp();
        var goal = points[^1];
        var feet = new List<Vector3>();
        var last = from;
        var at = 0;
        for (var i = 0; i < points.Count; i++)
        {
            var next = points[i];
            if (walks(i))
            {
                var parts = Math.Max(1, (int)MathF.Ceiling(Horizontal(last, next) / Step));
                for (var k = feet.Count == 0 ? 0 : 1; k <= parts; k++)
                {
                    var p = Vector3.Lerp(last, next, (float)k / parts);
                    // The floor between two points of a route can rise and fall.
                    var poly = locator.Locate(feet.Count > 0 ? p with { Y = feet[^1].Y } : p, 0.6f);
                    if (poly == PolyRef.None)
                    {
                        // Off the mesh, such as the last steps to a goal inside something. Nothing is known about the floor there.
                        if (Check() is { } early) return early;
                        feet.Clear();
                        continue;
                    }
                    p.Y = locator.HeightAt(poly, p.X, p.Z);
                    feet.Add(p);
                    at = i;
                    if (feet.Count * Step < Stretch) continue;
                    if (Check() is { } hit) return hit;
                    if (Stopwatch.GetElapsedTime(started) > budget) return null;
                }
            }
            else
            {
                if (Check() is { } hit) return hit;
                feet.Clear();
            }
            last = next;
        }
        return Check();

        Hit? Check()
        {
            if (feet.Count < 2) return null;
            cancel.ThrowIfCancellationRequested();
            var area = new Aabb(feet[0], feet[0]);
            foreach (var p in feet) area = area.Encapsulate(p);
            if (collision(area.Expand(2)) is { } body)
                for (var i = 1; i < feet.Count; i++)
                {
                    var (a, b) = (feet[i - 1], feet[i]);
                    if (Horizontal(a, from) < Ends || Horizontal(b, goal) < Ends || body.SweepClear(a, b, Touching)) continue;
                    var heading = new Vector2(b.X - a.X, b.Z - a.Z);
                    return new(a, heading.LengthSquared() > 1e-8f ? Vector2.Normalize(heading) : default, LeftFrom(a));
                }
            feet.RemoveRange(0, feet.Count - 1);
            return null;
        }

        float LeftFrom(Vector3 position)
        {
            // The hit may be a few points earlier, but that only matters for comparing routes roughly.
            var left = Horizontal(position, points[at]);
            for (var i = at + 1; i < points.Count; i++) left += Horizontal(points[i - 1], points[i]);
            return left;
        }
    }

    /// <summary>
    /// Plans a route, and again around everything it would run into. When there is no free way, it takes the route that
    /// gets closest to the goal: something may still open, and the character notices when it really gets stuck.
    /// </summary>
    /// <param name="keep">Gets every route that is the best one so far, for when the rest takes too long.</param>
    public static T? Plan<T>(StuckCircle[] circles, Func<StuckCircle[], T?> plan, Func<T, Hit?> check, Action<T>? keep = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(circles);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(check);
        var route = plan(circles);
        var (best, closest) = (route, float.PositiveInfinity);
        Hit? before = null;
        // Where the areas around the obstacle it hit last begin.
        var first = circles.Length;
        for (var tries = 0; route != null; tries++)
        {
            if (check(route) is not { } hit) return route;
            if (hit.Left < closest - 0.5f)
            {
                (best, closest) = (route, hit.Left);
                keep?.Invoke(route);
            }
            if (tries == MostDetours || before is { } same && Vector3.Distance(same.Position, hit.Position) < 0.5f) break;
            before = hit;
            var ahead = new Vector3(hit.Heading.X, 0, hit.Heading.Y) * 0.5f;
            // Still the same wide obstacle, so the area around it has to grow faster than one step at a time.
            var beside = first < circles.Length && Array.Exists(circles[first..], c => Horizontal(c.Center, hit.Position) <= c.Radius + NextTo);
            var radius = beside ? 2 * circles[^1].Radius : Around;
            if (!beside) first = circles.Length;
            circles = [.. circles[..first], .. circles[first..].Select(c => c with { Radius = radius }), new(hit.Position + ahead, radius)];
            route = plan(circles);
        }
        return best;
    }

    private static float Horizontal(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
}
