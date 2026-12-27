namespace MappingTheRealm.Runtime;

/// <summary>Says when to load a map again that failed to load: soon at first, then every ten minutes.</summary>
public sealed class LoadRetry
{
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(3);

    private string key = "";
    private int tries;
    private DateTime? due;

    public int Tries => tries;

    /// <param name="map">What is to be loaded. Another one starts from the beginning.</param>
    /// <param name="later">Loading would get in the way right now, so the next try waits.</param>
    /// <returns>True once when it is time for the next try.</returns>
    public bool Due(string map, bool failed, bool loaded, DateTime now, bool later = false)
    {
        if (map != key || loaded) (key, tries, due) = (map, 0, null);
        if (!failed || map.Length == 0)
        {
            due = null;
            return false;
        }
        due ??= now + Waits[Math.Min(tries, Waits.Length - 1)];
        if (now < due || later) return false;
        tries++;
        due = null;
        return true;
    }

    /// <summary>Whether a map that just failed to load gets its next try so soon that waiting for it makes sense.</summary>
    public bool Soon(string map, DateTime now) =>
        map.Length > 0 && (map != key || (due ?? now + Waits[Math.Min(tries, Waits.Length - 1)]) - now <= LongestWait);
}
