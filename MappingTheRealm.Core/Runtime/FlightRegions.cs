namespace MappingTheRealm.Runtime;

/// <summary>
/// Parts of a flight map from which nothing leads out, such as the inside of a building. Once one is known, every other
/// search between inside and outside ends right away instead of looking everywhere first.
/// </summary>
/// <remarks>Used by several searches at the same time.</remarks>
public sealed class FlightRegions
{
    private const int Most = 32;
    private const int MostNodes = 4_000_000;
    private readonly Lock gate = new();
    private volatile HashSet<ulong>[] regions = [];

    public int Count => regions.Length;

    /// <summary>Whether two nodes are connected, or null when that is not known yet.</summary>
    /// <param name="region">The region that has only one of them.</param>
    public bool? Connected(ulong a, ulong b, out HashSet<ulong>? region)
    {
        region = null;
        foreach (var known in regions)
        {
            var (hasA, hasB) = (known.Contains(a), known.Contains(b));
            if (hasA && hasB) return true;
            if (!hasA && !hasB) continue;
            region = known;
            return false;
        }
        return null;
    }

    /// <summary>Adds everything that is connected with each other. It must be complete, and must not change any more.</summary>
    public void Add(HashSet<ulong> region)
    {
        ArgumentNullException.ThrowIfNull(region);
        if (region.Count == 0) return;
        lock (gate)
        {
            if (regions.Any(r => r.Contains(region.First()))) return;
            HashSet<ulong>[] all = [region, .. regions.Take(Most - 1)];
            // The newest ones are used next.
            var nodes = 0;
            regions = [.. all.TakeWhile((r, i) => (nodes += r.Count) <= MostNodes || i == 0)];
        }
    }
}
