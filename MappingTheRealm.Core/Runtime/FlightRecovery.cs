using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>The way the character really flew or dived, so it can be flown back.</summary>
public sealed class FlownTrail
{
    private const float Spacing = 1f;
    private const float LoopDistance = 1.5f;
    private const float TopSpeed = 60f;
    private const int Capacity = 128;

    private readonly List<Vector3> points = [];

    public IReadOnlyList<Vector3> Points => points;

    public void Clear() => points.Clear();

    /// <param name="flying">False on the ground, at the surface of water and while being moved by the game.</param>
    public void Observe(Vector3 position, float elapsed, bool flying)
    {
        if (!flying)
        {
            Clear();
            return;
        }
        if (points.Count > 0)
        {
            var moved = Vector3.Distance(points[^1], position);
            if (moved > MathF.Max(5, TopSpeed * elapsed)) Clear();
            else if (moved < Spacing) return;
        }

        // Circling or sliding back and forth must not push the way to this place out of the trail.
        for (var i = 0; i < points.Count - 2; i++)
            if (Vector3.Distance(points[i], position) < LoopDistance)
            {
                points.RemoveRange(i + 1, points.Count - i - 1);
                return;
            }

        points.Add(position);
        if (points.Count > Capacity) points.RemoveRange(0, Capacity / 4);
    }

    /// <summary>The points to fly, in order, to get the given horizontal distance away along the trail, or as far as it goes.</summary>
    public List<Vector3> Back(Vector3 position, float distance)
    {
        var back = new List<Vector3>();
        for (var i = points.Count - 1; i >= 0; i--)
        {
            back.Add(points[i]);
            // All the way down a long climb would be too much.
            if (WalkedTrail.Horizontal(points[i], position) >= distance || Vector3.Distance(points[i], position) >= 1.5f * distance) break;
        }
        return back;
    }
}

/// <summary>Follows a way back through the air or under water. Ends on its own when something is in the way there too.</summary>
public sealed class FlyBack(IReadOnlyList<Vector3> path)
{
    private readonly StuckDetector blocked = new(0.75f, 0.3f);
    private int index;

    /// <param name="moved">Distance since the last frame.</param>
    /// <returns>The next point to fly to, or null when the way back is over.</returns>
    public Vector3? Next(Vector3 position, float elapsed, float moved)
    {
        var reached = MathF.Max(0.5f, FlightRules.PassRadius(moved));
        while (index < path.Count && Vector3.Distance(position, path[index]) <= reached) index++;
        if (index == path.Count) return null;

        var remaining = Vector3.Distance(position, path[index]);
        for (var i = index + 1; i < path.Count; i++) remaining += Vector3.Distance(path[i - 1], path[i]);
        return blocked.Observe(remaining, elapsed) ? null : path[index];
    }
}

/// <summary>
/// Decides what to do each time the character gets stuck in the air or under water during one move: how far to go back,
/// and which area to leave out of the next route. It starts over with every move.
/// </summary>
public sealed class FlightTrouble
{
    private static readonly (float Back, float Radius)[] Levels = [(7f, 6f), (13f, 12f), (25f, 24f), (41f, 40f)];
    private const int MostTries = 8;
    private const float ObstacleAhead = 0.5f;
    private const float AtGoal = 3f;
    private const float Smallest = 1.5f;

    private long move = -1;
    private int tries;
    private int level;
    private Vector3 place;

    /// <summary>Records being stuck.</summary>
    /// <param name="heading">Direction in which it tried to go.</param>
    /// <returns>How far to go back, or null when this move should give up.</returns>
    public float? Hit(Vector3 position, Vector3 heading, long move)
    {
        if (move != this.move) (this.move, tries, level) = (move, 0, 0);
        heading.Y = 0;
        var center = heading.LengthSquared() > 1e-6f ? position + Vector3.Normalize(heading) * ObstacleAhead : position;
        // The next try at a wide obstacle meets it farther to the side.
        var same = level > 0 && WalkedTrail.Horizontal(center, place) <= 2 * Levels[level - 1].Radius + 5;
        level = same ? level + 1 : 1;
        place = center;
        if (++tries > MostTries || level > Levels.Length)
        {
            level = 0;
            return null;
        }
        return Levels[level - 1].Back;
    }

    /// <summary>The area that a route to the goal should stay out of, over its whole height, or null.</summary>
    public StuckCircle? Area(Vector3 goal, long move)
    {
        if (move != this.move || level == 0) return null;
        var radius = MathF.Min(Levels[level - 1].Radius, WalkedTrail.Horizontal(goal, place) - 1);
        return radius >= Smallest ? new(place, radius) : null;
    }

    /// <summary>Close to the end, going back would only repeat the same landing.</summary>
    public static bool NearlyThere(Vector3 position, Vector3 end) => Vector3.Distance(position, end) <= AtGoal;

    /// <summary>The first point of a given path from which it stays out of the area where the character got stuck.</summary>
    public int JoinAfter(IReadOnlyList<Vector3> path, long move)
    {
        var join = 0;
        if (move != this.move || level == 0) return join;
        var radius = Levels[level - 1].Radius;
        while (join < path.Count - 1 && Distance(path[join], path[join + 1]) < radius) join++;
        return join;

        float Distance(Vector3 a, Vector3 b)
        {
            var (from, along) = (new Vector2(a.X, a.Z), new Vector2(b.X - a.X, b.Z - a.Z));
            var center = new Vector2(place.X, place.Z);
            var length = along.LengthSquared();
            var t = length < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(center - from, along) / length, 0, 1);
            return Vector2.Distance(center, from + along * t);
        }
    }

    /// <summary>Points to try when there is no way flown so far to go back on: away from the obstacle, to the sides, then up.</summary>
    public static Vector3[] WaysOut(Vector3 from, Vector3 heading, float distance)
    {
        heading.Y = 0;
        var away = heading.LengthSquared() > 1e-6f ? -Vector3.Normalize(heading) : Vector3.UnitX;
        var side = new Vector3(-away.Z, 0, away.X);
        Vector3[] directions = [away, Vector3.Normalize(away + side), Vector3.Normalize(away - side), side, -side,
            Vector3.Normalize(away + Vector3.UnitY), Vector3.UnitY];
        return [.. directions.Select(d => from + d * distance), .. directions.Select(d => from + d * (distance / 2))];
    }
}
