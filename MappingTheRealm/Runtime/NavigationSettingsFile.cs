using MappingTheRealm.Runtime;
using System;
using System.IO;

namespace MappingTheRealm.Navigation;

internal static class NavigationSettingsFile
{
    internal static void Save(SettingsFile file, FileInfo info, NavigationPreferences preferences)
    {
        try
        {
            file.Write(NavigationSettingsPayload.Serialize(preferences));
        }
        catch (Exception error)
        {
            Svc.Log.Error($"Failed to save config to {info.FullName}: {error}");
        }
    }

    internal static void Load(SettingsFile file, FileInfo info, NavigationPreferences preferences)
    {
        try
        {
            NavigationSettingsPayload.Apply(File.ReadAllText(info.FullName), preferences,
                (name, error) => Svc.Log.Warning($"Ignored the setting {name} in {info.FullName}: {error.Message}"));
        }
        catch (Exception error)
        {
            file.Unreadable = true;
            Svc.Log.Error($"Failed to load config from {info.FullName}, it is kept as {file.Copy}: {error}");
        }
    }
}
