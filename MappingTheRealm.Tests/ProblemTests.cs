using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class ProblemTests : IDisposable
{
    private const uint Zone = 145;
    private const float Frame = 1 / 30f;
    private readonly string folder = Directory.CreateTempSubdirectory("problems").FullName;
    private DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private Vector3 position;

    private string FilePath => Path.Combine(folder, "sub", "problems.json");
    private ProblemLog New() => new(FilePath, now, e => throw e);

    public void Dispose() => Directory.Delete(folder, true);

    private static Vector3 At(float x, float z, float y = 0) => new(x, y, z);

    private ProblemContext Context(Vector3? target, params PlannedPoint[] planned) =>
        new(Zone, "Eastern Thanalan", position, target, planned, "On foot", "2.0.0.0", "style Balanced, jumps on");

    private void Walk(ProblemLog log, Vector3 to, float speed = 6, uint zone = Zone)
    {
        while (position != to)
        {
            var way = to - position;
            position = way.Length() <= speed * Frame ? to : position + Vector3.Normalize(way) * speed * Frame;
            now = now.AddSeconds(Frame);
            log.Observe(zone, position, true, Frame, now);
        }
    }

    private void Wait(ProblemLog log, float seconds, bool moving)
    {
        for (var t = 0f; t < seconds; t += Frame)
        {
            now = now.AddSeconds(Frame);
            log.Observe(Zone, position, moving, Frame, now);
        }
    }

    [Fact]
    public void Getting_stuck_twice_gives_one_complete_record()
    {
        using var log = New();
        var goal = At(0, 60);
        Walk(log, At(0, 20));
        Walk(log, At(5, 20));
        Wait(log, 2, true);
        log.Trouble(Context(goal, new(At(5, 20)), new(goal)), "stuck, walks back up to 3.0 yalms", now, () => "something low");
        Walk(log, At(2, 20));
        log.Note(Zone, position, "walked back, now 3.0 yalms away", now);
        log.Planned(Zone, position, () => [new(At(2, 25)), new(goal)], now);
        Walk(log, At(5, 22));
        log.Trouble(Context(goal), "stuck, walks back up to 5.0 yalms", now, () => throw new InvalidOperationException());
        Assert.True(log.Open);
        Walk(log, At(-3, 22));
        Walk(log, goal);

        var problem = Assert.Single(log.Problems);
        Assert.Equal(("got past", 2, "something low"), (problem.End, problem.Troubles, problem.Obstacle));
        Assert.InRange(problem.FramesPerSecond, 29, 31);
        // It came around the corner, and what it walked after that is there too.
        Assert.Contains(problem.Walked, w => w.Seconds < 0 && Vector3.Distance(w.Position, At(0, 20)) < 1);
        Assert.Contains(problem.Walked, w => w.Seconds > 0 && Vector3.Distance(w.Position, At(-3, 22)) < 1);

        var text = ProblemReport.One(problem);
        foreach (var part in (string[])["Eastern Thanalan (145)", "Position (5.0, 0.0, 20.0), target (0.0, 0.0, 60.0)", "On foot, up to 6.0 yalms/s, 30 fps",
            "2.0.0.0", "style Balanced", "In the way: something low", "End: got past after", "walks back up to 3.0", "walked back, now 3.0",
            "new route of", "3.0 yalms from the place", "walks back up to 5.0", "Planned: (5.0, 0.0, 20.0)  (0.0, 0.0, 60.0)", "Last planned: (2.0, 0.0, 25.0)", "Walked"])
            Assert.Contains(part, text);
    }

    [Fact]
    public void A_failed_jump_is_recorded_with_the_way_through_the_air()
    {
        using var log = New();
        position = At(0, 0, 5);
        Walk(log, At(0, 10, 5));
        Walk(log, At(0, 12, 6));
        Walk(log, At(0, 13));
        log.Trouble(Context(At(0, 40, 5), new(At(0, 10, 5), "Jump"), new(At(0, 14, 5))), "Jump failed: landed too low", now);
        var text = ProblemReport.One(log.Problems[0]);
        Assert.Contains("(0.0, 5.0, 10.0) Jump to  (0.0, 5.0, 14.0)", text);
        Assert.Contains(log.Problems[0].Walked, w => w.Position is { Y: > 5.3f, Z: > 10 and < 13 });
        Assert.Contains("landed too low", text);
        Assert.Contains("still going on", text);
    }

    [Theory]
    [InlineData("reached the goal")]
    [InlineData("gave up")]
    [InlineData("stopped")]
    [InlineData("was moved away")]
    [InlineData("left the zone")]
    [InlineData("got to another place")]
    public void It_says_how_it_ended(string end)
    {
        using var log = New();
        Wait(log, 1, true);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        switch (end)
        {
            case "reached the goal": log.Arrived(now); break;
            case "gave up": log.GaveUp(now); break;
            case "stopped": Wait(log, 11, false); break;
            case "was moved away": position = At(300, 300); Wait(log, 1, true); break;
            case "left the zone": log.Observe(1, position, true, Frame, now); break;
            default: position = At(0, -20); log.Trouble(Context(null), "stuck", now); break;
        }
        Assert.Equal(end, log.Problems[0].End);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(60, 2)]
    public void After_arriving_only_the_same_goal_continues_the_record(float goal, int records)
    {
        using var log = New();
        Wait(log, 1, true);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        log.Arrived(now);
        Wait(log, 60, false);
        log.Trouble(Context(At(0, goal)), "stuck", now);
        Assert.Equal(records, log.Problems.Count);
    }

    [Fact]
    public void A_later_try_continues_the_record_but_other_trips_do_not()
    {
        using var log = New();
        Wait(log, 1, true);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        log.GaveUp(now);
        // The quest plugin asks again.
        log.Planned(Zone, position, () => [new(At(0, 100))], now);
        Assert.True(log.Open);
        Walk(log, At(0, 20));
        Assert.Equal("got past", log.Problems[0].End);

        position = At(0, 1);
        log.Planned(Zone, position, () => throw new InvalidOperationException(), now);
        log.Note(Zone, position, "something else", now);
        Assert.Equal(2, log.Problems[0].Steps.Length);

        // Hours later at the same place it is a new one.
        now = now.AddHours(1);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        Assert.Equal(2, log.Problems.Count);
    }

    [Fact]
    public void Another_obstacle_nearby_gets_its_own_record_and_a_close_one_its_own_position()
    {
        using var log = New();
        Wait(log, 1, true);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        Walk(log, At(3, 0));
        log.Trouble(Context(At(100, 0)), "stuck", now);
        Walk(log, At(9, 0));
        log.Trouble(Context(At(100, 0)), "stuck", now);
        Assert.Equal(2, log.Problems.Count);
        Assert.Equal(["stuck", "stuck, at (3.0, 0.0, 0.0)"], log.Problems[0].Steps.Select(s => s.What));
        Assert.Equal(At(9, 0), log.Problems[1].Context.Position);
    }

    [Fact]
    public void A_failed_jump_that_ends_in_getting_stuck_says_what_is_in_the_way()
    {
        using var log = New();
        log.Trouble(Context(null), "Jump failed", now);
        log.Trouble(Context(null), "stuck", now, () => "a rope");
        Assert.Equal(("a rope", 1, 2), (log.Problems[0].Obstacle, log.Problems[0].Troubles, log.Problems[0].Steps.Length));
    }

    [Fact]
    public void Stuck_on_the_way_back_is_not_past_it()
    {
        using var log = New();
        Wait(log, 1, true);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        Walk(log, At(0, 20));
        Assert.Equal("got past", log.Problems[0].End);
        Walk(log, At(0, 1));
        log.Trouble(Context(At(0, -100)), "stuck", now);
        // Walks back, toward the first goal.
        Walk(log, At(0, 11));
        Assert.True(log.Open);
        log.Note(Zone, position, "walked back", now);
        Assert.Equal("walked back", Assert.Single(log.Problems).Steps[^1].What);
    }

    [Fact]
    public void The_walked_path_goes_on_to_the_end_of_a_long_problem()
    {
        using var log = New();
        for (var i = 0; i < 40; i++)
        {
            Walk(log, At(i % 2 * 5, i % 3 * 5));
            log.Trouble(Context(At(0, 500)), "stuck", now);
        }
        for (var i = 0; i < 100; i++) Walk(log, At(i % 2 * 10, 0), 4);
        log.GaveUp(now);
        var problem = log.Problems[^1];
        Assert.InRange(problem.Walked[^1].Seconds, (float)(now - problem.At).TotalSeconds - 1, (float)(now - problem.At).TotalSeconds);
        Assert.InRange(problem.Walked.Length, 50, 100);
        Assert.Contains(problem.Walked, w => w.Skipped > 0);
        Assert.Matches(@"\.\.\. \d+ more \.\.\.  \d", ProblemReport.One(problem));
    }

    [Fact]
    public void Two_bad_places_do_not_push_out_the_others()
    {
        using var log = New();
        position = At(500, 500);
        log.Trouble(Context(null), "stuck", now);
        for (var i = 0; i < 200; i++)
        {
            position = At(i % 2 * 12, 0);
            now = now.AddMinutes(i % 10 == 0 ? 6 : 0.1);
            log.Trouble(Context(null), "stuck", now);
        }
        Assert.Equal(At(500, 500), log.Problems[0].Context.Position);
        Assert.InRange(log.Problems.Count, 2, ProblemLog.Most);
        Assert.Equal(200, log.Problems.Skip(1).Sum(p => p.Troubles));

        for (var i = 0; i < 100; i++)
        {
            now = now.AddMinutes(6);
            log.Trouble(Context(null), "stuck", now);
            log.GaveUp(now);
        }
        Assert.Equal(At(500, 500), log.Problems[0].Context.Position);
        Assert.Equal(ProblemLog.Most, log.Problems.Count);
    }

    [Fact]
    public void Another_goal_ends_it_but_a_partial_route_does_not()
    {
        using var log = New();
        Wait(log, 1, true);
        log.Trouble(Context(At(0, 100)), "stuck", now);
        log.Planned(Zone, position, () => [new(At(0, 60))], now);
        log.Planned(Zone, position, () => [new(At(0, 100))], now, newMove: true);
        Assert.True(log.Open);
        log.Planned(Zone, position, () => [new(At(80, 0))], now, newMove: true);
        Assert.Equal("got another goal", log.Problems[0].End);
    }

    [Fact]
    public void A_note_after_the_end_keeps_the_walked_path()
    {
        var log = New();
        Walk(log, At(0, 20));
        Walk(log, At(10, 20));
        log.Trouble(Context(At(0, 100)), "stuck", now);
        log.GaveUp(now);
        var walked = log.Problems[0].Walked;
        log.Note(Zone, position, "no route found", now);
        Assert.Equal(walked, log.Problems[0].Walked);
        log.Dispose();
        using var again = New();
        again.Note(Zone, position, "no route found", now);
        Assert.Equal(walked, again.Problems[0].Walked);
        Assert.Equal(2, again.Problems[0].Steps[^1].Times);
    }

    [Fact]
    public void It_writes_seldom_but_loses_nothing_and_an_odd_number_does_not_matter()
    {
        var log = New();
        log.Observe(Zone, position, true, Frame, now);
        log.Trouble(Context(At(float.NaN, float.PositiveInfinity)), "stuck", now);
        SpinWait.SpinUntil(() => File.Exists(FilePath), 60000);
        var first = File.ReadAllText(FilePath);
        for (var i = 0; i < 20; i++) log.Note(Zone, position, $"try {i}", now);
        Thread.Sleep(50);
        Assert.Equal(first, File.ReadAllText(FilePath));
        Wait(log, 11, true);
        SpinWait.SpinUntil(() => File.ReadAllText(FilePath) != first, 60000);
        Assert.Contains("try 19", File.ReadAllText(FilePath));
        log.Note(Zone, position, "last", now);
        log.Dispose();
        using var again = New();
        Assert.Equal("last", again.Problems[0].Steps[^1].What);
    }

    [Fact]
    public void Only_the_last_fifty_stay_also_after_a_restart()
    {
        var log = New();
        for (var i = 0; i < 60; i++)
        {
            position = At(100 * i, 0);
            log.Trouble(Context(null), "stuck", now);
        }
        log.Dispose();
        using var again = New();
        Assert.Equal(ProblemLog.Most, again.Problems.Count);
        Assert.Equal(At(1000, 0), again.Problems[0].Context.Position);
        Assert.Equal(ProblemReport.One(log.Problems[^1]), ProblemReport.One(again.Problems[^1]));
        again.Clear();
        again.Dispose();
        using var cleared = New();
        Assert.Empty(cleared.Problems);
    }

    [Fact]
    public void A_crash_keeps_what_was_recorded()
    {
        var log = New();
        log.Trouble(Context(null), "stuck", now);
        SpinWait.SpinUntil(() => File.Exists(FilePath), 60000);
        // Never disposed.
        using var again = New();
        Assert.Equal("the game or plugin was closed", Assert.Single(again.Problems).End);
        Assert.False(again.Open);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("{\"Version\":1,\"Problems\":[null,{},{\"Context\":{}}]}")]
    [InlineData("{\"Version\":1,\"Problems\":[{\"Context\":{\"ZoneName\":\"a\",\"Planned\":[null],\"Mode\":\"\",\"Version\":\"\",\"Settings\":\"\"},\"Walked\":[],\"Steps\":[]}]}")]
    [InlineData("{\"Version\":9,\"Problems\":[]}")]
    public void A_damaged_file_starts_an_empty_list(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);
        using var log = new ProblemLog(FilePath, now, _ => { });
        Assert.Empty(log.Problems);
        log.Trouble(Context(null), "stuck", now);
        Assert.Contains("stuck", ProblemReport.All(log.Problems, now));
    }

    [Fact]
    public void A_bad_night_still_gives_a_report_that_fits_in_a_message()
    {
        var random = new Random(1);
        var log = New();
        for (var i = 0; i < 60; i++)
        {
            position = At(100 * (i % 30), 0);
            log.Observe(Zone, position, true, Frame, now);
            var planned = Enumerable.Range(0, 300).Select(k => new PlannedPoint(At(1000.5f + k, -1000.5f, 100), "SprintJump")).ToArray();
            for (var k = 0; k < 100; k++)
            {
                log.Trouble(Context(At(9999, 9999), planned), $"stuck, walks back up to {k}.0 yalms", now);
                Walk(log, At(100 * (i % 30) + random.Next(-5, 6), random.Next(-5, 6)));
            }
        }
        var report = ProblemReport.All(log.Problems, now);
        Assert.InRange(report.Length, 5000, 45000);
        Assert.Contains("... 275 more ...", report);
        Assert.Equal(10, report.Split("\nPROBLEM ").Length - 1);
        log.Dispose();
        Assert.InRange(new FileInfo(FilePath).Length, 1, 2_000_000);
    }

    [Fact]
    public void Numbers_look_the_same_in_every_language()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var german = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
        german.NumberFormat.NumberDecimalSeparator = ",";
        using var log = New();
        log.Trouble(Context(At(1.5f, 2.5f)), "stuck", now);
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = german;
            Assert.Contains("(1.5, 0.0, 2.5)", ProblemReport.One(log.Problems[0]));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void Slow_planning_is_recorded_with_where_what_and_how_long()
    {
        var goal = new Vector3(664.8f, -1.2f, -106.5f);
        position = At(20, 30);
        using (var log = New())
        {
            var trip = Context(goal) with { Zone = 156, ZoneName = "Mor Dhona", Mode = "Flying, to Mor Dhona" };
            log.PlanningEnded("nothing was slow", ["a part"], now);
            Assert.Empty(log.Problems);
            now = now.AddSeconds(15);
            log.SlowPlanning(trip, 15, "trying the points around the target, a flight search, for 5 s", now);
            now = now.AddSeconds(25);
            log.SlowPlanning(trip, 40, "a walking search, for 3 s", now);
            log.PlanningEnded("ended after the limit of 40 s, 40 s", ["trying the points around the target: 31.0 s in all, 1x"], now);
        }
        var again = New();
        var problem = Assert.Single(again.Problems);
        Assert.True(problem.Planning);
        var text = ProblemReport.All(again.Problems, now);
        foreach (var part in (string[])["SLOW PLANNING", "slow planning, Mor Dhona", "Start (20.0, 0.0, 30.0), target (664.8, -1.2, -106.5)",
                     "Flying, to Mor Dhona", "15 s: trying the points around the target, a flight search, for 5 s", "40 s: a walking search, for 3 s",
                     "31.0 s in all", "End: ended after the limit of 40 s"])
            Assert.Contains(part, text);
        Assert.DoesNotContain("Walked", text);
        again.Dispose();
    }

    [Fact]
    public void Slow_planning_stays_apart_from_getting_stuck()
    {
        using var log = New();
        var goal = At(0, 60);
        Walk(log, At(0, 20));
        log.Trouble(Context(goal), "stuck, walks back", now);
        log.SlowPlanning(Context(goal), 16, "a walking search", now);
        Assert.True(log.Open);
        now = now.AddSeconds(3);
        log.Trouble(Context(goal), "stuck again", now);
        log.PlanningEnded("route found, 17 s", [], now);
        now = now.AddSeconds(20);
        log.SlowPlanning(Context(goal), 15, "a walking search", now);
        log.PlanningEnded("no route found, 16 s", [], now);
        Assert.Equal(2, log.Problems.Count);
        var slow = Assert.Single(log.Problems, p => p.Planning);
        Assert.Equal(2, slow.Troubles);
        Assert.Equal("no route found, 16 s", slow.End);
        Assert.Equal(2, Assert.Single(log.Problems, p => !p.Planning).Troubles);
        // Another start is another record.
        position = At(200, 20);
        log.SlowPlanning(Context(goal), 15, "a walking search", now);
        Assert.Equal(3, log.Problems.Count);
        log.Clear();
        log.PlanningEnded("route found", [], now);
        Assert.Empty(log.Problems);
    }

    [Fact]
    public void Records_from_before_slow_planning_was_recorded_still_load()
    {
        using (var log = New()) log.Trouble(Context(At(0, 60)), "stuck", now);
        var old = File.ReadAllText(FilePath);
        var changed = System.Text.RegularExpressions.Regex.Replace(old, @",\s*""Planning"":\s*false", "");
        Assert.NotEqual(old, changed);
        File.WriteAllText(FilePath, changed);
        using var again = New();
        Assert.False(Assert.Single(again.Problems).Planning);
    }
}
