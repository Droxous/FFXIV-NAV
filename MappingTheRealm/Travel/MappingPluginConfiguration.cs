using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using Dalamud.Configuration;
using Dalamud.Plugin;
using MappingTheRealm.Navigation;
using Newtonsoft.Json.Linq;

namespace MappingTheRealm;

[Serializable]
public sealed class MappingPluginConfiguration : MappingTheRealm.Navigation.Settings.WorldTravelSettings, IPluginConfiguration
{
    [Newtonsoft.Json.JsonProperty("Version")]
    public int Version { get; set; } = 1;
    public List<Navigation.AvoidanceArea> Avoidance { get; set; } = [];
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Include)]
    public bool SetupPending { get; set; }
    public int SetupStep { get; set; }
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public List<uint>? SetupPrebuild { get; set; }
    public string MeshFolder { get; set; } = "";
    public string Language { get; set; } = "";
    public Dictionary<int, int> Shortcuts { get; set; } = [];
    public bool MapTravel { get; set; }
    public bool MapPreview { get; set; }
    public bool MapSave { get; set; }
    public bool MapInspector { get; set; }
    public bool MenuTravel { get; set; }
    public bool? ChatTwoTravel { get; set; }
    public bool ShowWorldAndHousingUI { get; init; }
    public Navigation.UiLayout Layout { get; set; } = new();
    public bool ShouldSerializeLayout() => Layout.Version != 0;
    public string ActiveProfile { get; set; } = "Current settings";
    public Dictionary<string,Ipc.MovementOptions> Profiles { get; set; } = [];
    [Newtonsoft.Json.JsonProperty("Addresses")]
    public SortedDictionary<int, MappingAddress> Addresses { get; set; } = [];
    [Newtonsoft.Json.JsonProperty("NextAddressId")]
    public int NextAddressId { get; set; } = 1;
    [Newtonsoft.Json.JsonProperty("WorldVisitAetheryte")]
    public uint WorldVisitAetheryte { get; set; } = 8;
    [Newtonsoft.Json.JsonProperty("CharacterSettings")]
    public Dictionary<ulong, MappingPluginConfiguration> CharacterSettings { get; set; } = [];

    internal static MappingPluginConfiguration Load(IDalamudPluginInterface pluginInterface, DirectoryInfo navigationDirectory)
    {
        var current = pluginInterface.ConfigFile.FullName;
        using var migrationLock = new MeshFileLock(current, CancellationToken.None);
        if (File.Exists(current))
        {
            if (RewriteSettings.HasSetupState(JObject.Parse(File.ReadAllText(current))))
                return pluginInterface.GetPluginConfig() as MappingPluginConfiguration
                    ?? throw new InvalidDataException("Cannot load the Tireless Navigation settings. The existing file was left intact.");

            RewriteSettings.BackUp(current);
        }

        RewriteSettings.ArchiveNavigation(navigationDirectory);
        var configuration = new MappingPluginConfiguration();
        configuration.SetupPending = true;
        pluginInterface.SavePluginConfig(configuration);
        return configuration;
    }
}
