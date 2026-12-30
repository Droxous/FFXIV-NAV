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
                if (Walk(locator, body, from, Turn(heading, turn), distance) is ({ } point, var walked) && walked >= distance - 1e-3f &&
                    allowed?.Invoke(point) != false) return point;
        return null;
    }

    // Away from the place first, past it never.
    private static readonly float[] Onward = [0, 30, -30, 60, -60, 90, -90];

    /// <summary>
    /// Free ground farther away from a place, when the way back ended too close to it. A route can only keep as much
    /// distance to the place as the character has when it starts.
    /// </summary>
    /// <param name="end">Where the way back ends.</param>
    /// <param name="distance">How far from the place it should get.</param>
    public static Vector3? Farther(PointLocator locator, BodyQueries? body, Vector3 place, Vector3 end, float distance, Func<Vector3, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(locator);
        var away = new Vector2(end.X - place.X, end.Z - place.Z);
        var have = away.Length();
        if (have < 0.1f || distance - have < 1) return null;
        (Vector3 Point, float Away)? best = null;
        foreach (var turn in Onward)
        {
            var (point, _) = Walk(locator, body, end, Turn(away / have, turn), distance - have);
            var reached = WalkedTrail.Horizontal(point, place);
            if (reached >= have + 1 && reached > (best?.Away ?? 0) + 0.5f && allowed?.Invoke(point) != false) best = (point, reached);
        }
        return best?.Point;
    }

    private const float LongestOut = 10;
    private const float Blind = 3;

    /// <summary>
    /// Another way out of a place where walking back and planning around it did not help. Every try takes another direction.
    /// </summary>
    /// <param name="heading">Horizontal direction it was trying to go. That one comes last.</param>
    /// <param name="tried">How often it left like this before.</param>
    /// <returns>Where to go, and whether the way there is free as far as the plugin can see. If not, a jump can help.</returns>
    public static (Vector3 Point, bool Free)? Out(PointLocator locator, BodyQueries? body, Vector3 from, Vector2 heading, int tried,
        Func<Vector3, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(locator);
        heading = heading.LengthSquared() < 1e-6f ? Vector2.UnitX : Vector2.Normalize(heading);
        var free = new List<(Vector3 Point, float Length)>();
        var blind = new List<Vector3>();
        var onMesh = locator.Locate(from, 0.5f) != PolyRef.None;
        for (var i = 0; i < 12; i++)
        {
            // 180, 150, 210, 120, 240 and so on.
            var turn = 180 + (i % 2 == 0 ? 1 : -1) * (i + 1) / 2 * 30;
            var direction = Turn(heading, turn);
            var (point, walked) = Walk(locator, body, from, direction, LongestOut);
            if (walked >= Enough)
            {
                if (allowed?.Invoke(point) != false) free.Add((point, walked));
                continue;
            }
            // Something is right there. A jump may help over what the mesh does not know, but not over a wall that it does.
            if (onMesh && Walk(locator, null, from, direction, Blind).Walked < Blind - 1e-3f) continue;
            var over = from + direction * Blind;
            var poly = locator.Locate(over, 1);
            if (poly == PolyRef.None) continue;
            over.Y = locator.HeightAt(poly, over.X, over.Z);
            if (allowed?.Invoke(over) != false) blind.Add(over);
        }
        // The longest ones first. The order stays the same for every try from the same place.
        var all = free.OrderByDescending(f => MathF.Round(f.Length / 3)).Select(f => (f.Point, true)).Concat(blind.Select(p => (p, false))).ToArray();
        return all.Length == 0 ? null : all[tried % all.Length];
    }

    private static Vector3 Turn(Vector2 heading, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(heading.X * cos - heading.Y * sin, 0, heading.X * sin + heading.Y * cos);
    }

    private static (Vector3 End, float Walked) Walk(PointLocator locator, BodyQueries? body, Vector3 from, Vector3 direction, float distance)
    {
        var (at, got) = (from, 0f);
        for (var walked = Step; walked <= distance + 1e-3f; walked += Step)
        {
            var next = from + direction * walked;
            var poly = locator.Locate(next with { Y = at.Y }, 0.5f);
            if (poly == PolyRef.None) break;
            next.Y = locator.HeightAt(poly, next.X, next.Z);
            if (body?.SweepClear(at, next, -0.05f) == false) break;
            (at, got) = (next, walked);
        }
        return (at, got);
    }
}
