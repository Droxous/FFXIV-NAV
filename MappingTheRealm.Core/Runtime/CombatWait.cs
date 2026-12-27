namespace MappingTheRealm.Runtime;

/// <summary>Limits how long a step of a trip waits for a fight to end, all its fights together.</summary>
public sealed class CombatWait
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(1);

    private TimeSpan waited;
    private DateTime? last;

    /// <summary>Another step.</summary>
    public void Reset() => (waited, last) = (TimeSpan.Zero, null);

    /// <summary>To be asked all the time, whether in a fight or not.</summary>
    /// <returns>True as long as it is worth waiting.</returns>
    public bool Waits(bool inCombat, DateTime now)
    {
        if (inCombat && last is { } before && now > before) waited += now - before < LongestGap ? now - before : LongestGap;
        last = inCombat ? now : null;
        return inCombat && waited < Limit;
    }
}

public enum MountChoice { Mount, Wait, Walk }

/// <summary>
/// Decides about the mount on one leg of a trip while monsters interfere. Nobody can mount during a fight, so a leg on the
/// ground goes on by foot at once. A flight has to wait, since there is often no way on foot.
/// </summary>
public sealed class LegMount
{
    public const int MostTries = 3;
    private static readonly TimeSpan Calm = TimeSpan.FromSeconds(2);

    private readonly CombatWait fight = new();
    private DateTime? calmSince;
    private int tries;
    private bool rode;

    /// <summary>How the leg was meant to be travelled before a fight made the character walk.</summary>
    private uint? wanted;

    public void Reset()
    {
        fight.Reset();
        (calmSince, tries, rode, wanted) = (null, 0, false, null);
    }

    public MountChoice Choose(bool inCombat, bool flight, DateTime now)
    {
        var waits = fight.Waits(inCombat, now);
        return !inCombat ? MountChoice.Mount : flight && waits ? MountChoice.Wait : MountChoice.Walk;
    }

    /// <summary>The leg goes on by foot because of a fight.</summary>
    public void Walks(uint movement) => wanted = movement;

    /// <returns>True when a fight took the mount away, once each time.</returns>
    public bool Lost(bool mounted, bool inCombat)
    {
        if (mounted)
        {
            rode = true;
            return false;
        }
        if (!rode || !inCombat) return false;
        rode = false;
        return true;
    }

    /// <summary>Counts another attempt with the mount. False after too many.</summary>
    public bool TryAgain() => tries < MostTries && ++tries > 0;

    /// <summary>The way to go on once the fight has been over for a moment, or null to go on as it is.</summary>
    /// <param name="worthIt">Whether the rest of the leg is long enough, and mounting is possible here.</param>
    public uint? Again(bool inCombat, bool worthIt, DateTime now)
    {
        if (inCombat) calmSince = null;
        else calmSince ??= now;
        if (wanted is not { } movement || !worthIt || calmSince is not { } since || now - since < Calm || !TryAgain()) return null;
        wanted = null;
        return movement;
    }
}
