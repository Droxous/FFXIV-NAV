using System.Diagnostics;

namespace MappingTheRealm.Runtime;

/// <summary>One part of planning, and how much time went into it.</summary>
public readonly record struct PlanningPart(string Name, float Seconds, int Times);

/// <summary>
/// Knows which part of planning a trip is running and how long each part took. The parts report themselves with
/// <see cref="Part"/>, wherever they are called from.
/// </summary>
public sealed class PlanningWatch
{
    private static readonly AsyncLocal<Step?> Current = new();
    private const int Most = 8;

    private readonly object gate = new();
    private readonly Dictionary<string, (double Seconds, int Times)> done = [];
    private readonly List<Step> running = [];
    private readonly long started = Stopwatch.GetTimestamp();

    /// <summary>All the time, also while it waits for the map.</summary>
    public float Seconds => (float)Stopwatch.GetElapsedTime(started).TotalSeconds;

    /// <summary>Marks a part of planning until it is disposed. Null when nobody watches.</summary>
    public static IDisposable? Part(string name) => Current.Value is { } parent ? new Step(parent.Watch, parent, name) : null;

    private sealed class Step : IDisposable
    {
        internal readonly PlanningWatch Watch;
        internal readonly string? Name;
        internal readonly long Began = Stopwatch.GetTimestamp();
        private readonly Step? parent;

        internal Step(PlanningWatch watch, Step? parent, string? name)
        {
            Watch = watch;
            this.parent = parent;
            Name = parent?.Name == null ? name : $"{parent.Name}, {name}";
            Current.Value = this;
            if (name == null) return;
            lock (watch.gate) watch.running.Add(this);
        }

        public void Dispose()
        {
            if (ReferenceEquals(Current.Value, this)) Current.Value = parent;
            lock (Watch.gate)
            {
                if (Name == null || !Watch.running.Remove(this)) return;
                var (seconds, times) = Watch.done.GetValueOrDefault(Name);
                Watch.done[Name] = (seconds + Stopwatch.GetElapsedTime(Began).TotalSeconds, times + 1);
            }
        }
    }

    /// <summary>The part that started last and is not finished yet.</summary>
    public PlanningPart? Running
    {
        get
        {
            lock (gate)
                return running.Count == 0 ? null
                    : new(running[^1].Name!, (float)Stopwatch.GetElapsedTime(running[^1].Began).TotalSeconds, 1);
        }
    }

    private const float WorthShowing = 3;

    /// <summary>What planning is doing, for the player to read. Null as long as it is quick.</summary>
    /// <param name="mapProgress">How much of the map of the zone is done, when planning waits for it.</param>
    public static string? Describe(string? part, float seconds, float? mapProgress = null)
    {
        if (seconds < WorthShowing) return null;
        // Only the innermost part. The names say from the outside in where it is.
        var what = mapProgress is { } done ? FormattableString.Invariant($"waiting for the map of the zone ({Math.Clamp(done, 0, 1) * 100:F0}%)")
            : string.IsNullOrEmpty(part) ? "comparing ways" : part[(part.LastIndexOf(", ", StringComparison.Ordinal) is >= 0 and var at ? at + 2 : 0)..];
        return FormattableString.Invariant($"{char.ToUpperInvariant(what[0])}{what[1..]}, {seconds:F0} s");
    }

    /// <summary>The parts that took the most time, also those that still run.</summary>
    public PlanningPart[] Parts()
    {
        lock (gate)
        {
            var all = new Dictionary<string, (double Seconds, int Times)>(done);
            foreach (var step in running)
            {
                var (seconds, times) = all.GetValueOrDefault(step.Name!);
                all[step.Name!] = (seconds + Stopwatch.GetElapsedTime(step.Began).TotalSeconds, times + 1);
            }
            return [.. all.Select(p => new PlanningPart(p.Key, (float)p.Value.Seconds, p.Value.Times)).OrderByDescending(p => p.Seconds).Take(Most)];
        }
    }

    /// <summary>
    /// Runs planning with a limit. It also comes back when something in there does not react to being cancelled.
    /// </summary>
    /// <param name="tick">Called again and again meanwhile. Returns whether the time counts, so not while it waits for a map being built.</param>
    /// <param name="grace">How long to wait for the work to end after it was cancelled.</param>
    /// <returns>Whether it finished, and the result if so.</returns>
    public async Task<(bool Finished, T? Result)> RunAsync<T>(Func<CancellationToken, Task<T>> work, TimeSpan limit, Func<Task<bool>> tick,
        CancellationToken cancel, TimeSpan? interval = null, TimeSpan? grace = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(tick);
        cancel.ThrowIfCancellationRequested();
        var every = interval ?? TimeSpan.FromMilliseconds(250);
        var patience = grace ?? TimeSpan.FromSeconds(3);
        var limited = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var task = Watched(work, limited.Token);
        try
        {
            var counted = TimeSpan.Zero;
            while (!task.IsCompleted && !cancel.IsCancellationRequested)
            {
                var began = Stopwatch.GetTimestamp();
                using (var wake = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    await Task.WhenAny(task, Task.Delay(every, wake.Token)).ConfigureAwait(false);
                    await wake.CancelAsync().ConfigureAwait(false);
                }
                if (task.IsCompleted || cancel.IsCancellationRequested) break;
                var counts = await tick().WaitAsync(cancel).ConfigureAwait(false);
                // A loading hitch is not time spent on planning.
                var passed = Stopwatch.GetElapsedTime(began);
                if (counts) counted += passed < 4 * every ? passed : 4 * every;
                if (counted < limit) continue;
                await limited.CancelAsync().ConfigureAwait(false);
                return await Ended().ConfigureAwait(false) ? (true, await task.ConfigureAwait(false)) : (false, default);
            }
            if (!task.IsCompleted) await Ended().ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            return (true, await task.ConfigureAwait(false));
        }
        finally
        {
            if (task.IsCompleted) limited.Dispose();
            _ = task.Exception;
            if (!task.IsCompleted)
            {
                if (!limited.IsCancellationRequested) await limited.CancelAsync().ConfigureAwait(false);
                _ = task.ContinueWith(late => { _ = late.Exception; limited.Dispose(); }, CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        // Whether it still came to a result.
        async Task<bool> Ended()
        {
            try { await task.WaitAsync(patience).ConfigureAwait(false); }
            catch (TimeoutException) when (!task.IsCompleted) { return false; }
            // Being cancelled can also come out as another error.
            catch (Exception) { return false; }
            return true;
        }
    }

    private async Task<T> Watched<T>(Func<CancellationToken, Task<T>> work, CancellationToken token)
    {
        using var root = new Step(this, null, null);
        return await work(token).ConfigureAwait(false);
    }
}
