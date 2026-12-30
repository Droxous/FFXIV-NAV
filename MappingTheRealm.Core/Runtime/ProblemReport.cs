using System.Globalization;
using System.Numerics;
using System.Text;

namespace MappingTheRealm.Runtime;

/// <summary>Writes recorded problems as text to send to someone.</summary>
public static class ProblemReport
{
    private const int InFull = 10;
    // They are long, so only the places with the most trouble have it.
    private const int WithGround = 3;
    private const int MostPlaces = 20;
    private const float Coarsest = 0.75f;
    private const float SamePlace = 5;
    private readonly record struct Limits(int Planned, int Walked, int Steps);
    private static readonly Limits Short = new(25, 40, 14);
    private static readonly Limits Long = new(60, 100, 40);

    /// <summary>One problem with all details.</summary>
    public static string One(Problem problem)
    {
        var text = new StringBuilder("Tireless Navigation problem\n");
        Append(text, problem, Long);
        AppendGround(text, problem);
        return text.ToString();
    }

    /// <summary>All places with how often something went wrong there, and the newest problems.</summary>
    public static string All(IReadOnlyList<Problem> problems, DateTime now)
    {
        var text = new StringBuilder();
        text.Append(Invariant($"Tireless Navigation problem report, {now:yyyy-MM-dd HH:mm} UTC\n{problems.Count} records\n"));
        if (problems.Count == 0) return text.ToString();

        var places = new List<List<Problem>>();
        foreach (var problem in problems)
        {
            var place = places.Find(p => p[0].Planning == problem.Planning && p[0].Context.Zone == problem.Context.Zone &&
                Vector3.Distance(p[0].Context.Position, problem.Context.Position) <= SamePlace);
            if (place == null) places.Add([problem]);
            else place.Add(problem);
        }
        text.Append("\nPLACES\n");
        foreach (var place in places.OrderByDescending(p => p.Sum(x => x.Troubles)).Take(MostPlaces))
            text.Append(Invariant($"{place.Sum(p => p.Troubles)}x {(place[0].Planning ? "slow planning, " : "")}{Zone(place[0].Context)} at {Point(place[0].Context.Position)}: ") +
                string.Join(", ", place.GroupBy(p => p.End ?? "still going on").Select(g => Invariant($"{g.Key} {g.Count()}x"))) + "\n");
        if (places.Count > MostPlaces) text.Append(Invariant($"and {places.Count - MostPlaces} more places\n"));

        var number = 0;
        foreach (var problem in problems.Reverse().Take(InFull))
        {
            text.Append(Invariant($"\nPROBLEM {++number}\n"));
            Append(text, problem, Short);
        }

        foreach (var problem in places.Select(p => (Troubles: p.Sum(x => x.Troubles), Newest: p.FindLast(x => x.Ground != null)))
            .Where(p => p.Newest != null).OrderByDescending(p => p.Troubles).Take(WithGround).Select(p => p.Newest!))
        {
            text.Append(Invariant($"\nPLACE {Zone(problem.Context)} at {Point(problem.Context.Position)}\n"));
            AppendGround(text, problem);
        }
        return text.ToString();
    }

    private const string GroundLine = "Ground: ";

    private static void AppendGround(StringBuilder text, Problem problem)
    {
        if (problem.Ground != null) text.Append(GroundLine).Append(problem.Ground).Append('\n');
    }

    /// <summary>The grounds in a report, to build the places again.</summary>
    public static IEnumerable<string> Grounds(string report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Split('\n').Where(l => l.StartsWith(GroundLine, StringComparison.Ordinal)).Select(l => l[GroundLine.Length..].Trim());
    }

