using System.Numerics;
using System.Runtime.InteropServices;

namespace MappingTheRealm.Ground.Search;

/// <summary>
/// Gives a planned route more room: around corners and pillars it keeps its distance, and through doors and narrow
/// passages it takes the middle. Where that is not possible the route stays as it was planned.
/// </summary>
public static class RouteRoom
{
    /// <summary>The space to keep between the body and a wall. The mesh already ends one body radius before it.</summary>
    public const float Wanted = 1f;
    /// <summary>Within this distance the character has to reach a point precisely before it turns.</summary>
    public const float NearWall = 1.5f;
    // Making room must not lead closer to a drop than this, or than the route already was.
    private const float LedgeMargin = 0.9f;
    private const float Spacing = 0.4f;
    private const float LongestShift = 1.5f;
    // A line may cut a little into the space its points have, or it would need a point every few steps.
    private const float Slack = 0.9f;
    private const float LedgeSlack = 0.05f;
    // Jumps are planned for one exact way to the takeoff.
    private const float BeforeTakeoff = 3f;
    private const float AfterLanding = 2f;

    /// <summary>How much of a route to leave as it is, when a jump is added at its start or end later.</summary>
    public readonly record struct Ends(float Start, float End)
    {
        public static Ends Takeoff => new(0, BeforeTakeoff);
        public static Ends Landing => new(AfterLanding, 0);
        public static Ends Both => new(AfterLanding, BeforeTakeoff);
    }

    // Bounds the time for very long routes. The rest of the route keeps the normal margin and is planned again on the way.
    private const int MostChecks = 60_000;

    private struct Sample
    {
        internal Vector3 Position;
        internal PointLocator.Space Space;
        internal bool Corner;
        internal bool Tight;
        internal float FromEnd;
    }

    private sealed class Search(PointLocator locator)
    {
        internal int Checks;
        internal PointLocator.Space At(Vector3 p)
        {
            Checks++;
            return locator.SpaceAt(p, Wanted);
        }
    }

