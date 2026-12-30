using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>A place where characters get stuck on something that the map does not show.</summary>
public readonly record struct KnownPlace(uint Zone, Vector3 Center);

/// <summary>
/// Places that come with the plugin, so that nobody has to find them again. They are only here after problem reports showed
/// several times stuck there with nothing in the map to explain it. A place is dropped for good once the character walks through it.
/// </summary>
public static class KnownTrouble
{
    public static IReadOnlyList<KnownPlace> Places { get; } =
    [
        // Something low, 52 times in one night.
        new(140, new(57.8f, 17.5f, 92.8f)),
        // Nothing in the loaded collision, 5 times on one way.
        new(138, new(740.4f, 40.8f, 374.2f)),
        // Something low in Ul'dah, 4 times.
        new(130, new(-124.1f, 4.1f, -103.5f)),
    ];
}
