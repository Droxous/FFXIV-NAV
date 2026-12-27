using System.Globalization;
using System.Numerics;
using System.Text;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Runtime;

public enum DriveKind { Walk, Jump, Ride, Fly }

/// <summary>One trip of a test drive.</summary>
/// <param name="Failure">Why it did not arrive, or null.</param>
/// <param name="Troubles">How often it got stuck or a jump failed on the way.</param>
public sealed record DriveTrip(DriveKind Kind, Vector3 From, Vector3 To, float Seconds, string? Failure, int Troubles, bool Attacked)
{
    public float Distance => Vector3.Distance(From, To);
}

/// <summary>A finished test drive.</summary>
/// <param name="End">Why it ended.</param>
public sealed record DriveResult(uint Zone, string ZoneName, DateTime At, string Version, float Minutes, string End, DriveTrip[] Trips)
{
    public int Arrived => Trips.Count(t => t.Failure == null);
}

/// <summary>Chooses where a test drive goes.</summary>
public static class DrivePlan
{
    private const int Tries = 400;
    private const float Column = 0.05f;
    // Away from the edge of what it can reach, so a failure is not only a bad goal.
    private const float Around = 0.6f;

    /// <summary>How long a trip may take before it counts as failed.</summary>
    public static TimeSpan Limit(float distance) => TimeSpan.FromSeconds(Math.Clamp(60 + distance * 0.6f, 60, 300));

    public static DriveKind Next(int number, IReadOnlyList<DriveKind> possible) => possible[number % possible.Count];

    /// <summary>A random place on the floor that it can get to.</summary>
    /// <param name="accept">Whether it can reach a polygon.</param>
    /// <param name="allowed">Whether the place itself is fine.</param>
    public static Vector3? Goal(Random random, PointLocator locator, Vector3 from, float nearest, float farthest,
        Func<long, bool> accept, Func<Vector3, bool>? allowed = null)
    {
        var floors = new List<(long Poly, Vector3 Point)>();
        for (var i = 0; i < Tries; i++)
        {
            var angle = random.NextSingle() * MathF.Tau;
            var distance = nearest + (farthest - nearest) * random.NextSingle();
            floors.Clear();
            locator.Floors(new(from.X + distance * MathF.Cos(angle), 1e6f, from.Z + distance * MathF.Sin(angle)), Column, floors, accept);
            if (floors.Count == 0) continue;
            var point = floors[random.Next(floors.Count)].Point;
            if (HasRoom(locator, point, accept) && allowed?.Invoke(point) != false) return point;
        }
        return null;
    }

    private static bool HasRoom(PointLocator locator, Vector3 point, Func<long, bool> accept)
    {
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(Around, 0), (-Around, 0), (0, Around), (0, -Around)])
        {
            var poly = locator.Locate(point + new Vector3(x, 0, z), 1);
            if (poly == PolyRef.None || !accept(poly)) return false;
        }
        return true;
    }
}

/// <summary>Writes a test drive as text to send to someone. It has no names in it.</summary>
public static class DriveReport
{
    private const int MostFailures = 30;
    private const int MostSlow = 5;

    public static string Summary(DriveResult result) =>
        Invariant($"{result.Arrived} of {result.Trips.Length} trips arrived, stuck or failed jumps {result.Trips.Sum(t => t.Troubles)}x");

    /// <param name="before">The drive before it in the same zone.</param>
    /// <param name="problems">What was recorded during the drive.</param>
    public static string Text(DriveResult result, DriveResult? before, IReadOnlyList<Problem> problems, DateTime now)
    {
        var text = new StringBuilder("Tireless Navigation test drive\n");
        text.Append(Invariant($"{result.At:yyyy-MM-dd HH:mm} UTC, {(result.ZoneName.Length > 0 ? result.ZoneName : "zone")} ({result.Zone}), version {result.Version}\n"));
        text.Append(Invariant($"{result.Minutes:F0} minutes, ended because {result.End}\n{Summary(result)}\n"));
        if (before != null) text.Append(Invariant($"Before that, {before.At:yyyy-MM-dd} with {before.Version}: {Summary(before)}\n"));

        text.Append("\nTRIPS\n");
        foreach (var kind in result.Trips.GroupBy(t => t.Kind).OrderBy(g => g.Key))
        {
            var arrived = kind.Where(t => t.Failure == null).ToArray();
            text.Append(Invariant($"{Name(kind.Key)}: {arrived.Length} of {kind.Count()} arrived, {kind.Count(t => t.Troubles > 0)} with trouble, {kind.Count(t => t.Attacked)} attacked"));
            if (arrived.Sum(t => t.Seconds) is > 0 and var seconds)
                text.Append(Invariant($", {arrived.Sum(t => t.Distance) / seconds:F1} yalms/s as the crow flies"));
            text.Append('\n');
        }

        var failed = result.Trips.Where(t => t.Failure != null).ToArray();
        if (failed.Length > 0) text.Append("\nDID NOT ARRIVE\n");
        foreach (var trip in failed.Take(MostFailures)) text.Append(Line(trip)).Append(": ").Append(trip.Failure!.ReplaceLineEndings(" ")).Append('\n');
        if (failed.Length > MostFailures) text.Append(Invariant($"and {failed.Length - MostFailures} more\n"));

        var slow = result.Trips.Where(t => t.Failure == null && t.Seconds > 0).OrderBy(t => t.Distance / t.Seconds).Take(MostSlow).ToArray();
        if (slow.Length > 0) text.Append("\nSLOWEST\n");
        foreach (var trip in slow) text.Append(Line(trip)).Append('\n');

        if (problems.Count > 0) text.Append('\n').Append(ProblemReport.All(problems, now));
        return text.ToString();
    }

    private static string Name(DriveKind kind) => kind switch
    {
        DriveKind.Walk => "On foot",
        DriveKind.Jump => "With jumps",
        DriveKind.Ride => "Riding",
        _ => "Flying"
    };

    private static string Line(DriveTrip trip) =>
        Invariant($"{Name(trip.Kind)} from {Point(trip.From)} to {Point(trip.To)}, {trip.Distance:F0} yalms, {trip.Seconds:F0} s, trouble {trip.Troubles}x");

    private static string Point(Vector3 p) => Invariant($"({p.X:F1}, {p.Y:F1}, {p.Z:F1})");

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
