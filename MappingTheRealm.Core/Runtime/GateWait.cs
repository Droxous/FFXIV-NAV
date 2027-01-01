namespace MappingTheRealm.Runtime;

/// <summary>
/// For a move in a duty whose goal is behind something closed. Decides when it walks up to a gate and how long it waits there.
/// </summary>
public sealed class GateWait
{
    /// <summary>How long nothing may happen. A fight doesn't count, since many gates open after it.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(12);
    /// <summary>
    /// The same once the duty has begun, without a gate to walk up to. Standing somewhere else rarely opens anything then.
    /// </summary>
    public static readonly TimeSpan LimitAway = TimeSpan.FromSeconds(4);
    /// <summary>The same when nothing in the duty is closed, so nothing can open either. Only long enough to notice what has just changed.</summary>
    public static readonly TimeSpan LimitOpen = TimeSpan.FromSeconds(1.5);
    /// <summary>So that no move walks back and forth between gates for ever.</summary>
    public const int MostApproaches = 20;

    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(1);

    private TimeSpan waited;
    private DateTime? last;
    private object? approached;
    private int approaches;
    private bool ignored;

    /// <summary>Whether <see cref="MayIgnore"/> was used up.</summary>
    public bool Ignored => ignored;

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
    /// <param name="begun">Whether the duty is known to have begun, so the ring at the entrance should be gone.</param>
    /// <param name="nothingClosed">Whether the map knows of nothing that could open.</param>
    /// <returns>True as long as it is worth waiting.</returns>
    public bool Waits(bool inCombat, DateTime now, bool begun = false, bool nothingClosed = false)
    {
        if (!inCombat && last is { } before && now > before) waited += now - before < LongestGap ? now - before : LongestGap;
        last = now;
        if (ignored || !begun) return waited < Limit;
        return waited < (nothingClosed ? LimitOpen : approaches == 0 ? LimitAway : Limit);
    }

    /// <summary>
    /// After waiting for nothing: whether to plan as if the gates were open. The game may tell of closed ones that nobody runs into.
    /// Only once for a move, and then it waits again until the map has changed.
    /// </summary>
    public bool MayIgnore()
    {
        if (ignored) return false;
        ignored = true;
        (waited, last) = (TimeSpan.Zero, null);
        return true;
    }

    /// <summary>It has found a way again, so the next wait starts from the beginning.</summary>
    public void Pause() => last = null;
}
