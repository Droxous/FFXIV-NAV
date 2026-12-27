using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>An area around a place where the character got stuck.</summary>
public readonly record struct StuckCircle(Vector3 Center, float Radius);

/// <summary>
/// Counts how often the character got stuck in each place, across moves. Every time at the same place it should
/// go back farther and pass with more room.
/// </summary>
public sealed class StuckSpots
{
    private static readonly (float Back, float Radius)[] Levels = [(4.5f, 1.5f), (7f, 2.5f), (10f, 4f)];
    private const float ObstacleAhead = 0.5f;
    private const float SamePlace = 3f;
    private const float SameFloor = 3f;
    private const int MaxPerMove = 12;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private sealed class Spot(uint zone)
    {
        internal readonly uint Zone = zone;
        internal readonly List<Vector3> Centers = [];
        internal int Count;
        internal long Move;
        internal DateTime LastHit;
        internal (float Back, float Radius) Level => Levels[Math.Min(Count, Levels.Length) - 1];
    }

    private readonly List<Spot> spots = [];
    private long currentMove;
    private int triesThisMove;
    private Spot? latest;

    /// <summary>The place where the character got stuck last.</summary>
    public StuckCircle[] Latest => latest == null ? [] : Circles(latest);

    /// <summary>Records the character being stuck.</summary>
    /// <param name="heading">Horizontal direction it was trying to go. The obstacle is on that side.</param>
    /// <param name="move">Identifies the move, so that a new one gets another try at a place where the last one gave up.</param>
    /// <returns>How far to go back, or null when this move should give up.</returns>
    public float? Hit(uint zone, Vector3 position, Vector2 heading, long move, DateTime now)
    {
        if (move != currentMove) (currentMove, triesThisMove) = (move, 0);
        Expire(now);

        var center = position;
        if (heading.LengthSquared() > 1e-6f)
        {
            heading = Vector2.Normalize(heading) * ObstacleAhead;
            center += new Vector3(heading.X, 0, heading.Y);
        }
        var spot = spots.Find(s => s.Zone == zone && s.Centers.Exists(c => MathF.Abs(c.Y - center.Y) <= SameFloor &&
            WalkedTrail.Horizontal(c, center) <= MathF.Max(SamePlace, s.Level.Radius + 1.5f)));
        if (spot == null) spots.Add(spot = new(zone));

        var giveUp = ++triesThisMove > MaxPerMove || spot.Count >= Levels.Length && spot.Move == move;
        spot.Count++;
        spot.Move = move;
        spot.LastHit = now;
        latest = spot;
        if (!spot.Centers.Exists(c => WalkedTrail.Horizontal(c, center) < 0.5f))
        {
            spot.Centers.Add(center);
            if (spot.Centers.Count > Levels.Length) spot.Centers.RemoveAt(0);
        }
        return giveUp ? null : spot.Level.Back;
    }

    /// <summary>The areas to avoid in a zone.</summary>
    public StuckCircle[] Active(uint zone, DateTime now)
    {
        Expire(now);
        return [.. spots.Where(s => s.Zone == zone).SelectMany(Circles)];
    }

    private static StuckCircle[] Circles(Spot spot) => [.. spot.Centers.Select(c => new StuckCircle(c, spot.Level.Radius))];

    private void Expire(DateTime now) => spots.RemoveAll(s => now - s.LastHit > Lifetime);
}
