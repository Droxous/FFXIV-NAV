namespace MappingTheRealm.Runtime;

/// <summary>
/// The calls this plugin answers under the names of the original plugin. When the original unloads, it removes whoever
/// answers them, so they have to be registered once more. While it runs, it is left alone.
/// </summary>
internal sealed class SharedEndpoints
{
    private readonly object sync = new();
    private readonly List<Action> endpoints = [];
    private bool originalRan;

    internal int Count { get { lock (sync) return endpoints.Count; } }

    /// <returns>To be called when the call is not answered any more.</returns>
    internal Action Add(Action register, Action unregister)
    {
        lock (sync)
        {
            register();
            endpoints.Add(register);
        }
        return () =>
        {
            lock (sync)
            {
                endpoints.Remove(register);
                unregister();
            }
        };
    }

    /// <returns>True when the original has just stopped running.</returns>
    internal bool Observe(bool originalRuns)
    {
        var gone = originalRan && !originalRuns;
        originalRan = originalRuns;
        return gone;
    }

    internal void Renew()
    {
        lock (sync)
            foreach (var register in endpoints)
                register();
    }
}
