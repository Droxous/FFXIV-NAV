using Dalamud.Game.Text;
using Dalamud.Plugin;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;

namespace MappingTheRealm.Navigation;

/// <summary>What this fork needs to know about the MappingTheRealm plugin it is based on.</summary>
internal static class OriginalPlugin
{
    private const string InternalName = "MappingTheRealm";

    internal static bool IsLoaded(IDalamudPluginInterface dalamud) =>
        dalamud.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, InternalName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Warns each time the original is found running: both answer the same IPC calls. Returns the cleanup.</summary>
    internal static Action Watch(IDalamudPluginInterface dalamud)
    {
        var warned = false;
        dalamud.ActivePluginsChanged += OnPluginsChanged;
        Svc.ClientState.Login += Check;
        Check();
        return () =>
        {
            dalamud.ActivePluginsChanged -= OnPluginsChanged;
            Svc.ClientState.Login -= Check;
        };

        void OnPluginsChanged(IActivePluginsChangedEventArgs _) => Svc.Framework.RunOnFrameworkThread(Check);

        void Check()
        {
            if (!IsLoaded(dalamud))
            {
                warned = false;
                return;
            }
            if (warned || !Svc.ClientState.IsLoggedIn) return;
            warned = true;
            // Unloading the original also removes the shared IPC handlers, hence the restart.
            const string message = "Tireless Navigation: MappingTheRealm is running too. Both answer the same calls from other plugins, " +
                "so movement will be unreliable. Disable MappingTheRealm, then turn Tireless Navigation off and on again.";
            Svc.Log.Warning(message);
            Svc.Chat.Print(new XivChatEntry { Type = XivChatType.Urgent, Message = message });
        }
    }

    /// <summary>
    /// On the first start, takes over the original's settings and saved addresses. The original's files are only read.
    /// Returns the settings file to import, or null when there is nothing to take over.
    /// </summary>
    internal static string? CopySettings(string configParent, string ownSettings, DirectoryInfo ownNavigation)
    {
        var settings = Path.Combine(configParent, InternalName + ".json");
        if (File.Exists(ownSettings) || !File.Exists(settings)) return null;
        try
        {
            if (!RewriteSettings.HasSetupState(JObject.Parse(File.ReadAllText(settings)))) return null;
            var navigation = new DirectoryInfo(Path.Combine(configParent, InternalName, "Navigation"));
            if (navigation.Exists)
                foreach (var file in navigation.GetFiles("world-travel-*.json").Concat(navigation.GetFiles("config.json")))
                {
                    var copy = Path.Combine(ownNavigation.FullName, file.Name);
                    if (!File.Exists(copy)) file.CopyTo(copy);
                }
            return settings;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Svc.Log.Warning(error, "Could not take over the MappingTheRealm settings.");
            return null;
        }
    }
}
