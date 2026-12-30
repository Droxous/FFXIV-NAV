using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>An area around a place where the character got stuck.</summary>
public readonly record struct StuckCircle(Vector3 Center, float Radius);

/// <summary>A place where the character got stuck, as it is saved.</summary>
/// <param name="Level">How far back it went the last time, from 1.</param>
/// <param name="Times">How often it got stuck there.</param>
/// <param name="Outline">What it felt of the obstacle, when it went along it.</param>
public sealed record StuckPlace(uint Zone, Vector3[] Centers, int Level, int Times, DateTime Last, Vector3[]? Outline = null);

/// <summary>
/// Counts how often the character got stuck in each place, across moves. Every time at the same place it should
/// go back farther and pass with more room.
/// </summary>
public sealed class StuckSpots
{
    /// <summary>How far to go back the first time.</summary>
    public const float FirstBack = 4.5f;
    private static readonly (float Back, float Radius)[] Levels = [(FirstBack, 1.5f), (7f, 2.5f), (10f, 4f), (10f, 6f), (10f, 9f)];
    // From here on it only goes on while it finds other parts of the obstacle.
    private const int EnoughInOnePlace = 3;
    private const int MostInMove = 5;
    private const int MostCenters = 8;
    private const int MostOutline = 24;
    private const int MostTraces = 2;
    private const float OutlineRadius = 1.25f;
    private const float KnownPart = 1f;
    private const float ObstacleAhead = 0.5f;
    private const float SamePlace = 3f;
    private const float SameFloor = 3f;
    private const int MaxPerMove = 12;
    private const int MostPerZone = 40;
    /// <summary>After this long, getting stuck in the same place counts as a new problem there.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(10);

    // Getting through a place: from one side to the other, over the point where it did not go on.
    private const float Edge = 1.5f;
    private const float Middle = 0.5f;
    private const float Across = 2f;

    private sealed class Center(Vector3 position)
    {
        internal readonly Vector3 Position = position;
        internal Vector3? Entered;
        internal bool Touched, Stuck;
        internal void Leave() => (Entered, Touched, Stuck) = (null, false, false);
    }

    private sealed class Spot(uint zone)
    {
        internal readonly uint Zone = zone;
        internal readonly List<Center> Centers = [];
        internal readonly List<Vector3> Outline = [];
        internal int Count;
        internal int Times;
        // It came with the plugin, and nothing happened here since.
        internal bool Known;
        internal long Move = -1;
        internal int InMove;
        // On which hands there was no way along it on this move.
        internal int Closed;
        internal DateTime LastHit;
        internal (float Back, float Radius) Level => Levels[Math.Min(Count, Levels.Length) - 1];
    }

    private readonly List<Spot> spots = [];
    private long currentMove;
    private int triesThisMove;
    private Spot? latest;
    private uint walkedZone;

    /// <summary>Without the places that came with the plugin.</summary>
    public int Count => spots.Count(s => !s.Known);
    public int CountIn(uint zone) => spots.Count(s => s.Zone == zone && !s.Known);

    // Places that came with the plugin and turned out to be passable.
    private readonly HashSet<KnownPlace> passable = [];
    internal IReadOnlyCollection<KnownPlace> Passable => passable;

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
        var spot = spots.Find(s => s.Zone == zone && s.Centers.Exists(c => MathF.Abs(c.Position.Y - center.Y) <= SameFloor &&
            WalkedTrail.Horizontal(c.Position, center) <= MathF.Max(SamePlace, s.Level.Radius + 1.5f)));
        if (spot == null)
        {
            if (CountIn(zone) >= MostPerZone) spots.Remove(spots.Where(s => s.Zone == zone && !s.Known).MinBy(s => s.LastHit)!);
            spots.Add(spot = new(zone));
        }
        else if (now - spot.LastHit > Recent) spot.Count = 1;

