using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace MappingTheRealm.Tests;

public sealed class SurroundingsTests(ITestOutputHelper output)
{
    /// <summary>Reports whose places are built again and walked through. More can be added as text files in the folder Places.</summary>
    public static TheoryData<string> Reports => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Places"), "*.txt").Select(f => Path.GetFileName(f)!)];

    [Theory]
    [MemberData(nameof(Reports))]
    public void Gets_through_the_places_of_a_report(string file)
    {
        var grounds = ProblemReport.Grounds(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Places", file))).ToArray();
        Assert.NotEmpty(grounds);
        foreach (var ground in grounds) Walk(TestScene.FromReport(ground));
    }

    /// <summary>Walks between points around the place, wherever the map says there is a way.</summary>
    private int Walk(TestScene scene)
    {
        var points = Enumerable.Range(0, 8).Select(i => TestScene.Place + new Vector3(8 * MathF.Cos(i * MathF.Tau / 8), 0, 8 * MathF.Sin(i * MathF.Tau / 8)))
            .Select(p => (Poly: scene.Locator.Locate(p, 3), Point: p)).Where(p => p.Poly != PolyRef.None)
            .Select(p => p.Point with { Y = scene.Locator.HeightAt(p.Poly, p.Point.X, p.Point.Z) }).ToArray();
        var walked = 0;
        for (var i = 0; i < points.Length; i++)
            for (var k = i + 1; k < points.Length; k++)
            {
                if (scene.Route(points[i], points[k]) == null) continue;
                var result = Walker.Walk(scene, points[i], points[k], new StuckSpots(), limit: 40);
                output.WriteLine($"{points[i]:F1} to {points[k]:F1}: {result}");
                Assert.True(result.Arrived, $"{points[i]:F1} to {points[k]:F1}: {result}");
                walked++;
            }
        return walked;
    }

    [Fact]
    public void The_ground_around_a_place_can_be_built_again()
    {
        var scene = new TestScene([new(28, 31, 20, 44), new(33, 36, 20, 44)]);
        var place = new Vector3(32, 0, 30);
        var text = Surroundings.Write(scene.Collision.Soup, place)!;
        output.WriteLine($"{text.Length} characters: {text}");
        Assert.InRange(text.Length, 50, 600);

        var again = Surroundings.Read(text, place);
        var soup = scene.Collision.Soup;
        var box = Surroundings.Around(place);
        var near = Enumerable.Range(0, soup.Count).Where(i => soup.TriangleBounds[i] is var b && b.Max.X >= box.Min.X && b.Min.X <= box.Max.X &&
            b.Max.Y >= box.Min.Y && b.Min.Y <= box.Max.Y && b.Max.Z >= box.Min.Z && b.Min.Z <= box.Max.Z).ToArray();
        Assert.Equal(near.Length, again.Count);
        foreach (var (i, triangle) in near.Zip(again))
        {
            Assert.True(Vector3.Distance(triangle.A, soup.A[i]) < 0.02f);
            Assert.True(Vector3.Distance(triangle.B, soup.B[i]) < 0.02f);
            Assert.True(Vector3.Distance(triangle.C, soup.C[i]) < 0.02f);
            Assert.Equal(soup.Material[i], triangle.Material);
            Assert.Equal(soup.Flags[i], triangle.Flags);
        }
        Assert.True(Walk(TestScene.FromReport(text)) > 10);
    }

    [Fact]
    public void Keeps_the_closest_triangles_and_stays_short()
    {
        var random = new Random(1);
        var soup = new CollisionSoup.Builder();
        for (var i = 0; i < 20000; i++)
        {
            var at = new Vector3(random.NextSingle() * 60, random.NextSingle() * 3, random.NextSingle() * 60);
            soup.Add(at, at + new Vector3(0.4f, 0, 0), at + new Vector3(0, 0.1f, 0.4f));
        }
        var place = new Vector3(30, 1, 30);
        var text = Surroundings.Write(soup.Build(TestScene.Body), place)!;
        var kept = Surroundings.Read(text, place);
        output.WriteLine($"{text.Length} characters");
        Assert.Equal(Surroundings.MostTriangles, kept.Count);
        Assert.All(kept, t => Assert.True(Vector3.Distance(t.A, place) < 6));
        Assert.True(text.Length < 12000);
        Assert.Null(Surroundings.Write(new CollisionSoup.Builder().Build(TestScene.Body), place));
    }

    [Fact]
    public void A_damaged_text_is_reported_as_such()
    {
        var text = Surroundings.Write(new TestScene([new(28, 31, 20, 44)]).Collision.Soup, new(32, 0, 30))!;
        Assert.Throws<FormatException>(() => Surroundings.Read("abc", default));
        Assert.Throws<FormatException>(() => Surroundings.Read("", default));
        Assert.Throws<FormatException>(() => Surroundings.Read(text[..(text.Length / 8 * 4)], default));
        var random = new Random(3);
        for (var i = 0; i < 300; i++)
        {
            var bytes = Convert.FromBase64String(text);
            bytes[random.Next(bytes.Length)] ^= (byte)(1 << random.Next(8));
            try { Surroundings.Read(Convert.ToBase64String(bytes), default); }
            catch (FormatException) { }
        }
    }

    [Fact]
    public void A_report_has_the_ground_of_the_places_with_the_most_trouble()
    {
        var now = new DateTime(2026, 1, 1);
        using var log = new ProblemLog(null, now);
        for (var place = 0; place < 5; place++)
            for (var time = 0; time <= place; time++)
            {
                now = now.AddMinutes(20);
                var at = new Vector3(100 * place, 0, 0);
                log.Observe(140, at, true, 0.1f, now);
                log.Trouble(new(140, "Western Thanalan", at, null, [], "On foot", "1", "none"), "stuck", now);
                Assert.Equal(time == 0, log.NeedsGround(140, at));
                if (time == 0) log.Around(140, at, "EventNpc 1000 at <1, 0, 1>, radius 0.5", $"GROUND{place}", now);
                Assert.False(log.NeedsGround(140, at));
            }
        var report = ProblemReport.All(log.Problems, now);
        Assert.Equal(["GROUND4", "GROUND3", "GROUND2"], ProblemReport.Grounds(report));
        Assert.Contains("Nearby: EventNpc 1000", report);
        Assert.Equal(["GROUND4"], ProblemReport.Grounds(ProblemReport.One(log.Problems.First(p => p.Ground == "GROUND4"))));
    }
}
