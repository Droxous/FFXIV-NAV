using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class BuiltZonesTests : IDisposable
{
    private const uint Zone = 145;
    private const string Version = "2.5 game jumps";
    private readonly string folder = Directory.CreateTempSubdirectory("zones").FullName;
    private string Record => Path.Combine(folder, "built-zones.json");
    private string[] Map => [Path.Combine(folder, "a.navmesh"), Path.Combine(folder, "a.ground"), Path.Combine(folder, "a.groundjumps")];

    public BuiltZonesTests()
    {
        File.WriteAllText(Map[0], "flight");
        File.WriteAllText(Map[1], "ground");
    }

    public void Dispose() => Directory.Delete(folder, true);

    private void Build()
    {
        using var zones = new BuiltZones(Record);
        zones.Add(Zone, Version, Map);
    }

    private bool Known(uint zone = Zone, string version = Version)
    {
        using var zones = new BuiltZones(Record);
        return zones.Has(zone, version, Map);
    }

    [Fact]
    public void IsKnownAfterARestart()
    {
        Assert.False(Known());
        Build();
        Assert.True(Known());
        Assert.False(Known(zone: 146));
    }

    [Fact]
    public void ANewVersionIsCheckedAgain()
    {
        Build();
        Assert.False(Known(version: "2.5 newer game jumps"));
    }

    [Fact]
    public void AChangedOrMissingFileIsCheckedAgain()
    {
        Build();
        File.WriteAllText(Map[1], "ground, only half of it");
        Assert.False(Known());
        Build();
        Assert.True(Known());
        File.Delete(Map[0]);
        Assert.False(Known());
        Build();
        File.WriteAllText(Map[2], "jumps");
        Assert.False(Known());
    }

    [Fact]
    public void ABrokenRecordStartsOver()
    {
        File.WriteAllText(Record, "{ \"Zones\": { \"145\"");
        Assert.False(Known());
        Build();
        Assert.True(Known());
    }
}
