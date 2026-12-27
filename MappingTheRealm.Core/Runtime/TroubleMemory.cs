using System.Numerics;
using System.Text.Json;

namespace MappingTheRealm.Runtime;

/// <summary>Places where the character got stuck and jumps that failed, kept in a file across restarts.</summary>
public sealed class TroubleMemory : IDisposable
{
    private const int Version = 1;
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private sealed record Saved(int Version, StuckPlace?[]? Places, FailedJump?[]? Jumps);

    private readonly string? file;
    private readonly Action<Exception>? report;
    private Task writing = Task.CompletedTask;

    public StuckSpots Places { get; } = new();
    public FailedJumps Jumps { get; } = new();
    public int Count => Places.Count + Jumps.Count;
    public int CountIn(uint zone) => Places.CountIn(zone) + Jumps.CountIn(zone);

    /// <param name="report">Called for a file that cannot be read or written, possibly on another thread.</param>
    public TroubleMemory(string? file, DateTime now, Action<Exception>? report = null)
    {
        (this.file, this.report) = (file, report);
        try
        {
            if (file == null || !File.Exists(file) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), Json) is not
                { Version: Version } saved) return;
            Places.Load((saved.Places ?? []).OfType<StuckPlace>().Where(p => p.Centers is { Length: > 0 } centers && centers.All(Valid)), now);
            Jumps.Load((saved.Jumps ?? []).OfType<FailedJump>().Where(j => Valid(j.Takeoff) && Valid(j.Landing)), now);
        }
        catch (Exception e)
        {
            // Without it the character only has to find out again.
            Places.Clear();
            Jumps.Clear();
            report?.Invoke(e);
        }
    }

    public void Clear(uint? zone = null)
    {
        Places.Clear(zone);
        Jumps.Clear(zone);
    }

    /// <summary>Writes the file in the background, one write after the other.</summary>
    public void Save(DateTime now)
    {
        if (file == null) return;
        var saved = new Saved(Version, Places.Save(now), Jumps.Save(now));
        writing = writing.ContinueWith(_ => Write(saved), TaskScheduler.Default);
    }

    private void Write(Saved saved)
    {
        var temporary = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved, Json));
            File.Move(temporary, file!, true);
        }
        catch (Exception e)
        {
            report?.Invoke(e);
        }
    }

    public void Dispose() => writing.Wait(TimeSpan.FromSeconds(2));

    /// <summary>How long to remember something that happened this many times.</summary>
    internal static TimeSpan Lifetime(int times) => TimeSpan.FromDays(times switch { <= 1 => 1, 2 => 7, _ => 30 });

    // The clock may have been set back since.
    internal static DateTime NotLater(DateTime time, DateTime now) => time > now ? now : time;

    private static bool Valid(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
}
