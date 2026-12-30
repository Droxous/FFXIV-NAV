using System.Numerics;

namespace MappingTheRealm.Runtime;

public enum WayOut
{
    /// <summary>The usual: walk back and plan around the place.</summary>
    None,
    /// <summary>Mount, fly past the place and land behind it.</summary>
    Fly,
    /// <summary>Leave in another direction than the one it came from.</summary>
    Walk
}

/// <summary>
/// Counts how often the character got stuck in one place, whoever asked for the moves. When walking back and planning
/// around it did not help a few times, it should leave in another way instead of trying the same again.
/// </summary>
public sealed class WaysOut
{
    /// <summary>From this time on, it leaves in another way.</summary>
    public const int Enough = 3;
    // After that it gives up the usual way once, so that whoever asked for the move can try something else.
    private const int Most = 9;
    private const float SamePlace = 5;
    private const float SameFloor = 4;
    private const int MostPlaces = 20;
    private static readonly TimeSpan Forgotten = TimeSpan.FromMinutes(10);

    private sealed class Place(uint zone, Vector3 position)
    {
        internal readonly uint Zone = zone;
        internal readonly Vector3 Position = position;
        internal int Times, Round, Flights, Walks;
        internal DateTime Last;
    }

    private readonly List<Place> places = [];
    private Place? latest;

    /// <summary>How often it left the latest place in this way before.</summary>
    public int Tried(WayOut way) => latest == null ? 0 : way == WayOut.Fly ? latest.Flights : latest.Walks;
    /// <summary>How often it got stuck in the latest place.</summary>
    public int Times => latest?.Times ?? 0;

    /// <summary>Records that the character is stuck, and tells how to get away.</summary>
    /// <param name="mayFly">Whether it can mount and fly here, and is allowed to.</param>
    public WayOut Stuck(uint zone, Vector3 position, bool mayFly, DateTime now)
    {
        places.RemoveAll(p => now - p.Last > Forgotten || p.Last > now);
        latest = places.Find(p => p.Zone == zone && MathF.Abs(p.Position.Y - position.Y) <= SameFloor &&
            WalkedTrail.Horizontal(p.Position, position) <= SamePlace);
        if (latest == null)
        {
            if (places.Count >= MostPlaces) places.Remove(places.MinBy(p => p.Last)!);
            places.Add(latest = new(zone, position));
        }
        latest.Last = now;
        latest.Times++;
        if (++latest.Round > Most)
        {
            latest.Round = Enough - 1;
            return WayOut.None;
        }
        if (latest.Round < Enough) return WayOut.None;
        // One flight in three tries, since it takes the longest and may not have found a place to land.
        if (mayFly && (latest.Round - Enough) % 3 == 0)
        {
            latest.Flights++;
            return WayOut.Fly;
        }
        // Without a flight, walking back farther gets one more try first.
        if (latest.Round == Enough) return WayOut.None;
        latest.Walks++;
        return WayOut.Walk;
    }

    public void Clear()
    {
        places.Clear();
        latest = null;
    }
}