    private static void Append(StringBuilder text, Problem problem, Limits limits)
    {
        var context = problem.Context;
        if (problem.Planning) text.Append("SLOW PLANNING\n");
        var lasted = problem.EndedAt is { } end ? Invariant($" after {(end - problem.At).TotalSeconds:F0} s") : "";
        text.Append(Invariant($"{problem.At:yyyy-MM-dd HH:mm:ss} UTC, {Zone(context)}\n"));
        text.Append(Invariant($"{(problem.Planning ? "Start" : "Position")} {Point(context.Position)}, target {(context.Target is { } target ? Point(target) : "none")}\n"));
        text.Append(problem.Planning ? $"{context.Mode}\n"
            : Invariant($"{context.Mode}, up to {context.Speed:F1} yalms/s, {problem.FramesPerSecond:F0} fps\n"));
        text.Append($"Version {context.Version}, {context.Settings}\n");
        if (problem.Obstacle != null) text.Append($"In the way: {problem.Obstacle}\n");
        if (problem.Nearby != null) text.Append($"Nearby: {problem.Nearby}\n");
        text.Append($"End: {problem.End ?? "still going on"}{lasted}\n{(problem.Planning ? "Planning" : "Tried")}:\n");
        // The first half and the last half, since the middle repeats.
        var steps = problem.Steps;
        for (var i = 0; i < steps.Length; i++)
        {
            if (steps.Length > limits.Steps && i == limits.Steps / 2)
            {
                var skipped = steps.Length - limits.Steps;
                text.Append(Invariant($"  ... {skipped} more\n"));
                i += skipped;
            }
            text.Append(Invariant($"  {steps[i].Seconds:F0} s: {steps[i].What}{(steps[i].Times > 1 ? Invariant($" ({steps[i].Times}x)") : "")}\n"));
        }
        if (problem.Planning) return;
        Planned("Planned", context.Planned);
        if (problem.LastPlanned != null) Planned("Last planned", problem.LastPlanned);
        text.Append("Walked (seconds: position): ");
        text.AppendJoin("  ", Simplify(problem.Walked, limits.Walked).Select(w =>
            (w.Skipped > 0 ? Invariant($"... {w.Skipped} more ...  ") : "") + Invariant($"{w.Seconds:F1}: {Point(w.Position)}")));
        text.Append('\n');

        void Planned(string name, PlannedPoint[] points)
        {
            text.Append($"{name}: ");
            text.AppendJoin("  ", ProblemLog.Trim(points, limits.Planned).Select(p =>
                (p.Skipped > 0 ? Invariant($"... {p.Skipped} more ...  ") : "") + Point(p.Position) + (p.Jump == null ? "" : $" {p.Jump} to")));
            text.Append('\n');
        }
    }

    /// <summary>
    /// Leaves out points that change little, more of them until few enough are left.
    /// When that is not enough, for example after walking to and fro for minutes, it leaves out the middle.
    /// </summary>
    internal static List<WalkedPoint> Simplify(WalkedPoint[] walked, int most)
    {
        for (var tolerance = 0.15f; ; tolerance *= 1.6f)
        {
            var kept = new List<WalkedPoint>();
            for (var i = 0; i < walked.Length; i++)
                if (i == 0 || i == walked.Length - 1 || walked[i].Skipped > 0 || !Skips(kept[^1], i)) kept.Add(walked[i]);
            if (kept.Count <= most) return kept;
            if (tolerance > Coarsest)
            {
                var first = most / 2;
                var next = kept.Count - (most - first);
                kept[next] = kept[next] with { Skipped = next - first + kept.GetRange(first, next - first + 1).Sum(w => w.Skipped) };
                kept.RemoveRange(first, next - first);
                return kept;
            }

            // Whether everything since the last kept point is close to the line to the next one, at about the same pace.
            bool Skips(WalkedPoint from, int index)
            {
                var to = walked[index + 1];
                var span = to.Seconds - from.Seconds;
                for (var k = index; k >= 0 && walked[k].Seconds > from.Seconds; k--)
                {
                    var on = span > 0 ? Vector3.Lerp(from.Position, to.Position, (walked[k].Seconds - from.Seconds) / span) : to.Position;
                    if (Vector3.Distance(on, walked[k].Position) > tolerance) return false;
                }
                return true;
            }
        }
    }

    private static string Zone(ProblemContext context) => Invariant($"{context.ZoneName} ({context.Zone})");
    private static string Point(Vector3 p) => Invariant($"({p.X:F1}, {p.Y:F1}, {p.Z:F1})");
    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
