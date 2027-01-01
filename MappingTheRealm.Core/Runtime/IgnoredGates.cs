using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// Things of a duty that the game calls closed, but that are left out of the map because nothing opened for a long time.
/// One that turns out to be closed counts again, and after the second time it does so for good: the first time something else
/// next to it may have been in the way.
/// </summary>
public sealed class IgnoredGates
{
    /// <summary>How close to one the character has to get stuck for it to be the reason.</summary>
    public const float Touching = 1.5f;

    /// <param name="Half">Half of its size along its own axes.</param>
    public readonly record struct Gate(ulong Id, Vector3 Center, Vector3 Half, Quaternion Rotation);

    private readonly Dictionary<ulong, Gate> gates = [];
    private readonly HashSet<ulong> met = [];
    private readonly HashSet<ulong> closed = [];

    public int Count => gates.Count;

    /// <returns>Whether it is left out from now on and was not before.</returns>
    public bool Add(in Gate gate) => !closed.Contains(gate.Id) && gates.TryAdd(gate.Id, gate);

    /// <summary>Whether to leave it out. One that has been open since then counts again.</summary>
    /// <param name="active">What the game says about it now, or null when it doesn't say anything.</param>
    public bool LeavesOut(ulong id, bool? active) => active == false ? gates.Remove(id) && false : gates.ContainsKey(id);

    /// <summary>The character got stuck. Whatever is left out there may stand in the way, so it is on the map again.</summary>
    /// <returns>Whether there was something.</returns>
    public bool StoppedAt(Vector3 position)
    {
        var there = gates.Values.Where(gate => Touches(gate, position)).Select(gate => gate.Id).ToArray();
        foreach (var id in there)
        {
            gates.Remove(id);
            if (!met.Add(id)) closed.Add(id);
        }
        return there.Length != 0;
    }

    public void Clear()
    {
        gates.Clear();
        met.Clear();
        closed.Clear();
    }

    private static bool Touches(in Gate gate, Vector3 position)
    {
        var local = Vector3.Abs(Vector3.Transform(position - gate.Center, Quaternion.Conjugate(gate.Rotation)));
        var reach = Vector3.Abs(gate.Half) + new Vector3(Touching);
        return local.X <= reach.X && local.Y <= reach.Y && local.Z <= reach.Z;
    }
}