    public static bool IsNearWall(PointLocator locator, Vector3 point)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return locator.SpaceAt(point, NearWall).Room < NearWall;
    }

    /// <summary>Whether a point keeps the full distance to everything around it.</summary>
    public static bool HasRoom(PointLocator locator, Vector3 point)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return locator.SpaceAt(point, Wanted).Room >= Wanted * Slack;
    }

    /// <returns>Whether the route changed.</returns>
    public static bool Widen(ref Vector3[] points, ref PathTransfer[]? transfers, PointLocator locator, Ends keep = default)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(locator);
        if (points.Length < 2) return false;
        var search = new Search(locator);
        var result = new List<Vector3>(points.Length + 8);
        var moved = transfers is { Length: > 0 } ? (PathTransfer[])transfers.Clone() : transfers;
        var first = 0;
        for (var i = 0; i <= (transfers?.Length ?? 0); i++)
        {
            var takeoff = i < (transfers?.Length ?? 0);
            var last = takeoff ? transfers![i].Takeoff : points.Length - 1;
            // Transfers that are out of order cannot be told apart from walking.
            if (last < first) return false;
            WidenWalk(points.AsSpan(first, last - first + 1), i > 0 ? AfterLanding : keep.Start, takeoff ? BeforeTakeoff : keep.End, locator, search, result);
            if (takeoff) moved![i] = moved[i] with { Takeoff = result.Count - 1 };
            first = last + 1;
        }
        if (points.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(result))) return false;
        points = [.. result];
        transfers = moved;
        return true;
    }

    private static void WidenWalk(ReadOnlySpan<Vector3> walk, float keepStart, float keepEnd, PointLocator locator, Search search,
        List<Vector3> result)
    {
        if (walk.Length < 2 || search.Checks > MostChecks)
        {
            result.AddRange(walk);
            return;
        }
        var samples = Measure(walk, keepStart, keepEnd, locator, search);
        for (var i = 0; i < samples.Count; i++)
        {
            if (!samples[i].Tight)
            {
                if (samples[i].Corner) result.Add(samples[i].Position);
                continue;
            }
            // The ends of a section already have room, or have to stay where they are.
            var end = i;
            while (samples[end].Tight) end++;
            var section = samples.GetRange(i - 1, end - i + 2);
            if (search.Checks <= MostChecks && MakeRoom(section, locator, search) is { } better)
            {
                // Two sections can share the point between them.
                if (!samples[i - 1].Corner && result[^1] != samples[i - 1].Position) result.Add(samples[i - 1].Position);
                result.AddRange(better);
                if (!samples[end].Corner) result.Add(samples[end].Position);
            }
            else
                foreach (var sample in section[1..^1])
                    if (sample.Corner) result.Add(sample.Position);
            i = end - 1;
        }
    }

    private static List<Sample> Measure(ReadOnlySpan<Vector3> walk, float keepStart, float keepEnd, PointLocator locator, Search search)
    {
        var total = 0f;
        for (var i = 1; i < walk.Length; i++) total += Horizontal(walk[i - 1], walk[i]);
        var samples = new List<Sample>((int)(total / Spacing) + 2 * walk.Length) { new() { Position = walk[0], Corner = true } };
        var before = 0f;
        for (var i = 1; i < walk.Length; i++)
        {
            var (a, b) = (walk[i - 1], walk[i]);
            var length = Horizontal(a, b);
            var parts = Math.Max(1, (int)MathF.Ceiling(length / Spacing));
            var height = a.Y;
            for (var k = 1; k <= parts; k++)
            {
                var p = Vector3.Lerp(a, b, (float)k / parts);
                var corner = k == parts;
                var arc = before + length * k / parts;
                var fromEnd = MathF.Min(arc - keepStart, total - keepEnd - arc);
                var sample = new Sample { Position = p, Corner = corner, FromEnd = fromEnd, Space = new(Wanted, Wanted, default) };
                var poly = locator.Locate(p with { Y = corner ? p.Y : height }, 0.6f);
                if (poly == PolyRef.None) poly = locator.Locate(p);
                if (poly != PolyRef.None)
                {
                    height = locator.HeightAt(poly, p.X, p.Z);
                    if (!corner) sample.Position.Y = height;
                    if (fromEnd > 0 && search.Checks <= MostChecks)
                    {
                        sample.Space = search.At(sample.Position);
                        sample.Tight = sample.Space.Room < Wanted;
                    }
                }
                samples.Add(sample);
            }
            before += length;
        }
        samples[^1] = samples[^1] with { Tight = false };
        return samples;
    }

    /// <summary>The points between the two ends of a section that has too little room, or null to keep it as it is.</summary>
    private static List<Vector3>? MakeRoom(List<Sample> section, PointLocator locator, Search search)
    {
        var wide = new Sample[section.Count];
        for (var i = 0; i < wide.Length; i++)
            wide[i] = section[i].Tight ? Shift(section[i], locator, search) : section[i];

        var points = new List<Vector3>();
        var at = 0;
        while (at < wide.Length - 1)
        {
            // Mostly a line that works for a point also works for all points before it.
            var (good, bad) = (at, wide.Length);
            for (var step = 1; at + step < bad; step *= 2)
            {
                if (IsFree(wide, at, at + step, locator, search)) good = at + step;
                else bad = at + step;
            }
            if (good < wide.Length - 1 && bad == wide.Length && IsFree(wide, at, bad - 1, locator, search)) good = bad - 1;
            while (bad - good > 1 && good > at)
            {
                var middle = (good + bad) / 2;
                if (IsFree(wide, at, middle, locator, search)) good = middle;
                else bad = middle;
            }
            if (good == at)
            {
                // The next point is only a step away, so all it needs is floor.
                good = at + 1;
                if (!RouteClearance.FollowFloor(locator, wide[at].Position, wide[good].Position, out var height) ||
                    MathF.Abs(height - wide[good].Position.Y) > 0.6f) return null;
            }
            at = good;
            if (at < wide.Length - 1) points.Add(wide[at].Position);
        }
        return points;
    }

    private static Sample Shift(Sample sample, PointLocator locator, Search search)
    {
        var start = sample.Position;
        // Less and less towards an end that has to stay where it is.
        var most = MathF.Min(LongestShift, sample.FromEnd);
        var ledge = MathF.Min(LedgeMargin, sample.Space.Ledge);
        var step = Wanted / 2;
        for (var tries = 0; tries < 16 && step > 0.02f && sample.Space.Room < Wanted; tries++)
        {
            var length = MathF.Min(step, Wanted - sample.Space.Room + 0.01f);
            var next = sample.Position + new Vector3(sample.Space.Away.X, 0, sample.Space.Away.Y) * length;
            if (Horizontal(start, next) <= most && RouteClearance.FollowFloor(locator, sample.Position, next, out next.Y) &&
                locator.Locate(next, 0.6f) is var poly && poly != PolyRef.None)
            {
                next.Y = locator.HeightAt(poly, next.X, next.Z);
                var space = search.At(next);
                if (space.Room > sample.Space.Room + 0.005f && space.Ledge >= ledge - 1e-3f)
                {
                    (sample.Position, sample.Space) = (next, space);
                    continue;
                }
            }
            step /= 2;
        }
        return sample;
    }

    /// <summary>Whether a straight line has floor and about as much room everywhere as the points it replaces.</summary>
    private static bool IsFree(Sample[] samples, int from, int to, PointLocator locator, Search search)
    {
        var (a, b) = (samples[from].Position, samples[to].Position);
        var parts = (int)MathF.Ceiling(Horizontal(a, b) / (Spacing / 2));
        var near = from;
        var height = a.Y;
        for (var k = 1; k < parts; k++)
        {
            var p = Vector3.Lerp(a, b, (float)k / parts) with { Y = height };
            var poly = locator.Locate(p, 0.6f);
            if (poly == PolyRef.None) return false;
            p.Y = height = locator.HeightAt(poly, p.X, p.Z);
            while (near < to && Horizontal(p, samples[near + 1].Position) <= Horizontal(p, samples[near].Position)) near++;
            var (room, ledge) = (Wanted, Wanted);
            for (var i = Math.Max(from, near - 1); i <= Math.Min(to, near + 1); i++)
                (room, ledge) = (MathF.Min(room, samples[i].Space.Room), MathF.Min(ledge, samples[i].Space.Ledge));
            var space = search.At(p);
            if (space.Room < room * Slack || space.Ledge < MathF.Min(ledge, LedgeMargin) - LedgeSlack) return false;
        }
        // The finest check comes last, because most lines that do not work are already ruled out by then.
        return RouteClearance.FollowFloor(locator, a, b, out var end) && MathF.Abs(end - b.Y) <= 0.6f;
    }

    private static float Horizontal(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
}
