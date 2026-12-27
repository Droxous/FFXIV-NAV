using System.Numerics;
using MappingTheRealm.Geometry;

namespace MappingTheRealm.Ground;

/// <summary>The way from the end of the navmesh to a goal beside it, which no route covers.</summary>
public static class LastStretch
{
    private const float Step = 0.1f;
    private const float GoalHeight = 2;
    // What still counts as standing at the goal: the body covers this much, and heights of goals are often rough.
    private const float Near = 0.6f;
    private const float NearHeight = 2.5f;
    // A route counts as finished this far before its last point.
    private const float Reach = 0.25f;

    /// <summary>Whether there is floor all the way and nothing in the way.</summary>
    public static bool Walkable(BodyQueries body, Vector3 from, Vector3 goal)
    {
        var steps = Math.Max(1, (int)MathF.Ceiling(WalkedDistance(from, goal) / Step));
        var at = from;
        for (var i = 0; i <= steps; i++)
        {
            var next = Vector3.Lerp(from, goal, (float)i / steps) with { Y = at.Y };
            if (!body.HighestSupport(next, body.Parameters.StepHeight, out next.Y) || !body.SweepClear(at, next, -0.05f)) return false;
            at = next;
        }
        return MathF.Abs(at.Y - goal.Y) <= GoalHeight;
    }

    /// <summary>Whether the end of a route is too far from its goal to say that it got there.</summary>
    /// <param name="range">How close it was asked to get.</param>
    public static bool FallsShort(Vector3 position, Vector3 goal, float range) =>
        Vector3.Distance(position, goal) > range + Reach && (WalkedDistance(position, goal) > Near || MathF.Abs(position.Y - goal.Y) > NearHeight);

    private static float WalkedDistance(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}
