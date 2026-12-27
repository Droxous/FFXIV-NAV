using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <param name="Jump">The kind of jump that starts there, if any.</param>
/// <param name="Skipped">How many points before this one were left out.</param>
public sealed record PlannedPoint(Vector3 Position, string? Jump = null, int Skipped = 0);

/// <param name="Seconds">Time since the start of the problem, negative before it.</param>
public sealed record WalkedPoint(float Seconds, Vector3 Position);

/// <summary>Something that happened or was tried, and how many times in a row.</summary>
public sealed record ProblemStep(float Seconds, string What, int Times = 1);

/// <summary>What the character was doing when something went wrong.</summary>
public sealed record ProblemContext(uint Zone, string ZoneName, Vector3 Position, Vector3? Target, PlannedPoint[] Planned,
    string Mode, float Speed, string Version, string Settings);

/// <summary>A place where the character got stuck or a jump failed, with everything that was tried there.</summary>
/// <param name="Obstacle">What the loaded collision shows there.</param>
/// <param name="LastPlanned">The last route that was planned to get on, when there was one.</param>
/// <param name="End">How it ended, or null while it still goes on.</param>
public sealed record Problem(DateTime At, ProblemContext Context, float FramesPerSecond, string? Obstacle, WalkedPoint[] Walked,
    ProblemStep[] Steps, int Troubles, PlannedPoint[]? LastPlanned = null, string? End = null, DateTime? EndedAt = null);

/// <summary>
/// Always remembers the last minute of movement, and keeps a record of it when something goes wrong.
/// It only gets zones and positions, so a report has no names in it.
/// </summary>
public sealed class ProblemLog : IDisposable
{
    public const int Most = 50;
    private const int MostSteps = 40;
    private const int MostWalked = 480;
    private const int KeptWalked = 100;
    private const int MostPlanned = 60;
    private const float History = 60;
    private const float Interval = 0.25f;
    private const float SamePlace = 10;
    private const float Closer = 8;
    private const float Away = 15;
    private const float Teleport = 10;
    private const float Quiet = 60;
    private const float Idle = 10;
    private static readonly TimeSpan SameProblem = TimeSpan.FromMinutes(5);

    private sealed record Saved(int Version, Problem?[]? Problems);

    private readonly SavedFile<Saved> file;
    private readonly List<Problem> problems = [];
    private readonly Queue<(DateTime At, Vector3 Position)> history = new();
    // The one that still goes on is the last in the list.
    private readonly List<WalkedPoint> walked = [];
    private bool open;
    private uint zone;
    private Vector3? last;
    private float sinceSample, idle, frameSeconds;
    private int frames;
    private DateTime lastTrouble;

    public IReadOnlyList<Problem> Problems => problems;
    public bool Open => open;

    public ProblemLog(string? file, DateTime now, Action<Exception>? report = null)
    {
        this.file = new(file, report);
        this.file.Load(saved =>
        {
            if (saved.Version != 1) return;
            foreach (var problem in (saved.Problems ?? []).OfType<Problem>().Where(Valid).TakeLast(Most))
                problems.Add(problem.End != null ? problem : problem with { End = "the game or plugin was closed", EndedAt = TroubleMemory.NotLater(problem.At, now) });
        }, problems.Clear);
    }

    /// <summary>Follows the character, every frame.</summary>
    /// <param name="moving">Whether there is a route to follow.</param>
    public void Observe(uint territory, Vector3 position, bool moving, float seconds, DateTime now)
    {
        frames++;
        frameSeconds += seconds;
        if (frameSeconds > 5) (frames, frameSeconds) = (Math.Max(1, frames / 2), frameSeconds / 2);
        if (territory != zone)
        {
            zone = territory;
            history.Clear();
            last = null;
            if (open) Finish("left the zone", now);
        }
        idle = moving ? 0 : idle + seconds;
        if ((sinceSample += seconds) < Interval && last != null) return;
        sinceSample = 0;
        var jumped = last is { } before && Vector3.Distance(before, position) > Teleport + 40 * seconds;
        last = position;
        if (jumped) history.Clear();
        history.Enqueue((now, position));
        while (history.Peek().At < now.AddSeconds(-History)) history.Dequeue();

        if (!open) return;
        var problem = problems[^1];
        if (jumped) Finish("was moved away", now);
        else if (idle >= Idle) Finish(Stopped, now);
        else
        {
            if (walked.Count < MostWalked) walked.Add(new((float)(now - problem.At).TotalSeconds, position));
            if (GotPast(problem, position, now)) Finish("got past", now);
        }
    }

    private bool GotPast(Problem problem, Vector3 position, DateTime now)
    {
        var place = problem.Context.Position;
        if (problem.Context.Target is { } target &&
            WalkedTrail.Horizontal(position, target) <= WalkedTrail.Horizontal(place, target) - Closer) return true;
        return (now - lastTrouble).TotalSeconds > Quiet && WalkedTrail.Horizontal(position, place) > Away;
    }

    /// <summary>Records that something went wrong. At the same place it goes into the same record.</summary>
    /// <param name="what">What went wrong and what is done about it.</param>
    /// <param name="obstacle">Looks at what is in the way. Only called for a new record.</param>
    public void Trouble(ProblemContext context, string what, DateTime now, Func<string?>? obstacle = null)
    {
        lastTrouble = now;
        idle = 0;
        if (!Reopens(context, now))
        {
            if (open) Finish("got to another place", now);
            walked.Clear();
            foreach (var (at, position) in history)
                walked.Add(new((float)(at - now).TotalSeconds, position));
            walked.Add(new(0, context.Position));
            problems.Add(new(now, context with { Planned = Trim(context.Planned, MostPlanned) }, frameSeconds > 0 ? frames / frameSeconds : 0, obstacle?.Invoke(), [.. walked], [], 0));
            if (problems.Count > Most) problems.RemoveAt(0);
            open = true;
        }
        Update(problems[^1] with { Troubles = problems[^1].Troubles + 1 }, what, now);
    }

