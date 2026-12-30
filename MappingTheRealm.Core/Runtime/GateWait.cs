namespace MappingTheRealm.Runtime;

/// <summary>
/// For a move in a duty whose goal is behind something closed. Decides when it walks up to a gate and how long it waits there.
/// </summary>
public sealed class GateWait
{
    /// <summary>How long nothing may happen. A fight doesn't count, since many gates open after it.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(12);
    /// <summary>So that no move walks back and forth between gates for ever.</summary>
    public const int MostApproaches = 20;

    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(1);

    private TimeSpan waited;
    private DateTime? last;
    private object? approached;
    private int approaches;

    /// <summary>Whether to walk up to a gate, which only helps once as long as nothing opens.</summary>
    /// <param name="collision">Another object whenever something opened or closed.</param>
    public bool MayApproach(object? collision) => approaches < MostApproaches && (approaches == 0 || !ReferenceEquals(approached, collision));

    public void Approach(object? collision)
    {
        approached = collision;
        approaches++;
        (waited, last) = (TimeSpan.Zero, null);
    }

    /// <summary>To be asked all the time while it waits.</summary>
    /// <returns>True as long as it is worth waiting.</returns>
    public bool Waits(bool inCombat, DateTime now)
    {
        if (!inCombat && last is { } before && now > before) waited += now - before < LongestGap ? now - before : LongestGap;
        last = now;
        return waited < Limit;
    }

    /// <summary>It has found a way again, so the next wait starts from the beginning.</summary>
    public void Pause() => last = null;
}
