using System.Globalization;

namespace MappingTheRealm.Runtime;

/// <summary>Zones whose map is complete on disk, so that nobody has to read a whole zone only to find that out.</summary>
public sealed class BuiltZones : IDisposable
{
    private sealed record Saved(Dictionary<uint, string>? Zones);

    private readonly SavedFile<Saved> file;
    private readonly Dictionary<uint, string> zones = [];

    /// <param name="report">Called for a file that cannot be read or written, possibly on another thread.</param>
    public BuiltZones(string? file, Action<Exception>? report = null)
    {
        this.file = new(file, report);
        this.file.Load(saved =>
        {
            foreach (var (zone, state) in saved.Zones ?? []) zones[zone] = state;
        }, zones.Clear);
    }

    /// <param name="version">Everything a map depends on besides its files.</param>
    /// <param name="files">The files of the map. Any change to one of them means checking the zone again.</param>
    public bool Has(uint zone, string version, IReadOnlyList<string> files) =>
        zones.TryGetValue(zone, out var known) && known == State(version, files);

    public void Add(uint zone, string version, IReadOnlyList<string> files)
    {
        zones[zone] = State(version, files);
        file.Save(new(new(zones)));
    }

    private static string State(string version, IReadOnlyList<string> files) => string.Join('|', files.Select(static path =>
    {
        var info = new FileInfo(path);
        return info.Exists ? string.Create(CultureInfo.InvariantCulture, $"{info.Length}:{info.LastWriteTimeUtc.Ticks}") : "-";
    }).Prepend(version));

    public void Dispose() => file.Dispose();
}
