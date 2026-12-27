using System.Numerics;
using System.Runtime.CompilerServices;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Runtime;

/// <summary>A jump or drop that the character made before.</summary>
public sealed record WorkedJump(uint Zone, Vector3 Takeoff, Vector3 Landing, int Times, DateTime Last);

/// <summary>The jumps of a zone that worked before, matched by position. Their ids change when a map is built again.</summary>
public sealed class ProvenJumps
{
    public static readonly ProvenJumps None = new([]);
    private readonly AvoidedJumps places;
    private readonly ConditionalWeakTable<NavWorld, HashSet<(int Tile, int Index)>> known = new();

    internal ProvenJumps((Vector3, Vector3, float)[] places) => this.places = new(places);

    /// <summary>The ids that these jumps have in a world.</summary>
    public IReadOnlySet<(int Tile, int Index)> Ids(NavWorld world) => known.GetValue(world, key =>
    {
        var ids = new HashSet<(int, int)>();
        places.AddIds(ids, key);
        return ids;
    });
}

/// <summary>Remembers jumps and drops that worked, so that routes prefer them over ones it has never tried.</summary>
public sealed class WorkedJumps
{
    private const int MostPerZone = 300;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);

    private readonly List<WorkedJump> jumps = [];

    public int Count => jumps.Count;

    /// <returns>Whether it is a new one.</returns>
    public bool Worked(uint zone, Vector3 takeoff, Vector3 landing, DateTime now)
    {
        var at = Find(zone, takeoff, landing);
        if (at >= 0)
        {
            jumps[at] = jumps[at] with { Times = jumps[at].Times + 1, Last = now };
            return false;
        }
        jumps.Add(new(zone, takeoff, landing, 1, now));
        if (jumps.Count(j => j.Zone == zone) > MostPerZone) jumps.Remove(jumps.Where(j => j.Zone == zone).MinBy(j => j.Last)!);
        return true;
    }

    /// <summary>A jump that failed has to prove itself again.</summary>
    public bool Failed(uint zone, Vector3 takeoff, Vector3 landing)
    {
        var at = Find(zone, takeoff, landing);
        if (at >= 0) jumps.RemoveAt(at);
        return at >= 0;
    }

    public ProvenJumps In(uint zone, DateTime now)
    {
        Expire(now);
        var here = jumps.Where(j => j.Zone == zone).Select(j => (j.Takeoff, j.Landing, AvoidedJumps.Same)).ToArray();
        return here.Length == 0 ? ProvenJumps.None : new(here);
    }

    public void Clear() => jumps.Clear();

    internal WorkedJump[] Save(DateTime now)
    {
        Expire(now);
        return [.. jumps];
    }

    internal void Load(IEnumerable<WorkedJump> saved, DateTime now)
    {
        jumps.Clear();
        jumps.AddRange(saved.Select(j => j with { Times = Math.Max(1, j.Times), Last = TroubleMemory.NotLater(j.Last, now) }));
        Expire(now);
    }

    private int Find(uint zone, Vector3 takeoff, Vector3 landing) => jumps.FindIndex(j => j.Zone == zone &&
        AvoidedJumps.Matches(j.Takeoff, j.Landing, takeoff, landing, AvoidedJumps.Same));

    private void Expire(DateTime now) => jumps.RemoveAll(j => now - j.Last > Lifetime);
}
