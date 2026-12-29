using System;
using System.Collections.Generic;
using System.Numerics;

namespace MappingTheRealm.Navigation;

[Serializable]
public sealed class UiLayout
{
    internal const int Latest = 2;

    public int Version { get; set; }
    public string Theme { get; set; } = "Tireless";
    public CustomTheme? CustomTheme { get; set; }
    public string ActivePage { get; set; } = string.Empty;
    public bool ShowInspector { get; set; } = true;
    public float InspectorWidth { get; set; } = 280;
    public bool HudCollapsed { get; set; }
    public bool NarrowSidebar { get; set; }
    /// <summary>The sections of the page list that were opened or closed by hand.</summary>
    public HashSet<string> SwitchedSections { get; set; } = [];

    // The developer pages stay out of the way until someone wants them.
    internal bool IsOpen(string section) => section != "Developer" ^ SwitchedSections.Contains(section);

    internal void Switch(string section)
    {
        if (!SwitchedSections.Remove(section)) SwitchedSections.Add(section);
    }

    /// <summary>Shows the new look once to those who had one of the original's. Their own colours, Pride and Dalamud's style stay.</summary>
    internal void Upgrade()
    {
        if (Version < Latest && Theme is ("Punish" or "Knight")) Theme = "Tireless";
        if (Version != 0) Version = Latest;
    }
}

[Serializable]
public sealed class CustomTheme
{
    public ThemeColor Background { get; set; } = new();
    public ThemeColor Bars { get; set; } = new();
    public ThemeColor Panels { get; set; } = new();
    public ThemeColor Borders { get; set; } = new();
    public ThemeColor Accent { get; set; } = new();
    public ThemeColor Icons { get; set; } = new();
    public ThemeColor Route { get; set; } = new();
    public ThemeColor Controls { get; set; } = new();
    public ThemeColor Text { get; set; } = new();
    public ThemeColor Success { get; set; } = new();
    public ThemeColor Warning { get; set; } = new();
    public ThemeColor Danger { get; set; } = new();
    public float Rounding { get; set; } = 3;
}

[Serializable]
public sealed class ThemeColor
{
    public Vector4 Color { get; set; } = Vector4.One;
    public bool Pride { get; set; }
}
