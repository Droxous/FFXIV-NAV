namespace MappingTheRealm.Runtime;

public enum TravelLeg { Teleport, Aethernet, ZoneExit, Warp, LocalWarp, Mount }

/// <summary>Measures how long each way of travelling really takes on this computer, loading screens included.</summary>
public sealed class TravelTimes : IDisposable
{
    private const int Version = 1;
    private const int Most = 15;
    /// <summary>With fewer measurements the usual time counts.</summary>
    public const int Enough = 3;
    // Longer than this it waited for something else.
    private const float Longest = 90;

    private sealed record Saved(int Version, Dictionary<string, float[]?>? Seconds);

    private readonly SavedFile<Saved> file;
    private readonly List<float>[] measured = [.. Enum.GetValues<TravelLeg>().Select(_ => new List<float>())];

    public TravelTimes(string? file, Action<Exception>? report = null)
    {
        this.file = new(file, report);
        this.file.Load(saved =>
        {
            if (saved.Version != Version) return;
            foreach (var (name, seconds) in saved.Seconds ?? [])
                if (Enum.TryParse<TravelLeg>(name, out var leg) && (int)leg < measured.Length && (int)leg >= 0)
                    measured[(int)leg].AddRange((seconds ?? []).Where(Valid).TakeLast(Most));
        }, () => measured.ToList().ForEach(m => m.Clear()));
    }

    public int Count(TravelLeg leg) => measured[(int)leg].Count;

    /// <returns>Whether it counts.</returns>
    public bool Observe(TravelLeg leg, float seconds)
    {
        if (!Valid(seconds)) return false;
        var list = measured[(int)leg];
        list.Add(seconds);
        if (list.Count > Most) list.RemoveAt(0);
        file.Save(new(Version, measured.Select((m, i) => (Leg: (TravelLeg)i, Seconds: m.ToArray())).ToDictionary(x => x.Leg.ToString(), x => (float[]?)x.Seconds)));
        return true;
    }

    /// <summary>The middle one of the last measurements, or the usual time while there are too few.</summary>
    public float Seconds(TravelLeg leg, float usual)
    {
        var list = measured[(int)leg];
        if (list.Count < Enough) return usual;
        var sorted = list.Order().ToArray();
        // One odd evening must not make it avoid teleports for good.
        return Math.Clamp(sorted[sorted.Length / 2], usual / 2, usual * 4);
    }

    private static bool Valid(float seconds) => seconds is > 0.1f and <= Longest;

    public void Dispose() => file.Dispose();
}
