using System.Text.Json;

namespace MappingTheRealm.Runtime;

/// <summary>A small JSON file that is written in the background, one write after the other.</summary>
/// <param name="path">Without one, nothing is read or written.</param>
/// <param name="report">Called for a file that cannot be read or written, possibly on another thread.</param>
internal sealed class SavedFile<T>(string? path, Action<Exception>? report) : IDisposable where T : class
{
    private static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        // One odd number must not keep everything else from being saved.
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private readonly Lock file = new();
    private Task writing = Task.CompletedTask;
    private T? next;

    /// <summary>Reads the file and hands it over. When either fails, <paramref name="reset"/> starts over.</summary>
    internal void Load(Action<T> use, Action reset)
    {
        try
        {
            if (path != null && File.Exists(path) && JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) is { } saved) use(saved);
        }
        catch (Exception e)
        {
            reset();
            report?.Invoke(e);
        }
    }

    /// <param name="value">Must not change any more, since it is written later.</param>
    internal void Save(T value)
    {
        // While one write is waiting, only the newest value matters.
        if (path != null && Interlocked.Exchange(ref next, value) == null) writing = writing.ContinueWith(_ => Write(), TaskScheduler.Default);
    }

    private void Write()
    {
        lock (file)
            if (Interlocked.Exchange(ref next, null) is { } value) Write(value);
    }

    private void Write(T value)
    {
        var temporary = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
            File.Move(temporary, path!, true);
        }
        catch (Exception e)
        {
            report?.Invoke(e);
        }
    }

    /// <summary>Writes what is still waiting right here, since a busy computer may not get to it in the background before the plugin is gone.</summary>
    public void Dispose()
    {
        // Another write that hangs must not keep the plugin from closing.
        if (!file.TryEnter(TimeSpan.FromSeconds(5))) return;
        try
        {
            if (Interlocked.Exchange(ref next, null) is { } value) Write(value);
        }
        finally { file.Exit(); }
    }
}
