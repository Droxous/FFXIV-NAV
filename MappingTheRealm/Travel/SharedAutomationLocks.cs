using System;
using System.Collections.Generic;

namespace MappingTheRealm;

internal sealed class SharedAutomationLocks : IDisposable
{
    private static readonly string Owner = "MappingTheRealm";
    private static readonly string TextAdvanceKey = "TextAdvance.StopRequests";
    private static readonly string YesAlreadyKey = "YesAlready.StopRequests";

    private HashSet<string>? textAdvance;
    private HashSet<string>? yesAlready;
    private bool active;
    private bool inCutscene;

    internal void SetActive(bool value)
    {
        if (active == value)
            return;
        active = value;
        Apply();
    }

    /// <summary>A trip waits for a cutscene to end, so TextAdvance may skip it. YesAlready stays paused.</summary>
    internal void Observe(bool cutscene)
    {
        if (inCutscene == cutscene)
            return;
        inCutscene = cutscene;
        if (active) Apply();
    }

    private void Apply()
    {
        textAdvance ??= Get(TextAdvanceKey);
        yesAlready ??= Get(YesAlreadyKey);
        Set(textAdvance, active && !inCutscene);
        Set(yesAlready, active);
    }

    private static HashSet<string>? Get(string key) =>
        Svc.PluginInterface.TryGetData<HashSet<string>>(key, out var requests) ? requests : null;

    private static void Set(HashSet<string>? requests, bool value)
    {
        if (value)
            requests?.Add(Owner);
        else
            requests?.Remove(Owner);
    }

    public void Dispose()
    {
        Set(textAdvance, false);
        Set(yesAlready, false);
        Relinquish(TextAdvanceKey, textAdvance);
        Relinquish(YesAlreadyKey, yesAlready);
        textAdvance = null;
        yesAlready = null;
        active = false;
    }

    private static void Relinquish(string key, HashSet<string>? requests)
    {
        if (requests is null)
            return;
        try
        {
            Svc.PluginInterface.RelinquishData(key);
        }
        catch (Exception exception)
        {
            Svc.Log.Debug(exception, "Could not relinquish shared data {Key}", key);
        }
    }
}
