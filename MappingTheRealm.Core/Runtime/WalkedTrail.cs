using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// The path the character really walked, so it can be walked back.
/// It ends at anything that cannot be walked back: a jump, a drop, a teleport or a stretch not on foot.
/// </summary>
public sealed class WalkedTrail
{
    private const float Spacing = 0.25f;
    private const float LoopDistance = 0.4f;
    private const float StepHeight = 0.5f;
    private const float TopSpeed = 40f;
    private const int Capacity = 160;

    private readonly List<Vector3> points = [];

    public IReadOnlyList<Vector3> Points => points;

    public void Clear() => points.Clear();

    /// <param name="walking">False while airborne, swimming, flying or being moved by the game.</param>
    public void Observe(Vector3 position, float elapsed, bool walking)
    {
        if (!walking)
        {
            Clear();
            return;
        }
        if (points.Count > 0)
        {
            var moved = Horizontal(points[^1], position);
            var climbed = MathF.Abs(position.Y - points[^1].Y);
            if (moved > MathF.Max(2, TopSpeed * elapsed) || climbed > StepHeight && climbed > 1.5f * moved)
                Clear();
            else if (moved < Spacing)
                return;
        }

        // Coming back to a place already walked removes the loop, so jittering does not fill the trail.
        for (var i = 0; i < points.Count - 2; i++)
            if (Horizontal(points[i], position) < LoopDistance && MathF.Abs(points[i].Y - position.Y) < StepHeight)
            {
                points.RemoveRange(i + 1, points.Count - i - 1);
                return;
            }

        points.Add(position);
        if (points.Count > Capacity) points.RemoveRange(0, Capacity / 4);
    }

    /// <summary>
    /// The points to walk, in order, to get <paramref name="distance"/> away from the position along the trail,
    /// or as far as the trail goes.
    /// </summary>
    public List<Vector3> Back(Vector3 position, float distance)
    {
        var back = new List<Vector3>();
        for (var i = points.Count - 1; i >= 0; i--)
        {
            back.Add(points[i]);
            if (Horizontal(points[i], position) >= distance) break;
        }
        return back;
    }

    internal static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}

/// <summary>Follows a trail back. Ends on its own when something is in the way there too.</summary>
public sealed class BackWalk(IReadOnlyList<Vector3> path)
{
    private const float Reached = 0.35f;
    private const float Fallen = 1.5f;

    private readonly StuckDetector blocked = new(0.75f, 0.3f);
    private int index;

    /// <summary>The next point to walk to, or null when the walk back is over.</summary>
    public Vector3? Next(Vector3 position, float elapsed)
    {
        while (index < path.Count)
        {
            var distance = WalkedTrail.Horizontal(position, path[index]);
            if (distance > Reached && (index + 1 == path.Count || WalkedTrail.Horizontal(position, path[index + 1]) > distance))
                break;
            index++;
        }
        if (index == path.Count || MathF.Abs(position.Y - path[index].Y) > Fallen) return null;

        var remaining = WalkedTrail.Horizontal(position, path[index]);
        for (var i = index + 1; i < path.Count; i++) remaining += WalkedTrail.Horizontal(path[i - 1], path[i]);
        return blocked.Observe(remaining, elapsed) ? null : path[index];
    }
}
