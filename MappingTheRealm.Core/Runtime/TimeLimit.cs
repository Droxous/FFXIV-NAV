namespace MappingTheRealm.Runtime;

public static class TimeLimit
{
    /// <summary>Runs something that can be cancelled, and gives up on it after a while.</summary>
    /// <param name="late">The result when it takes too long.</param>
    public static T Run<T>(TimeSpan limit, CancellationToken cancel, Func<CancellationToken, T> work, Func<T> late)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limited.CancelAfter(limit);
        try { return work(limited.Token); }
        catch (OperationCanceledException) when (limited.IsCancellationRequested && !cancel.IsCancellationRequested) { return late(); }
    }
}
