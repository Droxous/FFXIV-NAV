using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>What it learns while playing: travel times, jumps that worked and enemies that attack.</summary>
public sealed class LearningTests : IDisposable
{
    private const uint Zone = 141;
    private static readonly DateTime Start = new(2026, 12, 27, 20, 0, 0, DateTimeKind.Utc);
    private readonly string folder = Directory.CreateTempSubdirectory("learning").FullName;
    private string File => Path.Combine(folder, "saved.json");
    private DateTime now = Start;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void Travel_times_count_after_three_measurements_and_survive_a_restart()
    {
        using (var times = new TravelTimes(File, e => throw e))
        {
            times.Observe(TravelLeg.Teleport, 20);
            times.Observe(TravelLeg.Teleport, 22);
            Assert.Equal(11, times.Seconds(TravelLeg.Teleport, 11));
            times.Observe(TravelLeg.Teleport, 70);
            Assert.Equal(22, times.Seconds(TravelLeg.Teleport, 11));
            Assert.Equal(3, times.Seconds(TravelLeg.Aethernet, 3));
        }
        using var again = new TravelTimes(File, e => throw e);
        Assert.Equal(22, again.Seconds(TravelLeg.Teleport, 11));
    }

    [Fact]
    public void Odd_travel_times_do_not_count_for_much()
    {
        using var times = new TravelTimes(null);
        Assert.False(times.Observe(TravelLeg.Warp, float.NaN));
        Assert.False(times.Observe(TravelLeg.Warp, 500));
        for (var i = 0; i < 5; i++) times.Observe(TravelLeg.Warp, 80);
        Assert.Equal(24, times.Seconds(TravelLeg.Warp, 6));
        for (var i = 0; i < 20; i++) times.Observe(TravelLeg.Warp, 7);
        Assert.Equal(7, times.Seconds(TravelLeg.Warp, 6));
    }

    private static GroundPath Route(TestScene scene, ProvenJumps? proven, Vector3 from, Vector3 to) =>
        new PolyanyaSearch(3000000) { AvoidHeavyDrops = true, Proven = proven?.Ids(scene.World) }
            .Find(scene.World, from, scene.Locator.Locate(from), to, scene.Locator.Locate(to));

    [Fact]
    public void A_jump_that_worked_is_preferred_nearby()
    {
        var scene = TestScene.WithGap(30, 31.5f);
        var (from, to) = (new Vector3(30, 0, 20), new Vector3(30, 0, 42));
        var plain = Route(scene, null, from, to);
        var usual = Assert.Single(plain.Transfers!);

        // One a bit to the side worked before.
        var (takeoff, landing) = Jumps(scene).Where(j => j.Takeoff.Z < j.Landing.Z && MathF.Abs(j.Takeoff.X - plain.Points[usual.Takeoff].X) is > 1 and < 3)
            .MinBy(j => MathF.Abs(j.Takeoff.X - 30));
        var worked = new WorkedJumps();
        Assert.True(worked.Worked(Zone, takeoff, landing, now));
        Assert.False(worked.Worked(Zone, takeoff, landing, now));

        var route = Route(scene, worked.In(Zone, now), from, to);
        Assert.Equal(takeoff, route.Points[Assert.Single(route.Transfers!).Takeoff]);

        // After it failed, all count the same again.
        Assert.True(worked.Failed(Zone, takeoff, landing));
        Assert.Equal(plain.Points, Route(scene, worked.In(Zone, now), from, to).Points);
    }

    [Fact]
    public void Untried_jumps_are_still_used()
    {
        var scene = TestScene.WithGap(30, 31.5f);
        Assert.True(Route(scene, ProvenJumps.None, new(30, 0, 20), new(30, 0, 42)).Found);
    }

    private static IEnumerable<(Vector3 Takeoff, Vector3 Landing)> Jumps(TestScene scene) => scene.World.Tiles.SelectMany(t =>
        Enumerable.Range(0, t.Transfers.Count).Where(i => t.Transfers.Kind[i] != TransferKind.Link).Select(i => (t.Transfers.Takeoff[i], t.Transfers.Landing[i])));

    [Fact]
    public void Worked_jumps_are_saved_and_clearing_trouble_keeps_them()
    {
        using (var memory = new TroubleMemory(File, now, e => throw e))
        {
            memory.Worked.Worked(Zone, new(1, 0, 1), new(1, 0, 4), now);
            Assert.Equal(0, memory.Count);
            memory.Clear();
            memory.Save(now);
        }
        using var again = new TroubleMemory(File, now, e => throw e);
        Assert.Equal(1, again.Worked.Count);
    }
}
