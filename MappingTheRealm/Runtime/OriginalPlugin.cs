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

    /// <summary>The original does not run any more, and what it answered is free.</summary>
    internal static event Action? Gone;

    /// <summary>
    /// Warns each time the original is found running: both answer the same IPC calls. Answers them again when it is gone.
    /// Returns the cleanup.
    /// </summary>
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

        void TakeOver()
        {
            if (IsLoaded(dalamud)) return;
            IpcRegistration.Shared.Renew();
            Gone?.Invoke();
        }

        void Check()
        {
            if (IpcRegistration.Shared.Observe(IsLoaded(dalamud)))
            {
                TakeOver();
                // It may still be cleaning up.
                Svc.Framework.RunOnTick(TakeOver, TimeSpan.FromSeconds(3));
                if (warned) Svc.Chat.Print("Tireless Navigation: MappingTheRealm is off, other plugins are answered here again.");
            }
            if (!IsLoaded(dalamud))
            {
                warned = false;
                return;
            }
            if (warned || !Svc.ClientState.IsLoggedIn) return;
            warned = true;
            const string message = "Tireless Navigation: MappingTheRealm is running too. Both answer the same calls from other plugins, " +
                "so movement will be unreliable. Disable MappingTheRealm.";
            Svc.Log.Warning(message);
            Svc.Chat.Print(new XivChatEntry { Type = XivChatType.Urgent, Message = message });
        }
    }
}
