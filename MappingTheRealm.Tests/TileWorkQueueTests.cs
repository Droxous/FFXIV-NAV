using System.Numerics;
using MappingTheRealm.Navigation.Terrain;
using Xunit;

namespace MappingTheRealm.Tests;

public class TileWorkQueueTests
{
    [Fact]
    public void Tile_that_failed_is_built_once_more_after_the_others()
    {
        var queue = new TileWorkQueue(0, 0, 1, 1, 64, Vector3.Zero);
        var taken = new List<(int X, int Z)>();
        while (queue.TryTake(false, out var tile, out var kind))
        {
            Assert.Equal(TileJob.Mesh, kind);
            taken.Add(tile);
            if (tile == (0, 0)) Assert.Equal(taken.Count == 1, queue.Retry(tile));
        }
        Assert.Equal(5, taken.Count);
        Assert.Equal([(0, 0), (0, 0)], (IEnumerable<(int, int)>)[taken[0], taken[4]]);
    }
}
