namespace MappingTheRealm.Runtime;

/// <summary>
/// For a move that finds no way while the map of a duty isn't finished. The jumps and the links between parts of the ground come
/// after the ground itself, so until then it only looks as if there was no way.
/// </summary>
public sealed class JumpWait
{
    /// <summary>A large map on a slow computer takes a few minutes. After that it ends as if the map was finished.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);
    /// <summary>The same for a move that may not jump, since the links are usually there early.</summary>
    public static readonly TimeSpan LimitWalking = TimeSpan.FromSeconds(30);
    /// <summary>Parts of the map come in all the time, and a search takes a while.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);

    private DateTime? began;
    private DateTime? searched;

    /// <summary>To be asked all the time after a search found nothing.</summary>
    /// <param name="building">Whether something is still missing on the map.</param>
    public bool Waits(bool building, bool jumps, DateTime now)
    {
        if (!building) return false;
        began ??= now;
        return now - began < (jumps ? Limit : LimitWalking);
    }

    /// <summary>Whether only the missing jumps are waited for. After that something closed may be the reason as well.</summary>
    public bool IsFirst(DateTime now) => now - began < LimitWalking;

    /// <summary>Whether it is time to search again while it waits.</summary>
    /// <param name="changed">Whether the map is another one than in the last search.</param>
    public bool SearchesAgain(bool changed, DateTime now)
    {
        searched ??= now;
        if (!changed || now - searched < Pause) return false;
        searched = null;
        return true;
    }

    /// <summary>It has found a way, so the next wait starts from the beginning.</summary>
    public void Reset() => (began, searched) = (null, null);
}
