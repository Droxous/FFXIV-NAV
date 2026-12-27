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
    // How far to go back, and how far the obstacle may go on beyond the places where the character touched it.
    private static readonly (float Back, float More)[] Levels = [(7f, 6f), (13f, 14f), (19f, 30f), (25f, 60f), (25f, 100f)];
    private const int MostTries = 8;
    private const float ObstacleAhead = 0.5f;
    private const float AtGoal = 3f;
    private const float Smallest = 1.5f;
    private const float Width = 5f;
    private const float SameObstacle = 7f;
    // Closer ones do not tell in which direction the obstacle goes.
    private const float FarEnough = 3f;
    // The character slides along a wall with more slant than this (the sine of 40 degrees), so it is a corner or a pocket.
    private const float MostSlant = 0.64f;
    private const float Bent = 1.5f;

    private readonly List<Vector3> touched = [];
    private long move = -1;
    private int tries;
    private int level;
    private Vector3 across;

    // The first time could also be a wide turn. After that there is something that the map does not know.
    private readonly StuckDetector first = new(4f), again = new(2f, 3f);

    /// <summary>Whether it is stuck, which it notices sooner after the first time in a move.</summary>
    /// <param name="remaining">Distance left along the route.</param>
    public bool Stuck(float remaining, float elapsed, long move)
    {
        var (one, other) = (first.Observe(remaining, elapsed), again.Observe(remaining, elapsed));
        // Close to the end there is not enough way left to tell.
        return one || other && remaining > 2 * AtGoal && move == this.move && tries > 0;
    }

    /// <summary>For a new route, or while it does not fly on its own.</summary>
    public void NewRoute()
    {
        first.Reset();
        again.Reset();
    }

    /// <summary>Records being stuck.</summary>
    /// <param name="heading">Direction in which it tried to go.</param>
    /// <returns>How far to go back, or null when this move should give up.</returns>
    public float? Hit(Vector3 position, Vector3 heading, long move)
    {
        if (move != this.move) (this.move, tries, level) = (move, 0, 0);
        heading.Y = 0;
        var known = heading.LengthSquared() > 1e-6f;
        if (known) heading = Vector3.Normalize(heading);
        var place = known ? position + heading * ObstacleAhead : position;
        if (level == 0 || Obstacle(1) is var wall && wall.Distance(place) > wall.Radius + SameObstacle)
        {
            touched.Clear();
            level = 0;
            across = known ? new(-heading.Z, 0, heading.X) : Vector3.UnitX;
        }
        touched.Add(place);
        level++;
        if (++tries > MostTries || level > Levels.Length)
        {
            level = 0;
            return null;
        }
        var (back, more) = Levels[level - 1];
        return Obstacle(1).Radius > Width + Bent ? MathF.Max(back, MathF.Min(more, 40) + 1) : back;
    }

    /// <summary>The obstacle that a route to the goal should go around, or null.</summary>
    public StuckWall? Area(Vector3 goal, long move)
    {
        if (move != this.move || level == 0) return null;
        foreach (var scale in (ReadOnlySpan<float>)[1, 0.5f, 0.25f, 0])
        {
            var wall = Obstacle(scale);
            var radius = MathF.Min(wall.Radius, wall.Distance(goal) - 1);
            if (radius >= (scale > 0 ? wall.Radius / 2 : Smallest)) return wall with { Radius = radius };
        }
        return null;
    }

    /// <summary>All the places where it was touched, and a part of what may come after them.</summary>
    private StuckWall Obstacle(float scale)
    {
        var (first, last) = (touched[0], touched[0]);
        foreach (var a in touched)
            foreach (var b in touched)
                if (WalkedTrail.Horizontal(a, b) > WalkedTrail.Horizontal(first, last)) (first, last) = (a, b);
        var length = WalkedTrail.Horizontal(first, last);
        var more = Levels[level - 1].More * scale;
        if (length < FarEnough) return new(first - across * more, first + across * more, Width);

        var direction = ((last - first) with { Y = 0 }) / length;
        var line = new StuckWall(first, last, Width);
        if (MathF.Abs(direction.X * across.Z - direction.Z * across.X) <= MostSlant && touched.TrueForAll(p => line.Distance(p) <= Bent))
            return new(first - direction * more, last + direction * more, Width);

        // More than one wall, so it goes around all of them with more room.
        var ahead = new Vector3(across.Z, 0, -across.X);
        var (left, right) = (touched.Min(p => Vector3.Dot(p, across)), touched.Max(p => Vector3.Dot(p, across)));
        var (near, far) = (touched.Min(p => Vector3.Dot(p, ahead)), touched.Max(p => Vector3.Dot(p, ahead)));
        var middle = ahead * ((near + far) / 2) + Vector3.UnitY * first.Y;
        return new(middle + across * (left - more / 2), middle + across * (right + more / 2), Width + (far - near) / 2 + MathF.Min(more, 40) / 2);
    }

    /// <summary>Close to the end, going back would only repeat the same landing.</summary>
    public static bool NearlyThere(Vector3 position, Vector3 end) => Vector3.Distance(position, end) <= AtGoal;

    /// <summary>The first point of a given path from which it stays out of the area where the character got stuck.</summary>
    public int JoinAfter(IReadOnlyList<Vector3> path, long move)
    {
        var join = 0;
        if (move != this.move || level == 0) return join;
        var wall = Obstacle(1);
        while (join < path.Count - 1 && wall.Distance(path[join], path[join + 1]) < wall.Radius) join++;
        return join;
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
