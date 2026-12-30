using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class SavedFileTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("saved").FullName;
    private string FilePath => Path.Combine(folder, "enemies.json");
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void Everything_is_saved_when_the_computer_has_no_time_for_the_background()
    {
        // Keeps every thread of the pool busy, and as many more as it would add in the meantime.
        using var release = new ManualResetEventSlim();
        ThreadPool.GetMinThreads(out var threads, out _);
        var busy = Enumerable.Range(0, threads + 30).Select(_ => Task.Run(release.Wait)).ToArray();
        try
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 1; i <= 3; i++)
            {
                using var zones = new BuiltZones(FilePath);
                File.WriteAllText(Path.Combine(folder, $"{i}.map"), "map");
                zones.Add((uint)i, "1", [Path.Combine(folder, $"{i}.map")]);
            }
            Assert.InRange(time.Elapsed.TotalSeconds, 0, 3);
            using var again = new BuiltZones(FilePath);
            for (var i = 1; i <= 3; i++) Assert.True(again.Has((uint)i, "1", [Path.Combine(folder, $"{i}.map")]));
        }
        finally
        {
            release.Set();
            Task.WaitAll(busy);
        }
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }
}
