using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class TripDiaryTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("diary").FullName;
    private readonly DateTime evening = new(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc);
    private string FilePath => Path.Combine(folder, "trips.json");

    public void Dispose() => Directory.Delete(folder, true);

    private static ProblemContext Context(Vector3 at, uint zone = 140) =>
        new(zone, zone == 140 ? "Western Thanalan" : "Mor Dhona", at, null, [], "On foot", "2.9.0.0", "");

    private static Problem Stuck(DateTime at, Vector3 place, float seconds, int times = 1, uint zone = 140) =>
        new(at, Context(place, zone), 60, null, [], [], times, End: "got past", EndedAt: at.AddSeconds(seconds), Lost: seconds);

    [Fact]
    public void Tells_in_the_morning_what_happened_in_the_night()
    {
        var morning = evening.AddHours(9);
        using (var diary = new TripDiary(FilePath, evening, e => throw e))
        {
            diary.Add(new(evening.AddHours(-8), 100, "yesterday", TripEnd.Arrived), evening);
            for (var i = 0; i < 20; i++) diary.Add(new(evening.AddMinutes(i * 10), 240, $"trip {i}", TripEnd.Arrived, i == 3 ? 1 : 0), evening.AddMinutes(i * 10 + 4));
            diary.Add(new(evening.AddHours(4), 60, "to the shop", TripEnd.Failed, Why: "No route\nfound"), evening.AddHours(4.1));
            diary.Add(new(evening.AddHours(5), 30, "stopped", TripEnd.Stopped), evening.AddHours(5.1));
            diary.AddStuck(Stuck(evening.AddHours(1), new(57, 17, 93), 40, 3), evening.AddHours(1));
            diary.AddStuck(Stuck(evening.AddHours(2), new(61, 17, 90), 50, 2), evening.AddHours(2));
            // The same place on the floor above, and another zone.
            diary.AddStuck(Stuck(evening.AddHours(2), new(61, 27, 90), 10), evening.AddHours(2));
            diary.AddStuck(Stuck(evening.AddHours(3), new(57, 17, 93), 200, zone: 156), evening.AddHours(3));
            diary.AddStuck(Stuck(evening.AddHours(3.5), new(0, 0, 0), 30) with { Planning = true }, evening.AddHours(3.5));
        }

        using var again = new TripDiary(FilePath, morning, e => throw e);
        var night = again.Since(morning.AddHours(-12), morning);
        Assert.Equal((22, 20, 1, 1), (night.Trips, night.Arrived, night.Failed, night.Stopped));
        Assert.Equal((20 * 240 + 90, 1), (night.Travelled, night.Restarts));
        Assert.Equal((7, 300, 1), (night.Stuck, night.Lost, night.SlowPlans));
        Assert.Equal(evening.AddHours(5).AddSeconds(30), night.LastEnd);
        Assert.Equal([(156u, 1, 200f), (140u, 5, 90f), (140u, 1, 10f)], night.Worst.Select(p => (p.Zone, p.Times, p.Seconds)));
        Assert.Equal("No route found", Assert.Single(night.Failures).Why);
        Assert.Equal(23, again.Since(morning.AddHours(-24), morning).Trips);

        var text = night.Text(morning);
        Assert.Contains("Trips: 22, arrived 20, failed 1, stopped 1, 1 h 21 min on the way", text);
        Assert.Contains("Stuck: 7 times, 5 min 0 s lost, started over from an aetheryte 1 times", text);
        Assert.Contains("Place: Mor Dhona (156) at (57.0, 17.0, 93.0), 1 times, 3 min 20 s", text);
        Assert.Contains("to the shop: No route found", text);

        // A week later nothing is left of it.
        Assert.Equal(0, new TripDiary(FilePath, evening.AddDays(8)).Since(DateTime.MinValue, evening.AddDays(8)).Trips);
        again.Clear();
        Assert.Equal((0, 0, null), again.Since(DateTime.MinValue, morning) is var none ? (none.Trips, none.Stuck, none.LastEnd) : default);
    }

    [Fact]
    public void Gets_what_the_problem_log_records_and_counts_only_the_time_it_was_stuck()
    {
        var now = evening;
        using var diary = new TripDiary(null, now);
        using var log = new ProblemLog(null, now);
        log.Ended += p => diary.AddStuck(p, now);
        Vector3 place = new(10, 0, 10);
        void Go(float seconds, Vector3 at)
        {
            for (var t = 0f; t < seconds; t += 0.5f) log.Observe(140, at, true, 0.5f, now = now.AddSeconds(0.5));
        }

        Go(5, place);
        log.Trouble(Context(place), "stuck", now);
        Go(20, place);
        var open = diary.Since(evening, now, log.Problems[^1]);
        Assert.Equal((1, 20f), (open.Stuck, open.Lost));
        log.Arrived(now);
        // Three minutes elsewhere, then it is stuck at the same place again.
        Go(180, place with { X = 11 });
        log.Trouble(Context(place), "stuck again", now);
        Go(10, place);
        log.GaveUp(now);
        var all = diary.Since(evening, now);
        Assert.InRange(all.Lost, 29, 31);
        Assert.Equal(2, all.Stuck);
        Assert.Equal(2, Assert.Single(all.Worst).Times);
    }

    [Fact]
    public void Knows_about_a_place_where_the_game_closed()
    {
        var file = Path.Combine(folder, "problems.json");
        var stuck = Stuck(evening, new(57, 17, 93), 0) with { End = null, EndedAt = null, Lost = 0, Steps = [new(0, "stuck"), new(42, "walks back")] };
        using (var saved = new SavedFile<object>(file, e => throw e)) saved.Save(new { Version = 1, Problems = new[] { stuck } });
        using var log = new ProblemLog(file, evening.AddHours(1), e => throw e);
        Assert.Equal(42, Assert.Single(log.Interrupted).Lost);
        using var diary = new TripDiary(null, evening);
        diary.AddStuck(log.Interrupted[0], evening.AddHours(1));
        Assert.Equal(42, diary.Since(evening, evening.AddHours(1)).Lost);
    }

    [Fact]
    public void Survives_a_broken_file()
    {
        File.WriteAllText(FilePath, """{"Version":1,"Trips":[null,{"Name":null}],"Stuck":[null,{"ZoneName":null}]}""");
        using (var diary = new TripDiary(FilePath, evening, e => throw e)) Assert.Equal(0, diary.Since(DateTime.MinValue, evening).Trips);
        File.WriteAllText(FilePath, "{");
        var reported = 0;
        using var broken = new TripDiary(FilePath, evening, _ => reported++);
        Assert.Equal((0, 1), (broken.Since(DateTime.MinValue, evening).Trips, reported));
    }
}
