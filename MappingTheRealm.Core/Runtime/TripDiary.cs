using System.Numerics;
using System.Text;

namespace MappingTheRealm.Runtime;

public enum TripEnd { Arrived, Stopped, Failed }

/// <summary>A trip that is over.</summary>
/// <param name="Name">Where it went.</param>
/// <param name="Restarts">How often it teleported to an aetheryte to start over.</param>
/// <param name="Why">Why it failed.</param>
public sealed record TripEntry(DateTime Start, float Seconds, string Name, TripEnd End, int Restarts = 0, string? Why = null)
{
    internal DateTime EndedAt => Start.AddSeconds(Seconds);
}

/// <summary>A place where it got stuck.</summary>
/// <param name="Seconds">How long until it got past or gave up.</param>
/// <param name="Planning">It was not stuck, but took long to plan a route.</param>
public sealed record StuckEntry(DateTime At, uint Zone, string ZoneName, Vector3 Position, float Seconds, int Times, bool Planning = false)
{
    internal bool IsOf(Problem p) => At == p.At && Zone == p.Context.Zone && Position == p.Context.Position && Planning == p.Planning;

    internal static StuckEntry From(Problem p, DateTime now) => new(p.At, p.Context.Zone, p.Context.ZoneName, p.Context.Position,
        p.End == null ? MathF.Max(0, (float)(now - p.At).TotalSeconds) : p.Lost, Math.Max(1, p.Troubles), p.Planning);
}

/// <summary>Remembers every trip and every place where it got stuck for some days, to look at after a long time away.</summary>
public sealed class TripDiary : IDisposable
{
    private const int Version = 1;
    private const int MostTrips = 1500;
    private const int MostStuck = 500;
    private const int LongestText = 200;
    private static readonly TimeSpan Kept = TimeSpan.FromDays(7);

    private sealed record Saved(int Version, TripEntry?[]? Trips, StuckEntry?[]? Stuck);

    private readonly SavedFile<Saved> file;
    private readonly Lock gate = new();
    private readonly List<TripEntry> trips = [];
    private readonly List<StuckEntry> stuck = [];

    public TripDiary(string? file, DateTime now, Action<Exception>? report = null)
    {
        this.file = new(file, report);
        this.file.Load(saved =>
        {
            if (saved.Version != Version) return;
            trips.AddRange((saved.Trips ?? []).OfType<TripEntry>().Where(t => t.Name != null && float.IsFinite(t.Seconds)));
            stuck.AddRange((saved.Stuck ?? []).OfType<StuckEntry>().Where(s => s.ZoneName != null && float.IsFinite(s.Seconds) && TroubleMemory.Valid(s.Position)));
            Trim(now);
        }, () =>
        {
            trips.Clear();
            stuck.Clear();
        });
    }

    /// <summary>Adds a trip. It can be called on any thread.</summary>
    public void Add(TripEntry trip, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(trip);
        lock (gate)
        {
            trips.Add(trip with { Name = Shorten(trip.Name), Why = trip.Why == null ? null : Shorten(trip.Why) });
            Save(now);
        }
    }

    /// <summary>Adds a problem that is over. When it went on after all, it replaces what was known about it.</summary>
    public void AddStuck(Problem problem, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(problem);
        lock (gate)
        {
            stuck.RemoveAll(s => s.IsOf(problem));
            stuck.Add(StuckEntry.From(problem, now));
            Save(now);
        }
    }

    /// <summary>What happened since a time.</summary>
    /// <param name="open">The problem that still goes on, if there is one.</param>
    public TripSummary Since(DateTime from, DateTime now, Problem? open = null)
    {
        lock (gate)
        {
            IEnumerable<StuckEntry> places = stuck;
            if (open is { End: null }) places = stuck.Where(s => !s.IsOf(open)).Append(StuckEntry.From(open, now));
            return TripSummary.Of([.. trips.Where(t => t.EndedAt >= from)], [.. places.Where(s => s.At >= from)], from);
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            trips.Clear();
            stuck.Clear();
            file.Save(new(Version, [], []));
        }
    }

    private static string Shorten(string text)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length <= LongestText ? text : text[..(LongestText - 3)] + "...";
    }

    private void Save(DateTime now)
    {
        Trim(now);
        file.Save(new(Version, [.. trips], [.. stuck]));
    }

    private void Trim(DateTime now)
    {
        trips.RemoveAll(t => now - t.Start > Kept);
        stuck.RemoveAll(s => now - s.At > Kept);
        if (trips.Count > MostTrips) trips.RemoveRange(0, trips.Count - MostTrips);
        if (stuck.Count > MostStuck) stuck.RemoveRange(0, stuck.Count - MostStuck);
    }

    public void Dispose() => file.Dispose();
}

