using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Runtime;

namespace MappingTheRealm.Ground;

/// <summary>
/// Finds free ground behind the character when it got stuck right after it started, so there is no way to walk back.
/// Without some distance to the place, no route can lead around it.
/// </summary>
public static class StepAway
{
    /// <summary>A way back that is shorter than this does not help.</summary>
    public const float Enough = 2f;
    private const float Step = 0.25f;
    private static readonly float[] Distances = [3f, 2.5f, 2f];
    // Straight back first, sideways last.
    private static readonly float[] Turns = [180, 150, -150, 120, -120, 90, -90];

    /// <param name="heading">Horizontal direction it was trying to go.</param>
    /// <param name="allowed">Whether it may walk straight to a point.</param>
    public static Vector3? Find(PointLocator locator, BodyQueries? body, Vector3 from, Vector2 heading, Func<Vector3, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(locator);
        if (heading.LengthSquared() < 1e-6f) return null;
        heading = Vector2.Normalize(heading);
        foreach (var distance in Distances)
            foreach (var turn in Turns)
            {
                var (sin, cos) = MathF.SinCos(turn * MathF.PI / 180);
                var direction = new Vector3(heading.X * cos - heading.Y * sin, 0, heading.X * sin + heading.Y * cos);
                if (Walk(direction, distance) is { } point && allowed?.Invoke(point) != false) return point;
            }
        return null;

        Vector3? Walk(Vector3 direction, float distance)
        {
            var at = from;
            for (var walked = Step; walked <= distance + 1e-3f; walked += Step)
            {
                var next = from + direction * walked;
                var poly = locator.Locate(next with { Y = at.Y }, 0.5f);
                if (poly == PolyRef.None) return null;
                next.Y = locator.HeightAt(poly, next.X, next.Z);
                if (body?.SweepClear(at, next, -0.05f) == false) return null;
                at = next;
            }
            return at;
        }
    }
}
