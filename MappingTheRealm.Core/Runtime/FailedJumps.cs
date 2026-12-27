using System.Numerics;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Runtime;

/// <summary>A jump or drop that failed.</summary>
/// <param name="Failures">How often it failed.</param>
/// <param name="Row">How often it failed since a jump at the same place worked.</param>
public sealed record FailedJump(uint Zone, Vector3 Takeoff, Vector3 Landing, int Failures, int Row, DateTime Last);

/// <summary>Jumps to leave out of a route, matched by position. Their ids change when a map is built again.</summary>
public sealed class AvoidedJumps
{
    internal const float Same = 0.5f;
    private const float Height = 1.5f;
    public static readonly AvoidedJumps None = new([]);
    private readonly (Vector3 Takeoff, Vector3 Landing, float Radius)[] areas;

    internal AvoidedJumps((Vector3, Vector3, float)[] areas) => this.areas = areas;

    public bool Contains(Vector3 takeoff, Vector3 landing)
    {
        foreach (var (from, to, radius) in areas)
            if (Matches(from, to, takeoff, landing, radius)) return true;
        return false;
    }

    /// <summary>Whether any of the jumps lands at a place.</summary>
    public bool LandsAt(Vector3 landing)
    {
        foreach (var (_, to, radius) in areas)
            if (Close(to, landing, radius)) return true;
        return false;
    }

    /// <summary>Adds the ids that these jumps have in a world.</summary>
    public void AddIds(HashSet<(int Tile, int Index)> ids, NavWorld world)
    {
        if (areas.Length == 0) return;
        for (var t = 0; t < world.Tiles.Count; t++)
        {
            var tile = world.Tiles[t];
            var transfers = tile.Transfers;
            if (transfers.Count == 0 || !Array.Exists(areas, a => a.Takeoff.X >= tile.BoundsMin.X - a.Radius - 1 &&
                a.Takeoff.X <= tile.BoundsMax.X + a.Radius + 1 && a.Takeoff.Z >= tile.BoundsMin.Z - a.Radius - 1 &&
                a.Takeoff.Z <= tile.BoundsMax.Z + a.Radius + 1)) continue;
            for (var i = 0; i < transfers.Count; i++)
                if (transfers.Kind[i] != TransferKind.Link && Contains(transfers.Takeoff[i], transfers.Landing[i])) ids.Add((t, i));
        }
    }

    internal bool SameAs(AvoidedJumps other) => areas.AsSpan().SequenceEqual(other.areas);

    internal static bool Matches(Vector3 takeoff, Vector3 landing, Vector3 otherTakeoff, Vector3 otherLanding, float radius)
    {
        if (!Close(takeoff, otherTakeoff, radius) || !Close(landing, otherLanding, radius)) return false;
        // The way back over a small gap is another jump.
        var (way, other) = (landing - takeoff, otherLanding - otherTakeoff);
        return way.X * other.X + way.Z * other.Z >= 0;
    }

    private static bool Close(Vector3 a, Vector3 b, float radius) =>
        MathF.Abs(a.Y - b.Y) <= Height && WalkedTrail.Horizontal(a, b) <= radius;
}

/// <summary>What to avoid in the first try for a route, and in the next ones when there is no other way.</summary>
/// <param name="Wide">Also the jumps around those that failed more than once, since what is in their way is often long.</param>
/// <param name="Exact">Only the jumps that failed.</param>
/// <param name="Paused">Only those that failed too often to repeat them right now.</param>
public sealed record AvoidedJumpLevels(AvoidedJumps Wide, AvoidedJumps Exact, AvoidedJumps Paused)
{
    public static readonly AvoidedJumpLevels None = new(AvoidedJumps.None, AvoidedJumps.None, AvoidedJumps.None);

    public bool HasExact => !Exact.SameAs(Wide);
    public bool HasLastResort => !Paused.SameAs(Exact);
}

/// <summary>Remembers jumps and drops that failed.</summary>
public sealed class FailedJumps
{
    private const float Near = 1.5f;
    private const float Around = 3f;
    private const int MostPerZone = 100;
    /// <summary>After this many failures in a row it is not even used as the last resort for a while.</summary>
    public const int PauseAfter = 6;
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    private readonly List<FailedJump> jumps = [];