/// <summary>A place where it got stuck once or several times.</summary>
/// <param name="Seconds">The time lost there altogether.</param>
public readonly record struct BadPlace(uint Zone, string ZoneName, Vector3 Position, int Times, float Seconds);

/// <summary>What happened in some hours.</summary>
/// <param name="Travelled">The time spent on trips, in seconds.</param>
/// <param name="Stuck">How often it got stuck or a jump failed.</param>
/// <param name="Lost">The time lost with that, in seconds.</param>
/// <param name="SlowPlans">How often planning a route took long.</param>
/// <param name="LastEnd">When the last trip ended.</param>
/// <param name="Worst">The places that cost the most time, the worst first.</param>
/// <param name="Failures">The trips that failed, the latest first.</param>
public sealed record TripSummary(DateTime From, int Trips, int Arrived, int Stopped, int Failed, float Travelled, int Restarts,
    int Stuck, float Lost, int SlowPlans, DateTime? LastEnd, BadPlace[] Worst, TripEntry[] Failures)
{
    public const int MostPlaces = 5;
    public const int MostFailures = 5;
    // Farther apart, or on another floor, it is another place.
    private const float SamePlace = 10;
    private const float SameFloor = 4;

    internal static TripSummary Of(TripEntry[] trips, StuckEntry[] stuck, DateTime from)
    {
        var real = Array.FindAll(stuck, s => !s.Planning);
        return new(from, trips.Length, trips.Count(t => t.End == TripEnd.Arrived), trips.Count(t => t.End == TripEnd.Stopped),
            trips.Count(t => t.End == TripEnd.Failed), trips.Sum(t => t.Seconds), trips.Sum(t => t.Restarts),
            real.Sum(s => s.Times), real.Sum(s => s.Seconds), stuck.Length - real.Length,
            trips.Length == 0 ? null : trips.Max(t => t.EndedAt), Places(real),
            [.. trips.Where(t => t.End == TripEnd.Failed).OrderByDescending(t => t.Start).Take(MostFailures)]);
    }

    private static BadPlace[] Places(StuckEntry[] stuck)
    {
        var places = new List<BadPlace>();
        foreach (var s in stuck)
        {
            var known = places.FindIndex(p => p.Zone == s.Zone && MathF.Abs(p.Position.Y - s.Position.Y) <= SameFloor &&
                WalkedTrail.Horizontal(p.Position, s.Position) <= SamePlace);
            if (known < 0) places.Add(new(s.Zone, s.ZoneName, s.Position, s.Times, s.Seconds));
            else places[known] = places[known] with { Times = places[known].Times + s.Times, Seconds = places[known].Seconds + s.Seconds };
        }
        return [.. places.OrderByDescending(p => p.Seconds).ThenByDescending(p => p.Times).Take(MostPlaces)];
    }

    /// <summary>The same as text, to send to someone.</summary>
    public string Text(DateTime now)
    {
        var text = new StringBuilder();
        text.AppendLine(FormattableString.Invariant($"Tireless Navigation summary, {From:yyyy-MM-dd HH:mm} to {now:yyyy-MM-dd HH:mm} UTC"));
        text.AppendLine(FormattableString.Invariant(
            $"Trips: {Trips}, arrived {Arrived}, failed {Failed}, stopped {Stopped}, {Time(Travelled)} on the way"));
        if (LastEnd is { } end) text.AppendLine(FormattableString.Invariant($"Last trip ended: {end:yyyy-MM-dd HH:mm} UTC"));
        text.AppendLine(FormattableString.Invariant(
            $"Stuck: {Stuck} times, {Time(Lost)} lost, started over from an aetheryte {Restarts} times, slow planning {SlowPlans} times"));
        foreach (var p in Worst)
            text.AppendLine(FormattableString.Invariant(
                $"Place: {p.ZoneName} ({p.Zone}) at ({p.Position.X:F1}, {p.Position.Y:F1}, {p.Position.Z:F1}), {p.Times} times, {Time(p.Seconds)}"));
        foreach (var t in Failures)
            text.AppendLine(FormattableString.Invariant($"Failed: {t.Start:MM-dd HH:mm} {t.Name}: {t.Why}"));
        return text.ToString();
    }

    /// <summary>For example "3 h 5 min", "25 min", "4 min 10 s" or "20 s".</summary>
    public static string Time(float seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 1e8f));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : time.TotalMinutes >= 10 ? $"{time.Minutes} min"
            : time.TotalMinutes >= 1 ? $"{time.Minutes} min {time.Seconds} s" : $"{time.Seconds} s";
    }
}
