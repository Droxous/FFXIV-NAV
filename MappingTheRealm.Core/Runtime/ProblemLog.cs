using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <param name="Jump">The kind of jump that starts there, if any.</param>
/// <param name="Skipped">How many points before this one were left out.</param>
public sealed record PlannedPoint(Vector3 Position, string? Jump = null, int Skipped = 0);

/// <param name="Seconds">Time since the start of the problem, negative before it.</param>
/// <param name="Skipped">How many points before this one were left out.</param>
public sealed record WalkedPoint(float Seconds, Vector3 Position, int Skipped = 0);

/// <summary>Something that happened or was tried, and how many times in a row.</summary>
public sealed record ProblemStep(float Seconds, string What, int Times = 1);

/// <summary>What the character was doing when something went wrong.</summary>
/// <param name="Speed">The highest speed in the last minute, filled in by the log.</param>
public sealed record ProblemContext(uint Zone, string ZoneName, Vector3 Position, Vector3? Target, PlannedPoint[] Planned,
    string Mode, string Version, string Settings, float Speed = 0);

/// <summary>A place where the character got stuck or a jump failed, with everything that was tried there.</summary>
/// <param name="Obstacle">What the loaded collision shows there.</param>
/// <param name="LastPlanned">The last route that was planned to get on, when there was one.</param>
/// <param name="End">How it ended, or null while it still goes on.</param>
/// <param name="Planning">It took long to plan a route, so the steps are the parts of planning.</param>
/// <param name="Nearby">The characters and objects close to the place, without names.</param>
/// <param name="Ground">The loaded collision around the place, see <see cref="Surroundings"/>.</param>
/// <param name="Lost">How many seconds it went on. When it started again after a while, the time between does not count.</param>
public sealed record Problem(DateTime At, ProblemContext Context, float FramesPerSecond, string? Obstacle, WalkedPoint[] Walked,
    ProblemStep[] Steps, int Troubles, PlannedPoint[]? LastPlanned = null, string? End = null, DateTime? EndedAt = null,
    bool Planning = false, string? Nearby = null, string? Ground = null, float Lost = 0);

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
    private const int MostGrounds = 20;
    private const float History = 60;
    private const float Interval = 0.25f;
    private const float SamePlace = 5;
    // Farther apart than this, a step says where it was.
    private const float SameSpot = 1.5f;
    private const float OtherGoal = 10;
    private const float SaveInterval = 10;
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
    private DateTime lastTrouble, lastSave, opened;
    private bool unsaved;
    // Where it went wrong the last time, and where it wanted to go then.
    private Vector3 place;
    private Vector3? target;

    public IReadOnlyList<Problem> Problems => problems;
    public bool Open => open;
    /// <summary>Those that still went on when the game or the plugin closed without saying so.</summary>
    public IReadOnlyList<Problem> Interrupted { get; private set; } = [];
    /// <summary>One is over. The same one can start again and end once more.</summary>
    public event Action<Problem>? Ended;

    public ProblemLog(string? file, DateTime now, Action<Exception>? report = null)
    {
        this.file = new(file, report);
        this.file.Load(saved =>
        {
            if (saved.Version != 1) return;
            foreach (var problem in (saved.Problems ?? []).OfType<Problem>().Where(Valid).TakeLast(Most))
            {
                if (problem.End != null)
                {
                    problems.Add(problem);
                    continue;
                }
                // The last thing it tried is the last that is known.
                var closed = problem with
                {
                    End = "the game or plugin was closed", EndedAt = TroubleMemory.NotLater(problem.At, now),
                    Lost = problem.Steps.Length == 0 ? 0 : MathF.Max(0, problem.Steps[^1].Seconds)
                };
                problems.Add(closed);
                Interrupted = [.. Interrupted, closed];
            }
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
        if (unsaved && Math.Abs((now - lastSave).TotalSeconds) >= SaveInterval) Write(now);
        if (jumped) history.Clear();
        history.Enqueue((now, position));
        while (history.Peek().At < now.AddSeconds(-History)) history.Dequeue();

        if (!open) return;
        var problem = problems[^1];
        if (jumped) Finish("was moved away", now);
        else if (idle >= Idle) Finish(Stopped, now);
        else
        {
            if (walked.Count >= MostWalked)
            {
                // Less detail, but the whole way.
                var shorter = ProblemReport.Simplify([.. walked], MostWalked / 2);
                walked.Clear();
                walked.AddRange(shorter);
            }
            walked.Add(new((float)(now - problem.At).TotalSeconds, position));
            if (GotPast(position, now)) Finish("got past", now);
        }
    }

    private bool GotPast(Vector3 position, DateTime now)
    {
        if (target is { } goal && WalkedTrail.Horizontal(position, goal) <= WalkedTrail.Horizontal(place, goal) - Closer) return true;
        return (now - lastTrouble).TotalSeconds > Quiet && WalkedTrail.Horizontal(position, place) > Away;
    }

    /// <summary>Records that something went wrong. At the same place it goes into the same record.</summary>
    /// <param name="what">What went wrong and what is done about it.</param>
    /// <param name="obstacle">Looks at what is in the way. Only called when the record does not have it yet.</param>
    public void Trouble(ProblemContext context, string what, DateTime now, Func<string?>? obstacle = null)
    {
        // A failed jump that ends in getting stuck is one problem.
        var again = open && now == lastTrouble;
        (lastTrouble, idle, place, target) = (now, 0, context.Position, context.Target);
        if (!Reopens(context, now))
        {
            if (open) Finish("got to another place", now);
            walked.Clear();
            foreach (var (at, position) in history)
                walked.Add(new((float)(at - now).TotalSeconds, position));
            walked.Add(new(0, context.Position));
            problems.Add(new(now, context with { Planned = Trim(context.Planned, MostPlanned), Speed = TopSpeed() },
                frameSeconds > 0 ? frames / frameSeconds : 0, null, [.. walked], [], 0));
            if (problems.Count > Most) problems.RemoveAt(LeastNeeded());
            (open, opened) = (true, now);
        }
        var problem = problems[^1];
        if (Vector3.Distance(problem.Context.Position, place) > SameSpot)
            what += FormattableString.Invariant($", at ({place.X:F1}, {place.Y:F1}, {place.Z:F1})");
        Update(problem with { Troubles = problem.Troubles + (again ? 0 : 1), Obstacle = problem.Obstacle ?? obstacle?.Invoke() }, what, now);
    }

    /// <summary>Whether the record of a place still needs what is around it. The one before at the same place may have it already.</summary>
    public bool NeedsGround(uint territory, Vector3 position) => open && problems[^1] is { Ground: null } last &&
        last.Context.Zone == territory && last.Context.Position == position && !problems.Any(p => p.Ground != null && SameArea(p, last));

    /// <summary>Adds what is around a place, which takes a moment to collect.</summary>
    public void Around(uint territory, Vector3 position, string? nearby, string? ground, DateTime now)
    {
        var index = problems.FindLastIndex(p => !p.Planning && p.Context.Zone == territory && p.Context.Position == position);
        if (index < 0) return;
        problems[index] = problems[index] with { Nearby = nearby, Ground = ground };
        if (problems.Count(p => p.Ground != null) > MostGrounds)
        {
            var oldest = problems.FindIndex(p => p.Ground != null);
            problems[oldest] = problems[oldest] with { Ground = null };
        }
        Save(now);
    }

    private float TopSpeed()
    {
        var top = 0f;
        (DateTime At, Vector3 Position)? before = null;
        foreach (var sample in history)
        {
            if (before is { } from && (sample.At - from.At).TotalSeconds is >= Interval / 2 and var seconds)
                top = MathF.Max(top, WalkedTrail.Horizontal(from.Position, sample.Position) / (float)seconds);
            before = sample;
        }
        return top;
    }

    private static bool SameArea(Problem a, Problem b) => a.Context.Zone == b.Context.Zone &&
        Vector3.Distance(a.Context.Position, b.Context.Position) <= SamePlace;

    /// <summary>The oldest record of the place that has the most, so one bad place does not push out the others.</summary>
    private int LeastNeeded()
    {
        var (least, most) = (0, 0);
        for (var i = 0; i < problems.Count - 1; i++)
        {
            var count = problems.Count(p => SameArea(p, problems[i]));
            if (count > most) (least, most) = (i, count);
        }
        return least;
    }

    private bool Reopens(ProblemContext context, DateTime now)
    {
        bool Here(Problem p) => p.Context.Zone == context.Zone && Vector3.Distance(p.Context.Position, context.Position) <= SamePlace;
        if (open && Here(problems[^1])) return true;
        // After it got to its goal, another goal is another trip.
        bool SameTrip(Problem p) => p.End != ReachedGoal ||
            p.Context.Target is { } old && context.Target is { } goal && Vector3.Distance(old, goal) <= SameSpot;
        var index = problems.FindLastIndex(p => !p.Planning && p.EndedAt is { } end && now - end <= SameProblem && Here(p) && SameTrip(p));
        if (index < 0) return false;
        if (open) Finish("got to another place", now);
        // The one that goes on is always the last.
        var problem = problems[index];
        problems.RemoveAt(index);
        problems.Add(problem);
        Reopen(now);
        return true;
    }

    private void Reopen(DateTime now)
    {
        (open, opened) = (true, now);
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
    private const string ReachedGoal = "reached the goal";

    /// <summary>Adds the route that was planned after a problem. Of several in a row only the last one is kept.</summary>
    /// <param name="points">Gets the route, empty when none was found. Only called when it is needed.</param>
    /// <param name="newMove">Whether someone asked for it, rather than the recovery.</param>
    public void Planned(uint territory, Vector3 position, Func<PlannedPoint[]> points, DateTime now, bool newMove = false)
    {
        if (!Continues(territory, position, now)) return;
        var planned = points();
        if (planned.Length == 0)
        {
            Note(territory, position, "no route found", now);
            return;
        }
        if (newMove && Goal is { } goal && Vector3.Distance(goal, planned[^1].Position) > OtherGoal)
        {
            if (open) Finish("got another goal", now);
            return;
        }
        // It goes on after all.
        if (!open)
        {
            (place, target) = (problems[^1].Context.Position, Goal);
            lastTrouble = now;
            Reopen(now);
        }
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

    private Vector3? Goal => open ? target : problems[^1].Context.Target;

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
        problems[^1] = problem with { Steps = steps, Walked = open ? [.. walked] : problem.Walked };
        Save(now);
    }

    /// <summary>From here on, planning a route is worth a record.</summary>
    public const float SlowPlanningSeconds = 15;
    private Problem? planning;

    /// <summary>Records that planning a route takes long. The character does not move meanwhile, so this has nothing to do with the rest.</summary>
    /// <param name="context">With the start as the position.</param>
    /// <param name="seconds">How long it has been planning.</param>
    /// <param name="what">Which part is running, and for how long.</param>
    public void SlowPlanning(ProblemContext context, float seconds, string what, DateTime now)
    {
        if (planning == null || !problems.Contains(planning))
        {
            var known = problems.FindLastIndex(p => p.Planning && now - p.EndedAt <= SameProblem && p.Context.Zone == context.Zone &&
                Vector3.Distance(p.Context.Position, context.Position) <= SamePlace &&
                (p.Context.Target is { } old && context.Target is { } goal ? Vector3.Distance(old, goal) <= SamePlace : p.Context.Target == context.Target));
            if (known >= 0)
            {
                planning = problems[known];
                Replace(planning with { Troubles = planning.Troubles + 1, End = null, EndedAt = null });
            }
            else
            {
                planning = new(now.AddSeconds(-seconds), context, frameSeconds > 0 ? frames / frameSeconds : 0, null, [], [], 1, Planning: true);
                // The problem that goes on, or that may go on again, stays the last one.
                var last = problems.Count > 0 && (open || !problems[^1].Planning && now - problems[^1].EndedAt < SameProblem);
                problems.Insert(problems.Count - (last ? 1 : 0), planning);
                if (problems.Count > Most) problems.RemoveAt(LeastNeeded());
            }
        }
        AddPlanningStep(what, now);
        Save(now);
    }

    /// <summary>Planning is over. Does nothing when it was fast.</summary>
    /// <param name="parts">What took how long.</param>
    public void PlanningEnded(string end, IEnumerable<string> parts, DateTime now)
    {
        if (planning == null) return;
        foreach (var part in parts) AddPlanningStep(part, now);
        var over = planning with { End = end, EndedAt = now, Lost = MathF.Max(0, (float)(now - planning.At).TotalSeconds) };
        Replace(over);
        planning = null;
        Save(now);
        Ended?.Invoke(over);
    }

    private void AddPlanningStep(string what, DateTime now)
    {
        var steps = planning!.Steps;
        if (steps.Length >= MostSteps) steps = [.. steps[..(MostSteps / 2)], .. steps[(MostSteps / 2 + 1)..]];
        Replace(planning with { Steps = [.. steps, new((float)(now - planning.At).TotalSeconds, what)] });
    }

    private void Replace(Problem changed)
    {
        var index = problems.IndexOf(planning!);
        if (index >= 0) problems[index] = changed;
        planning = changed;
    }

    /// <summary>The character got where it was going.</summary>
    public void Arrived(DateTime now)
    {
        if (open) Finish(ReachedGoal, now);
    }

    /// <summary>The plugin does not try any longer.</summary>
    public void GaveUp(DateTime now)
    {
        if (open) Finish(GivenUp, now);
    }

    private void Finish(string end, DateTime now)
    {
        open = false;
        problems[^1] = problems[^1] with { Walked = [.. ProblemReport.Simplify([.. walked], KeptWalked)], End = end, EndedAt = now,
            Lost = problems[^1].Lost + MathF.Max(0, (float)(now - opened).TotalSeconds) };
        Save(now);
        Ended?.Invoke(problems[^1]);
    }

    public void Clear()
    {
        problems.Clear();
        open = false;
        planning = null;
        Write(DateTime.UtcNow);
    }

    /// <summary>Writes the file now, or in a few seconds if it was just written.</summary>
    private void Save(DateTime now)
    {
        if (Math.Abs((now - lastSave).TotalSeconds) >= SaveInterval) Write(now);
        else unsaved = true;
    }

    private void Write(DateTime now)
    {
        (lastSave, unsaved) = (now, false);
        file.Save(new(1, [.. problems]));
    }

    public void Dispose()
    {
        if (open) Finish("the plugin was unloaded", DateTime.UtcNow);
        PlanningEnded("the plugin was unloaded", [], DateTime.UtcNow);
        if (unsaved) Write(DateTime.UtcNow);
        file.Dispose();
    }

    private static bool Valid(Problem p) => p is { Context: { ZoneName: not null, Planned: not null, Mode: not null, Version: not null, Settings: not null },
        Walked: not null, Steps: not null } && TroubleMemory.Valid(p.Context.Position) &&
        !p.Context.Planned.Contains(null) && !p.Walked.Contains(null) && !p.Steps.Contains(null) && p.LastPlanned?.Contains(null) != true;
}
