using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory().FullName;
    private string Path => System.IO.Path.Combine(directory, "config.json");

    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void Writing_replaces_the_file_and_leaves_nothing_else()
    {
        var file = new SettingsFile(Path);
        file.Write("a longer text");
        file.Write("short");
        Assert.Equal("short", File.ReadAllText(Path));
        Assert.Equal([Path], Directory.GetFiles(directory));
    }

    [Fact]
    public void A_failed_write_keeps_the_old_file()
    {
        new SettingsFile(Path).Write("old");
        // A folder in the way of the temporary file.
        Directory.CreateDirectory($"{Path}.{Environment.ProcessId}.tmp");
        Assert.ThrowsAny<Exception>(() => new SettingsFile(Path).Write("new"));
        Assert.Equal("old", File.ReadAllText(Path));
    }

    [Fact]
    public void An_unreadable_file_is_kept_once()
    {
        File.WriteAllText(Path, "{ half a fi");
        var file = new SettingsFile(Path) { Unreadable = true };
        file.Write("defaults");
        file.Write("changed");
        Assert.Equal("{ half a fi", File.ReadAllText(file.Copy));
        Assert.Equal("changed", File.ReadAllText(Path));
    }

    [Theory]
    [InlineData(5f, 5f)]
    [InlineData(-3f, 1f)]
    [InlineData(1e9f, 30f)]
    [InlineData(float.PositiveInfinity, 30f)]
    [InlineData(float.NaN, 9f)]
    public void Numbers_stay_in_range(float value, float expected) =>
        Assert.Equal(expected, SettingsFile.Limit(value, 1f, 30f, 9f));
}