    private bool Reopens(ProblemContext context, DateTime now)
    {
        if (problems.Count == 0 || problems[^1] is not { } problem || problem.Context.Zone != context.Zone ||
            Vector3.Distance(problem.Context.Position, context.Position) > SamePlace) return false;
        if (open) return true;
        if (now - problem.EndedAt > SameProblem || problem.EndedAt == null) return false;
        Reopen();
        return true;
    }

    private void Reopen()
    {
        open = true;
        idle = 0;
        walked.Clear();
        walked.AddRange(problems[^1].Walked);
        problems[^1] = problems[^1] with { End = null, EndedAt = null };
    }

    /// <summary>The first points and the goal.</summary>
    internal static PlannedPoint[] Trim(PlannedPoint[] points, int most) => points.Length <= most ? points
        : [.. points[..(most - 1)], points[^1] with { Skipped = points[^1].Skipped + points.Length - most }];

    // Once it got past or arrived, the next route has nothing to do with it.
    private bool Continues(uint territory, Vector3 position, DateTime now) => open || problems.Count > 0 &&
        problems[^1] is { End: Stopped or GivenUp } && problems[^1].Context.Zone == territory && now - problems[^1].EndedAt < SameProblem &&
        Vector3.Distance(problems[^1].Context.Position, position) <= SamePlace;

    /// <summary>Adds what happened next to a problem that still goes on, or that ended right here a moment ago.</summary>
    public void Note(uint territory, Vector3 position, string what, DateTime now, PlannedPoint[]? planned = null)
    {
        if (!Continues(territory, position, now)) return;
        var problem = problems[^1];
        Update(planned == null ? problem : problem with { LastPlanned = planned }, what, now);
    }

    private const string NewRoute = "new route";
    private const string Stopped = "stopped";
    private const string GivenUp = "gave up";

    /// <summary>Adds the route that was planned after a problem. Of several in a row only the last one is kept.</summary>
    /// <param name="points">Gets the route, empty when none was found. Only called when it is needed.</param>
    public void Planned(uint territory, Vector3 position, Func<PlannedPoint[]> points, DateTime now)
    {
        if (!Continues(territory, position, now)) return;
        var planned = points();
        if (planned.Length == 0)
        {
            Note(territory, position, "no route found", now);
            return;
        }
        // It goes on after all.
        if (!open) Reopen();
        var problem = problems[^1];
        var (length, closest, jumps, from) = (0f, float.PositiveInfinity, 0, position);
        foreach (var point in planned)
        {
            length += Vector3.Distance(from, point.Position);
            closest = MathF.Min(closest, Distance(problem.Context.Position, from, point.Position));
            if (point.Jump != null) jumps++;
            from = point.Position;
        }
        var what = FormattableString.Invariant(
            $"{NewRoute} of {length:F0} yalms with {jumps} jumps, at its closest {closest:F1} yalms from the place");
        if (problem.Steps is [.. var before, var last] && last.What.StartsWith(NewRoute, StringComparison.Ordinal))
            problems[^1] = problem with { Steps = [.. before, last with { What = what }], LastPlanned = Trim(planned, MostPlanned) };
        else Note(territory, position, what, now, Trim(planned, MostPlanned));
    }

    private static float Distance(Vector3 point, Vector3 a, Vector3 b)
    {
        var leg = b - a;
        var t = leg.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(point - a, leg) / leg.LengthSquared(), 0, 1) : 0;
        return Vector3.Distance(point, a + t * leg);
    }

    private void Update(Problem problem, string what, DateTime now)
    {
        var steps = problem.Steps;
        if (steps is [.., var previous] && previous.What == what) steps = [.. steps[..^1], previous with { Times = previous.Times + 1 }];
        else
        {
            // The first ones tell how it began, the last ones how it went on.
            if (steps.Length >= MostSteps) steps = [.. steps[..(MostSteps / 2)], .. steps[(MostSteps / 2 + 1)..]];
            steps = [.. steps, new((float)(now - problem.At).TotalSeconds, what)];
        }
        problems[^1] = problem with { Steps = steps, Walked = [.. walked] };
        Save();
    }

    /// <summary>The character got where it was going.</summary>
    public void Arrived(DateTime now)
    {
        if (open) Finish("reached the goal", now);
    }

    /// <summary>The plugin does not try any longer.</summary>
    public void GaveUp(DateTime now)
    {
        if (open) Finish(GivenUp, now);
    }

    private void Finish(string end, DateTime now)
    {
        open = false;
        problems[^1] = problems[^1] with { Walked = [.. ProblemReport.Simplify([.. walked], KeptWalked)], End = end, EndedAt = now };
        Save();
    }

    public void Clear()
    {
        problems.Clear();
        open = false;
        Save();
    }

    private void Save() => file.Save(new(1, [.. problems]));

    public void Dispose()
    {
        if (open) Finish("the plugin was unloaded", DateTime.UtcNow);
        file.Dispose();
    }

    private static bool Valid(Problem p) => p is { Context: { ZoneName: not null, Planned: not null, Mode: not null, Version: not null, Settings: not null },
        Walked: not null, Steps: not null } && TroubleMemory.Valid(p.Context.Position) &&
        !p.Context.Planned.Contains(null) && !p.Walked.Contains(null) && !p.Steps.Contains(null) && p.LastPlanned?.Contains(null) != true;
}
