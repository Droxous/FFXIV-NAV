using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>Places where the character got stuck and jumps that failed, kept in a file across restarts.</summary>
public sealed class TroubleMemory : IDisposable
{
    private const int Version = 1;
    private sealed record Saved(int Version, StuckPlace?[]? Places, FailedJump?[]? Jumps, WorkedJump?[]? Worked = null, KnownPlace[]? Passable = null);

    private readonly SavedFile<Saved> file;

    public StuckSpots Places { get; } = new();
    public FailedJumps Jumps { get; } = new();
    /// <summary>Not trouble, so it is not counted or cleared with the rest.</summary>
    public WorkedJumps Worked { get; } = new();
    public int Count => Places.Count + Jumps.Count;
    public int CountIn(uint zone) => Places.CountIn(zone) + Jumps.CountIn(zone);

    /// <param name="report">Called for a file that cannot be read or written, possibly on another thread.</param>
    /// <param name="known">Places that come with the plugin.</param>
    public TroubleMemory(string? file, DateTime now, Action<Exception>? report = null, IReadOnlyList<KnownPlace>? known = null)
    {
        KnownPlace[] passable = [];
        this.file = new(file, report);
        // Without it the character only has to find out again.
        this.file.Load(saved =>
        {
            if (saved.Version != Version) return;
            Places.Load((saved.Places ?? []).OfType<StuckPlace>().Where(p => p.Centers is { Length: > 0 } centers && centers.All(Valid) && p.Outline?.All(Valid) != false), now);
            Jumps.Load((saved.Jumps ?? []).OfType<FailedJump>().Where(j => Valid(j.Takeoff) && Valid(j.Landing)), now);
            passable = saved.Passable ?? [];
            Worked.Load((saved.Worked ?? []).OfType<WorkedJump>().Where(j => Valid(j.Takeoff) && Valid(j.Landing)), now);
        }, () =>
        {
            Clear();
            Worked.Clear();
        });
        Places.AddKnown(known ?? [], passable);
    }

    public void Clear(uint? zone = null)
    {
        Places.Clear(zone);
        Jumps.Clear(zone);
    }

    public void Save(DateTime now) => file.Save(new(Version, Places.Save(now), Jumps.Save(now), Worked.Save(now), [.. Places.Passable]));

    public void Dispose() => file.Dispose();

    /// <summary>How long to remember something that happened this many times.</summary>
    internal static TimeSpan Lifetime(int times) => TimeSpan.FromDays(times switch { <= 1 => 1, 2 => 7, _ => 30 });

    // The clock may have been set back since.
    internal static DateTime NotLater(DateTime time, DateTime now) => time > now ? now : time;

    internal static bool Valid(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
}
