using System.Diagnostics;
using System.Numerics;
using MappingTheRealm.Navigation.NavVolume;
using MappingTheRealm.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace MappingTheRealm.Tests;

public sealed class FlightRegionTests(ITestOutputHelper output)
{
    [Fact]
    public void Knows_what_is_connected_once_it_has_seen_it()
    {
        var regions = new FlightRegions();
        Assert.Null(regions.Connected(1, 2, out _));
        HashSet<ulong> room = [1, 2, 3];
        regions.Add(room);
        Assert.True(regions.Connected(1, 2, out _));
        Assert.False(regions.Connected(1, 9, out var inside));
        Assert.Same(room, inside);
        Assert.False(regions.Connected(9, 1, out _));
        Assert.Null(regions.Connected(8, 9, out _));
        regions.Add([3, 2, 1]);
        regions.Add([]);
        Assert.Equal(1, regions.Count);
        for (var i = 0ul; i < 100; i++) regions.Add([100 + i]);
        Assert.Equal(32, regions.Count);
        Assert.False(regions.Connected(199, 9, out _));
    }

    [Fact]
    public void Searches_into_a_closed_room_end_at_once_after_the_first()
    {
        // A closed room in the middle of an open sky.
        var volume = Volume();
        VoxelPathfind Search() => new(volume, null, null, null, new Random(0), static (_, _) => { });
        var (outside, seconds) = (volume.FindLeafVoxel(new(10, 30, 10)), new List<double>());
        Assert.True(outside.empty);
        foreach (var x in new[] { 124f, 128, 132, 126, 130 })
        {
            var goal = volume.FindLeafVoxel(new(x, 20, 128));
            Assert.True(goal.empty);
            var watch = Stopwatch.StartNew();
            Assert.NotNull(Search().IsolatedGoal(outside.voxel, goal.voxel, 64 * 1024));
            seconds.Add(watch.Elapsed.TotalMilliseconds);
            // Inside, and outside, there is a way.
            Assert.Null(Search().IsolatedGoal(volume.FindLeafVoxel(new(120, 20, 120)).voxel, goal.voxel, 64 * 1024));
        }
        Assert.Null(Search().IsolatedGoal(outside.voxel, volume.FindLeafVoxel(new(240, 30, 240)).voxel, 64 * 1024));
        output.WriteLine(string.Join(", ", seconds.Select(s => $"{s:F2} ms")));
        Assert.True(seconds.Skip(1).Max() < seconds[0] + 5);
    }

    [Fact]
    public void Finds_a_flight_outside_and_gives_up_soon_on_one_into_the_room()
    {
        var volume = Volume();
        VoxelPathfind Search() => new(volume, null, null, null, new Random(0), static (_, _) => { });
        Vector3 from = new(10, 30, 10), over = new(240, 30, 240), inside = new(128, 20, 128);
        List<double> times = [];
        int Fly(Vector3 to)
        {
            var watch = Stopwatch.StartNew();
            var path = Search().FindPath(volume.FindLeafVoxel(from).voxel, volume.FindLeafVoxel(to).voxel, from, to, true, false, default);
            times.Add(watch.Elapsed.TotalMilliseconds);
            return path.Count > 0 && Vector3.Distance(path[^1].p, to) < 0.5f ? path.Count : 0;
        }
        Assert.True(Fly(over) > 0);
        Assert.Equal(0, Fly(inside));
        Assert.Equal(0, Fly(inside));
        // What it learned about the room does not get in the way of other flights.
        Assert.True(Fly(over) > 0);
        output.WriteLine(string.Join(", ", times.Select(t => $"{t:F1} ms")));
        Assert.True(times[2] < times[1] / 2);
    }

    /// <summary>Open air of 256 yalms with a closed box from 112 to 144, and 8 to 40 high, in cells of one yalm.</summary>
    private static VoxelMap Volume()
    {
        var volume = new VoxelMap(new(0), new(256), [4, 16, 4]);
        for (var tileX = 0; tileX < 4; tileX++)
            for (var tileZ = 0; tileZ < 4; tileZ++)
            {
                var column = volume.CreateColumn();
                for (var x = 0; x < 64; x++)
                    for (var z = 0; z < 64; z++)
                    {
                        var (wx, wz) = (64 * tileX + x, 64 * tileZ + z);
                        if (wx is < 112 or > 144 || wz is < 112 or > 144) continue;
                        if (wx is 112 or 144 || wz is 112 or 144) column.AddSpan(x, z, 8, 40);
                        else
                        {
                            column.AddSpan(x, z, 8, 8);
                            column.AddSpan(x, z, 40, 40);
                        }
                    }
                volume.Build(column, tileX, tileZ);
            }
        return volume;
    }
}