        if (spot.Move != move) spot.InMove = spot.Closed = 0;
        var known = spot.Centers.Exists(c => WalkedTrail.Horizontal(c.Position, center) < KnownPart);
        var giveUp = ++triesThisMove > MaxPerMove || spot.InMove >= MostInMove ||
            spot.Count >= EnoughInOnePlace && spot.InMove > 0 && known;
        spot.InMove++;
        if (spot.Count < EnoughInOnePlace || !known) spot.Count++;
        spot.Times++;
        spot.Move = move;
        spot.LastHit = now;
        spot.Known = false;
        latest = spot;
        if (!spot.Centers.Exists(c => WalkedTrail.Horizontal(c.Position, center) < 0.5f))
        {
            spot.Centers.Add(new(center));
            if (spot.Centers.Count > MostCenters) spot.Centers.RemoveAt(0);
        }
        foreach (var c in spot.Centers) c.Stuck = true;
        return giveUp ? null : spot.Level.Back;
    }

    /// <summary>The areas to avoid in a zone.</summary>
    public StuckCircle[] Active(uint zone, DateTime now)
    {
        Expire(now);
        return [.. spots.Where(s => s.Zone == zone).SelectMany(Circles)];
    }

    /// <summary>Follows the character on foot, and forgets a place it gets straight through.</summary>
    /// <returns>Whether it forgot one.</returns>
    public bool Walked(uint zone, Vector3 position)
    {
        if (zone != walkedZone)
        {
            walkedZone = zone;
            foreach (var spot in spots)
                foreach (var center in spot.Centers) center.Leave();
        }
        var forgot = false;
        foreach (var spot in spots)
            if (spot.Zone == zone)
                forgot |= spot.Centers.RemoveAll(c =>
                {
                    if (!Through(c, position)) return false;
                    if (spot.Known) passable.Add(new(zone, c.Position));
                    return true;
                }) > 0;
        if (forgot) spots.RemoveAll(s => s.Centers.Count == 0);
        return forgot;
    }

    private static bool Through(Center center, Vector3 position)
    {
        var distance = WalkedTrail.Horizontal(center.Position, position);
        var sameFloor = MathF.Abs(center.Position.Y - position.Y) <= SameFloor;
        if (sameFloor && distance <= Edge)
        {
            center.Entered ??= position;
            center.Touched |= distance < Middle;
            return false;
        }
        var through = sameFloor && center is { Touched: true, Stuck: false, Entered: { } entered } &&
            WalkedTrail.Horizontal(entered, position) >= Across;
        center.Leave();
        return through;
    }

    public void Clear(uint? zone = null)
    {
        spots.RemoveAll(s => !s.Known && (zone == null || s.Zone == zone));
        if (latest != null && !spots.Contains(latest)) latest = null;
    }

    internal StuckPlace[] Save(DateTime now)
    {
        Expire(now);
        return [.. spots.Where(s => !s.Known).Select(s => new StuckPlace(s.Zone, [.. s.Centers.Select(c => c.Position)], Math.Min(s.Count, Levels.Length), s.Times, s.LastHit,
            s.Outline.Count == 0 ? null : [.. s.Outline]))];
    }

    internal void Load(IEnumerable<StuckPlace> places, DateTime now)
    {
        Clear();
        foreach (var place in places)
        {
            var spot = new Spot(place.Zone)
            {
                Count = Math.Clamp(place.Level, 1, Levels.Length),
                Times = Math.Max(1, place.Times),
                LastHit = TroubleMemory.NotLater(place.Last, now)
            };
            spot.Centers.AddRange(place.Centers.Take(MostCenters).Select(c => new Center(c)));
            spot.Outline.AddRange((place.Outline ?? []).Take(MostOutline));
            spots.Add(spot);
        }
        Expire(now);
    }

    /// <summary>Adds what is known of the outline of the place where it got stuck last, to pass it closely.</summary>
    /// <param name="side">The hand on which it felt its way along the place.</param>
    /// <param name="past">Whether that led past it.</param>
    public void Trace(IReadOnlyList<Vector3> outline, int side, bool past)
    {
        ArgumentNullException.ThrowIfNull(outline);
        if (latest is not { } spot) return;
        if (!past) spot.Closed |= side > 0 ? 2 : 1;
        foreach (var point in outline)
            if (spot.Outline.Count < MostOutline && !spot.Outline.Exists(p => MathF.Abs(p.Y - point.Y) <= SameFloor && WalkedTrail.Horizontal(p, point) < OutlineRadius))
                spot.Outline.Add(point);
    }

    /// <summary>
    /// On which hand to feel its way along the place where it got stuck last: the wanted one, or the other one after that led
    /// nowhere. Zero when it is time for something else.
    /// </summary>
    public int SideToTry(int wanted) => latest is not { InMove: <= MostTraces } spot ? 0 :
        (spot.Closed & (wanted > 0 ? 2 : 1)) == 0 ? wanted : (spot.Closed & (wanted > 0 ? 1 : 2)) == 0 ? -wanted : 0;

    /// <summary>Adds the places that come with the plugin, except where it knows more itself.</summary>
    internal void AddKnown(IEnumerable<KnownPlace> places, IEnumerable<KnownPlace> gotThrough)
    {
        passable.UnionWith(gotThrough);
        foreach (var place in places)
        {
            if (passable.Contains(place) || spots.Exists(s => s.Zone == place.Zone && s.Centers.Exists(c => Vector3.Distance(c.Position, place.Center) <= SamePlace))) continue;
            var spot = new Spot(place.Zone) { Count = 1, Known = true };
            spot.Centers.Add(new(place.Center));
            spots.Add(spot);
        }
    }

    private static StuckCircle[] Circles(Spot spot) => [.. spot.Centers.Select(c => new StuckCircle(c.Position, spot.Level.Radius)),
        .. spot.Outline.Select(p => new StuckCircle(p, OutlineRadius))];

    private void Expire(DateTime now) => spots.RemoveAll(s => !s.Known && now - s.LastHit > TroubleMemory.Lifetime(s.Times));
}
