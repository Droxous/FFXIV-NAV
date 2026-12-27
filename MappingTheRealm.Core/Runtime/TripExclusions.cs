namespace MappingTheRealm.Runtime;

/// <summary>What failed on a trip and has to be left out when it is planned again, and how often that may happen.</summary>
public sealed class TripExclusions
{
    /// <summary>So many exits, warps, shards or aetherytes may fail before the trip does.</summary>
    public const int MostTransitions = 4;
    public const int MostPlans = 16;

    private readonly List<ulong> transitions = [];
    private ulong? arrival;

    public int Plans { get; private set; }

    public ulong[] Current => arrival is { } dive ? [.. transitions, dive] : [.. transitions];

    /// <returns>False when the trip has been planned too often already.</returns>
    public bool NextPlan() => Plans < MostPlans && ++Plans > 0;

    /// <returns>False when planning again would not help: too many failed, or this one was left out already.</returns>
    public bool Add(ulong transition)
    {
        if (transition == 0 || transitions.Count >= MostTransitions || transitions.Contains(transition)) return false;
        transitions.Add(transition);
        return true;
    }

    /// <summary>The way out of the water that was already taken.</summary>
    public void AddArrival(ulong transition) => arrival = transition;
}