    public int Count => jumps.Count;
    public int CountIn(uint zone) => jumps.Count(j => j.Zone == zone);

    public void Failed(uint zone, Vector3 takeoff, Vector3 landing, DateTime now)
    {
        Expire(now);
        var at = Find(zone, takeoff, landing);
        if (at >= 0)
        {
            jumps[at] = jumps[at] with { Failures = jumps[at].Failures + 1, Row = jumps[at].Row + 1, Last = now };
            return;
        }
        jumps.Add(new(zone, takeoff, landing, 1, 1, now));
        if (CountIn(zone) > MostPerZone) jumps.Remove(jumps.Where(j => j.Zone == zone).MinBy(j => j.Last)!);
    }

    /// <summary>Forgets a jump that worked.</summary>
    /// <returns>Whether that changed anything.</returns>
    public bool Worked(uint zone, Vector3 takeoff, Vector3 landing)
    {
        var at = Find(zone, takeoff, landing);
        if (at >= 0) jumps.RemoveAt(at);
        var changed = at >= 0;
        for (var i = 0; i < jumps.Count; i++)
            if (jumps[i] is { Row: > 0 } jump && jump.Zone == zone &&
                AvoidedJumps.Matches(jump.Takeoff, jump.Landing, takeoff, landing, Around))
                (jumps[i], changed) = (jump with { Row = 0 }, true);
        return changed;
    }

    public AvoidedJumpLevels Avoided(uint zone, DateTime now)
    {
        Expire(now);
        var here = jumps.FindAll(j => j.Zone == zone);
        if (here.Count == 0) return AvoidedJumpLevels.None;
        List<(Vector3, Vector3, float)> wide = [], exact = [], paused = [];
        foreach (var jump in here)
        {
            var group = here.FindAll(j => AvoidedJumps.Matches(jump.Takeoff, jump.Landing, j.Takeoff, j.Landing, Around));
            wide.Add((jump.Takeoff, jump.Landing, group.Sum(j => j.Failures) switch { 1 => AvoidedJumps.Same, 2 => Near, _ => Around }));
            exact.Add((jump.Takeoff, jump.Landing, AvoidedJumps.Same));
            if (group.Sum(j => j.Row) >= PauseAfter && now - group.Max(j => j.Last) < Pause)
                paused.Add((jump.Takeoff, jump.Landing, Around));
        }
        return new(new([.. wide]), new([.. exact]), paused.Count > 0 ? new([.. paused]) : AvoidedJumps.None);
    }

    public void Clear(uint? zone = null) => jumps.RemoveAll(j => zone == null || j.Zone == zone);

    /// <summary>Whether the character got over, and not back to the side it came from.</summary>
    public static bool Reached(Vector3 takeoff, Vector3 landing, Vector3 position)
    {
        // On another floor the height tells it, also when it came down short of the landing point.
        if (MathF.Abs(takeoff.Y - landing.Y) > 1)
            return MathF.Abs(position.Y - landing.Y) < MathF.Abs(position.Y - takeoff.Y);
        var way = new Vector2(landing.X - takeoff.X, landing.Z - takeoff.Z);
        return way.LengthSquared() < 0.25f ||
            Vector2.Dot(new(position.X - takeoff.X, position.Z - takeoff.Z), way) >= way.LengthSquared() / 2;
    }

    internal FailedJump[] Save(DateTime now)
    {
        Expire(now);
        return [.. jumps];
    }

    internal void Load(IEnumerable<FailedJump> saved, DateTime now)
    {
        jumps.Clear();
        foreach (var jump in saved)
            jumps.Add(jump with { Failures = Math.Max(1, jump.Failures), Row = Math.Max(0, jump.Row), Last = TroubleMemory.NotLater(jump.Last, now) });
        Expire(now);
    }

    private int Find(uint zone, Vector3 takeoff, Vector3 landing) => jumps.FindIndex(j => j.Zone == zone &&
        AvoidedJumps.Matches(j.Takeoff, j.Landing, takeoff, landing, AvoidedJumps.Same));

    private void Expire(DateTime now) => jumps.RemoveAll(j => now - j.Last > TroubleMemory.Lifetime(j.Failures));
}
