namespace MappingTheRealm.Runtime;

/// <summary>
/// When to try something again that failed: soon at first, then less and less often, but never not at all.
/// Used from several threads. Times are in milliseconds.
/// </summary>
public sealed class RetryDelay
{
    private static readonly long[] Delays = [30_000, 120_000, 600_000];
    private readonly Lock gate = new();
    private int failures;
    private long next;

    /// <summary>The wait before the next attempt, in seconds.</summary>
    public long Failed(long now)
    {
        lock (gate)
        {
            var delay = Delays[Math.Min(failures++, Delays.Length - 1)];
            next = now + delay;
            return delay / 1000;
        }
    }

    public bool Ready(long now)
    {
        lock (gate) return failures == 0 || now >= next;
    }

    public void Reset()
    {
        lock (gate) failures = 0;
    }
}
