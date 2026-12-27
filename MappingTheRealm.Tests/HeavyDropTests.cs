using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Transfers;
using Xunit;

namespace MappingTheRealm.Tests;

public class HeavyDropTests
{
    [Fact]
    public void Costs_from_ten_yalms_on_and_more_with_the_health_lost()
    {
        Assert.Equal(0, HeavyDrop.Cost(9.9f));
        Assert.InRange(HeavyDrop.Cost(10), 12, 20);
        for (var depth = 10f; depth < 30; depth++) Assert.True(HeavyDrop.Cost(depth + 1) > HeavyDrop.Cost(depth));
    }

    [Fact]
    public void Walks_a_little_farther_rather_than_drop_deep()
    {
        Assert.Equal(12, Deepest(Route(12, ramp: true, avoid: false)), 0.5f);
        var walk = Route(12, ramp: true, avoid: true);
        // It may still leave the ramp at the side, near its end.
        Assert.InRange(Deepest(walk), 0, HeavyDrop.Height);
        Assert.InRange(walk.Length, 30, 45);
    }

    [Fact]
    public void Still_drops_where_it_is_the_only_way() =>
        Assert.Equal(12, Deepest(Route(12, ramp: false, avoid: true)), 0.5f);

    [Fact]
    public void Drops_that_cost_nothing_stay_as_they_were() =>
        Assert.Equal(8, Deepest(Route(8, ramp: true, avoid: true)), 0.5f);

    private static float Deepest(GroundPath path)
    {
        Assert.True(path.Found);
        return (path.Transfers ?? []).Select(t => path.Points[t.Takeoff].Y - path.Points[t.Takeoff + 1].Y).DefaultIfEmpty().Max();
    }

    private static GroundPath Route(float height, bool ramp, bool avoid)
    {
        var scene = TestScene.WithCliff(height, ramp);
        var (from, to) = (new Vector3(46, height, 20), new Vector3(46, 0, 50));
        return new PolyanyaSearch(3000000) { AvoidHeavyDrops = avoid }
            .Find(scene.World, from, scene.Locator.Locate(from), to, scene.Locator.Locate(to));
    }
}
