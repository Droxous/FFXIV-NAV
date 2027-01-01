using System.Numerics;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class GateTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Vector3 From = new(32, 0, 10);
    private static readonly Vector3 To = new(32, 0, 50);
    private static readonly Block[] Wall = [new(2, 30, 29.5f, 30.5f), new(34, 62, 29.5f, 30.5f)];
    private static readonly Block Door = new(30, 34, 29.5f, 30.5f);
    private static readonly GroundRoutes.Gate Gate = new(7, new(32, 2, 30), new(2, 2, 0.5f), Quaternion.Identity);

    private static (ulong Id, Vector3 Point)[] Approaches(TestScene scene, Vector3 from) =>
        [.. GroundRoutes.GateApproaches(scene.World, scene.Locator, from, To, [Gate], default)];

    private static string Explain(TestScene scene, Vector3 to, params GroundRoutes.Gate[] closed) =>
        GroundRoutes.ExplainNoWalk(scene.World, scene.Locator, From, to, closed);

    [Fact]
    public void A_way_that_a_gate_closes_leads_up_to_the_gate_and_on_when_it_is_open()
    {
        var closed = new TestScene([.. Wall, Door]);
        Assert.Null(closed.Route(From, To));
        var (id, point) = Assert.Single(Approaches(closed, From));
        Assert.Equal(7ul, id);
        Assert.InRange(point.Z, 25, 29);
        Assert.NotNull(closed.Route(From, point));
        // Someone who already stands there has to wait.
        Assert.Empty(Approaches(closed, point));

        var open = new TestScene(Wall);
        Assert.NotNull(open.Route(point, To));
        Assert.Empty(Approaches(open, From));
    }

    [Fact]
    public void It_tells_why_there_is_no_way()
    {
        var closed = new TestScene([.. Wall, Door]);
        Assert.Contains("Closed gates on the map: 1, the nearest 20 yalms away", Explain(closed, To, Gate));
        Assert.Contains("no closed gate", Explain(closed, To));
        var gap = System.Text.RegularExpressions.Regex.Match(Explain(closed, To), @"ends at <[^,]+, [^,]+, ([\d.]+)> and goes on at <[^,]+, [^,]+, ([\d.]+)>");
        Assert.InRange(float.Parse(gap.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 28, 29.6f);
        Assert.InRange(float.Parse(gap.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 30.4f, 32);
        Assert.Contains("no ground at the target", Explain(closed, new(200, 0, 200), Gate));
        Assert.Contains("something on it is in the way", Explain(new TestScene(Wall), To));
    }

    [Fact]
    public void It_waits_for_a_while_and_a_fight_does_not_count()
    {
        var wait = new GateWait();
        var now = Start;
        for (var i = 0; i < 600; i++) Assert.True(wait.Waits(true, now += TimeSpan.FromSeconds(0.1)));
        var calm = 0;
        while (wait.Waits(false, now += TimeSpan.FromSeconds(0.1))) calm++;
        Assert.InRange(calm / 10.0, GateWait.Limit.TotalSeconds - 1, GateWait.Limit.TotalSeconds + 1);
    }

    [Fact]
    public void It_ignores_the_gates_once_and_then_waits_for_the_new_map()
    {
        var wait = new GateWait();
        var now = Start;
        while (wait.Waits(false, now += TimeSpan.FromSeconds(0.1))) { }
        Assert.True(wait.MayIgnore());
        var calm = 0;
        while (wait.Waits(false, now += TimeSpan.FromSeconds(0.1))) calm++;
        Assert.InRange(calm / 10.0, GateWait.Limit.TotalSeconds - 1, GateWait.Limit.TotalSeconds + 1);
        Assert.False(wait.MayIgnore());
    }

    private static readonly IgnoredGates.Gate Turned = new(1, new(32, 2, 30), new(4, 2, 0.5f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2));

    [Fact]
    public void A_gate_is_left_out_until_it_was_open()
    {
        var gates = new IgnoredGates();
        Assert.False(gates.LeavesOut(1, true));
        Assert.True(gates.Add(Turned));
        Assert.False(gates.Add(Turned));
        Assert.True(gates.LeavesOut(1, true));
        Assert.True(gates.LeavesOut(1, null));
        Assert.False(gates.LeavesOut(2, true));
        Assert.False(gates.LeavesOut(1, false));
        Assert.False(gates.LeavesOut(1, true));
        Assert.True(gates.Add(Turned));
    }

    [Fact]
    public void A_gate_that_stops_the_character_twice_stays_on_the_map()
    {
        var gates = new IgnoredGates();
        gates.Add(Turned);
        gates.Add(new(2, new(32, 2, 60), Vector3.One, Quaternion.Identity));
        // It is turned, so it is thin along X.
        Assert.False(gates.StoppedAt(new(29, 1, 30)));
        Assert.True(gates.StoppedAt(new(30.5f, 1, 33)));
        Assert.False(gates.LeavesOut(1, true));
        Assert.True(gates.LeavesOut(2, true));
        // The first time it may have been something else there.
        Assert.True(gates.Add(Turned));
        Assert.True(gates.LeavesOut(1, true));
        Assert.True(gates.StoppedAt(new(30.5f, 1, 33)));
        Assert.False(gates.LeavesOut(1, true));
        Assert.False(gates.Add(Turned));
        gates.Clear();
        Assert.True(gates.Add(Turned));
    }

    [Fact]
    public void Once_the_duty_has_begun_it_waits_longer_only_at_a_gate()
    {
        Assert.InRange(Waited(new()), GateWait.LimitAway.TotalSeconds - 1, GateWait.LimitAway.TotalSeconds + 1);
        var atGate = new GateWait();
        atGate.Approach(new());
        Assert.InRange(Waited(atGate), GateWait.Limit.TotalSeconds - 1, GateWait.Limit.TotalSeconds + 1);

    }

    [Fact]
    public void It_does_not_wait_long_when_nothing_is_closed()
    {
        Assert.InRange(Waited(new(), nothingClosed: true), 1, 2);
        // The ring at the entrance is not on every map.
        var wait = new GateWait();
        Assert.True(wait.Waits(false, Start, nothingClosed: true));
        Assert.True(wait.Waits(false, Start.AddSeconds(1), nothingClosed: true));
        Assert.True(wait.Waits(false, Start.AddSeconds(2), nothingClosed: true));
        Assert.True(wait.Waits(false, Start.AddSeconds(3), nothingClosed: true));
    }

    private static double Waited(GateWait wait, bool nothingClosed = false)
    {
        var calm = 0;
        for (var now = Start; wait.Waits(false, now += TimeSpan.FromSeconds(0.1), begun: true, nothingClosed);) calm++;
        return calm / 10.0;
    }

    [Fact]
    public void Walking_between_two_waits_does_not_count()
    {
        var wait = new GateWait();
        wait.Waits(false, Start);
        wait.Pause();
        Assert.True(wait.Waits(false, Start.AddHours(1)));
        Assert.True(wait.Waits(false, Start.AddHours(1).AddSeconds(0.9)));
    }

    [Fact]
    public void It_walks_up_to_another_gate_only_after_something_opened_and_not_for_ever()
    {
        var wait = new GateWait();
        var scene = new object();
        Assert.True(wait.MayApproach(scene));
        wait.Approach(scene);
        Assert.False(wait.MayApproach(scene));
        var times = 1;
        for (; times < 1000 && wait.MayApproach(scene = new()); times++) wait.Approach(scene);
        Assert.Equal(GateWait.MostApproaches, times);
    }
}
