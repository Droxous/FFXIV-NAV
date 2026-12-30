using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>An aetheryte the character can teleport to.</summary>
public readonly record struct TeleportChoice(uint Id, uint Territory, Vector3 Position, uint Fare);

/// <summary>
/// Notices that a trip as a whole does not get anywhere, whatever is tried in each place. Getting anywhere means to come
/// to ground where it has not been on this trip, or to finish a step. It goes on counting when whoever asked for the trip
/// asks for the same one again.
/// </summary>
public sealed class TripWatch
{
    /// <summary>After so many seconds without getting anywhere, only starting over from an aetheryte is left.</summary>
    public const float Limit = 180;
    /// <summary>So often it starts over on the way to one destination, within <see cref="Remembered"/>.</summary>
    public const int MostRestarts = 2;
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SameTrip = TimeSpan.FromMinutes(2);
    private const float LongestPause = 30;
    private const float LongestFrame = 1;
    private const float Cell = 12;
    private const float Floor = 6;
    private const float AtAetheryte = 30;

    private readonly HashSet<(uint Zone, int X, int Y, int Z)> visited = [];
    private readonly List<(string Destination, uint Aetheryte, DateTime At)> restarts = [];
    private string? destination;
    private int step = -1;
    private DateTime seen;

    /// <summary>How long it has not got anywhere.</summary>
    public float Seconds { get; private set; }
    public bool Stalled => Seconds >= Limit;

    /// <summary>A trip starts, maybe the same one again.</summary>
    public void Begin(string to, DateTime now)
    {
        step = -1;
        if (to == destination && now >= seen && now - seen <= SameTrip) Seconds += MathF.Min((float)(now - seen).TotalSeconds, LongestPause);
        else
        {
            visited.Clear();
            Seconds = 0;
        }
        (destination, seen) = (to, now);
    }

    /// <summary>Follows the character while a trip runs.</summary>
    /// <param name="counts">Whether it should be moving now, so not while it waits for a map, a fight or a cutscene.</param>
    public void Observe(uint zone, Vector3 position, int current, bool counts, float seconds, DateTime now)
    {
        if (destination == null) return;
        seen = now;
        var somewhere = visited.Add((zone, Tile(position.X, Cell), Tile(position.Y, Floor), Tile(position.Z, Cell)));
        // The first step of a new plan is no progress by itself.
        if (somewhere || current > step && step >= 0) Seconds = 0;
        else if (counts) Seconds += Math.Clamp(seconds, 0, LongestFrame);
        step = current;

        static int Tile(float value, float size) => (int)MathF.Floor(value / size);
    }

    public void Arrived()
    {
        destination = null;
        Seconds = 0;
        visited.Clear();
    }

    /// <summary>
    /// Where to start over: the aetheryte closest to the goal, or without one in that zone the one closest to the character.
    /// Every one is used once, and null means that nothing is left to try.
    /// </summary>
    /// <param name="usable">The aetherytes that are attuned, allowed and affordable.</param>
    public TeleportChoice? Restart(IEnumerable<TeleportChoice> usable, uint zone, Vector3 position, uint goalZone, Vector3? goal, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(usable);
        if (destination is not { } to) return null;
        restarts.RemoveAll(r => now - r.At > Remembered || r.At > now);
        var before = restarts.Where(r => r.Destination == to).Select(r => r.Aetheryte).ToHashSet();
        // Whatever comes of it, the next one needs the full time again.
        Seconds = 0;
        visited.Clear();
        step = -1;
        if (before.Count >= MostRestarts) return null;
        var found = usable.Where(a => !before.Contains(a.Id) && (a.Territory == goalZone || a.Territory == zone) &&
                !(a.Territory == zone && Vector3.Distance(a.Position, position) <= AtAetheryte))
            .OrderBy(a => a.Territory == goalZone ? 0 : 1)
            .ThenBy(a => a.Territory != goalZone ? Vector3.Distance(a.Position, position)
                : goal is { } target ? Vector3.Distance(a.Position, target) : a.Fare)
            .Select(a => (TeleportChoice?)a).FirstOrDefault();
        if (found is { } choice) restarts.Add((to, choice.Id, now));
        return found;
    }
}
