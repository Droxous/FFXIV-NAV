using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// Ends replanning that gets nowhere, such as when a door keeps opening and closing or the scene never stops changing.
/// Along a long way there can be many new routes, so only those in the same place count.
/// </summary>
public sealed class ReplanLimit
{
    private const float SamePlace = 3f;
    private const int Most = 10;
    private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(20);

    private readonly List<(Vector3 Position, int Count, DateTime First)> places = [];

    public void Reset() => places.Clear();

    /// <returns>Whether to plan again from here.</returns>
    public bool TryAgain(Vector3 position, DateTime now)
    {
        var index = places.FindIndex(p => Vector3.Distance(p.Position, position) <= SamePlace);
        if (index < 0)
        {
            places.Add((position, 1, now));
            return true;
        }
        var place = places[index];
        places[index] = place with { Count = place.Count + 1 };
        // A few quick changes in a row are normal while something loads.
        return place.Count < Most || now - place.First < Shortest;
    }
}
