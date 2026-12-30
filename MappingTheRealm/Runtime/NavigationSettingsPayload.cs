using MappingTheRealm.Navigation.Settings;
using MappingTheRealm.Runtime;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;

namespace MappingTheRealm.Navigation;

internal sealed class NavigationSettingsPayload(NavigationPreferences settings)
{
    public bool AutoLoadNavmesh { get => settings.AutoLoad; set => settings.AutoLoad = value; }
    public bool AutoBuildNavmesh { get => settings.AutoBuild; set => settings.AutoBuild = value; }
    public bool AlignCameraToMovement { get => settings.Movement.AlignCamera; set => settings.Movement.AlignCamera = value; }
    public float AlignCameraHeight { get => settings.Movement.CameraPitch; set => settings.Movement.CameraPitch = SettingsFile.Limit(value, -75, 75, settings.Movement.CameraPitch); }
    public bool UseDtrBar { get => settings.Display.UseDtrBar; set => settings.Display.UseDtrBar = value; }
    public bool DetailedStatusHud { get => settings.Display.DetailedStatusHud; set => settings.Display.DetailedStatusHud = value; }
    public bool ShowWaypoints { get => settings.Display.ShowWaypoints; set => settings.Display.ShowWaypoints = value; }
    public bool ForceShowGameCollision { get => settings.Display.ShowCollision; set => settings.Display.ShowCollision = value; }
    public bool CancelMoveOnUserInput { get => settings.Movement.CancelOnInput; set => settings.Movement.CancelOnInput = value; }
    public bool StopOnStuck { get => settings.Movement.StopOnStall; set => settings.Movement.StopOnStall = value; }
    public float StuckTolerance { get => settings.Movement.MinimumSpeed; set => settings.Movement.MinimumSpeed = SettingsFile.Limit(value, 0, 3, settings.Movement.MinimumSpeed); }
    public int StuckTimeoutMs { get => settings.Movement.StallTimeoutMs; set => settings.Movement.StallTimeoutMs = Math.Clamp(value, 100, 10_000); }
    public bool RetryOnStuck { get => settings.Movement.RetryOnStall; set => settings.Movement.RetryOnStall = value; }
    public bool AvoidEnemies { get => settings.Movement.AvoidEnemies; set => settings.Movement.AvoidEnemies = value; }
    public float RandomnessMultiplier { get => settings.Flight.Randomness; set => settings.Flight.Randomness = SettingsFile.Limit(value, 0, 1, settings.Flight.Randomness); }
    public WorldTravelSettings WorldTravel { get => settings.WorldTravel; set => settings.WorldTravel = value; }
    public HashSet<uint> GroundMeshDisabledTerritories { get => settings.Ground.DisabledTerritories; set => settings.Ground.DisabledTerritories = value; }
    public bool GroundJumps { get => settings.Ground.AllowJumps; set => settings.Ground.AllowJumps = value; }
    public float GroundMaxDrop { get => settings.Ground.MaxDrop; set => settings.Ground.MaxDrop = SettingsFile.Limit(value, 1, 30, settings.Ground.MaxDrop); }
    public bool GroundAutomaticDropLimit { get => settings.Ground.AutomaticDropLimit; set => settings.Ground.AutomaticDropLimit = value; }
    public int GroundBuildThreads { get => settings.Ground.BuildThreads; set => settings.Ground.BuildThreads = Math.Clamp(value, 0, 1024); }
    public bool GroundBuildLowestPriority { get => settings.Ground.LowestPriority; set => settings.Ground.LowestPriority = value; }
    public bool DevReleaseMemoryAfterBuild { get => settings.Ground.ReleaseMemoryAfterBuild; set => settings.Ground.ReleaseMemoryAfterBuild = value; }
    public bool ShowFishingOnGameMap { get => settings.Display.ShowFishingOnGameMap; set => settings.Display.ShowFishingOnGameMap = value; }
    public bool ShowExploration { get => settings.Display.ShowExploration; set => settings.Display.ShowExploration = value; }
    public bool ShowLiveRoute { get => settings.Display.ShowLiveRoute; set => settings.Display.ShowLiveRoute = value; }
    public bool ShowPreviewRoute { get => settings.Display.ShowPreviewRoute; set => settings.Display.ShowPreviewRoute = value; }
    public bool ShowReachable { get => settings.Display.ShowReachable; set => settings.Display.ShowReachable = value; }
    public int SearchKey { get => settings.Display.SearchKey; set => settings.Display.SearchKey = value; }
    public bool ShowFishingInWorld { get => settings.Display.ShowFishingInWorld; set => settings.Display.ShowFishingInWorld = value; }
    public bool AutoBuildFishing { get => settings.Ground.AutoBuildFishing; set => settings.Ground.AutoBuildFishing = value; }
    public int MovementStyle { get => settings.Movement.Style; set => settings.Movement.Style = Math.Clamp(value, 0, 2); }

    public int BuildSpeed { get => (int)settings.Ground.Speed; set => settings.Ground.Speed = (BuildSpeed)Math.Clamp(value, 0, 3); }

    internal static string Serialize(NavigationPreferences preferences) => new JObject
    {
        ["Version"] = 1,
        ["Payload"] = JObject.FromObject(new NavigationSettingsPayload(preferences))
    }.ToString();

    /// <param name="ignored">Called for a setting that cannot be read. Only that one keeps its default.</param>
    internal static void Apply(string json, NavigationPreferences preferences, Action<string, Exception>? ignored = null)
    {
        var document = JObject.Parse(json);
        if (document["Payload"] is not JObject payload)
            throw new JsonException("The file contains no settings.");

        var target = new NavigationSettingsPayload(preferences);
        var serializer = JsonSerializer.CreateDefault();
        serializer.Error += (_, e) =>
        {
            // Once for every level on the way up.
            if (ReferenceEquals(e.CurrentObject, e.ErrorContext.OriginalObject)) ignored?.Invoke(e.ErrorContext.Path, e.ErrorContext.Error);
            e.ErrorContext.Handled = true;
        };
        var contract = (JsonObjectContract)serializer.ContractResolver.ResolveContract(typeof(NavigationSettingsPayload));
        foreach (var item in payload.Properties())
        {
            var field = contract.Properties.GetProperty(item.Name, StringComparison.Ordinal);
            if (field is not { Writable: true, Ignored: false, PropertyType: { } type, ValueProvider: { } setter })
                continue;
            try
            {
                if (item.Value.ToObject(type, serializer) is { } value)
                    setter.SetValue(target, value);
            }
            catch (Exception error)
            {
                ignored?.Invoke(item.Name, error);
            }
        }
        if (payload[nameof(GroundAutomaticDropLimit)] == null && payload[nameof(GroundMaxDrop)] != null)
            preferences.Ground.AutomaticDropLimit = preferences.Ground.MaxDrop == 9f;
        if (payload[nameof(BuildSpeed)] == null) preferences.Ground.MigrateSpeed();
        preferences.WorldTravel.ExcludedAetheryteIds ??= [];
        preferences.Ground.DisabledTerritories ??= [];
    }
}
