namespace MappingTheRealm.Runtime;

/// <summary>Writes a settings file so that a crash leaves the old one, and never writes over one that could not be read.</summary>
internal sealed class SettingsFile(string path)
{
    internal string Copy => path + ".unreadable";

    /// <summary>The file could not be read, so it is kept next to the new one when that is written.</summary>
    internal bool Unreadable { get; set; }

    internal void Write(string text)
    {
        if (Unreadable && File.Exists(path)) File.Copy(path, Copy, true);
        var temporary = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
        Unreadable = false;
    }

    /// <summary>A number from a file. One that is none at all changes nothing.</summary>
    internal static float Limit(float value, float least, float most, float before) =>
        float.IsNaN(value) ? before : Math.Clamp(value, least, most);
}
