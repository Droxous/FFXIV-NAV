using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using static MappingTheRealm.Navigation.TravelUI.UiWidgets;
using static MappingTheRealm.Navigation.TravelUI.WorldTravelTheme;

namespace MappingTheRealm.Navigation.TravelUI;

/// <summary>A value on the right of the journey bar. Clicking it opens the page it belongs to.</summary>
internal readonly record struct JourneyFact(string Label, string Value, string? Detail, NavItem Page, float Progress = -1);

/// <summary>What the journey bar shows. <c>Step</c> is -1 while the route is only a preview.</summary>
internal sealed class Journey
{
    internal string Title = string.Empty, Goal = string.Empty, Note = string.Empty;
    internal string? Tooltip;
    internal int Stops, Step = -1;
    internal bool Running;
    internal NavigationActivity.Result Outcome;
    internal readonly List<JourneyFact> Facts = [];
}

/// <summary>The frame around every page: the list of pages on the left and the journey at the top.</summary>
internal sealed class AppShell(NavCategory[] categories, UiLayout layout, Action save, Action<NavItem> open, Action<UiThemeKind> choose, NavItem home, string version)
{
    private const float Wide = 172, Narrow = 46, NarrowBelow = 860;
    private const string Credits = "Based on MappingTheRealm by Knightmore, which began as vnavmesh by awgil.\nFree software under the AGPL-3.0 licence.";
    private static readonly UiThemeKind[] Kinds = Enum.GetValues<UiThemeKind>();

    internal Vector4 DalamudAccent { get; set; }

    private static Vector4 BarColor => IsPride(ThemePart.Bars) ? Bar with { W = 0.32f } : Bar;

    // Small windows keep their room for the page.
    private bool IsNarrow => layout.NarrowSidebar || !CanWiden;

    private static bool CanWiden => ImGui.GetWindowWidth() >= Px(NarrowBelow);

    internal void Sidebar(NavItem active, bool moving)
    {
        var narrow = IsNarrow;
        var size = new Vector2(Px(narrow ? Narrow : Wide), ImGui.GetContentRegionAvail().Y);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + size, U32(BarColor), Rounding + Px(2), ImDrawFlags.RoundCornersBottomLeft);
        if (IsPride(ThemePart.Bars)) RainbowFill(draw, start + new Vector2(size.X - Px(2), 0), start + size);

        Brand(draw, start, size.X, narrow, moving);
        var top = Px(JourneyHeight);
        var foot = Px(!narrow ? 62 : CanWiden ? 60 : 34);
        ImGui.SetCursorScreenPos(start + new Vector2(0, top));
        using (var list = ImRaii.Child("##pages", new Vector2(size.X, MathF.Max(Px(40), size.Y - top - foot)), false, narrow ? ImGuiWindowFlags.NoScrollbar : ImGuiWindowFlags.None))
            if (list) Pages(active, narrow);
        Foot(draw, start + new Vector2(0, size.Y - foot), size.X, foot, narrow);
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(size);
    }

    private void Brand(ImDrawListPtr draw, Vector2 start, float width, bool narrow, bool moving)
    {
        var height = Px(JourneyHeight);
        var logo = Px(narrow ? 34 : 40);
        ImGui.SetCursorScreenPos(start);
        if (ImGui.InvisibleButton("##home", new Vector2(width, height))) open(home);
        var hovered = ImGui.IsItemHovered();
        if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var center = start + new Vector2(narrow ? width / 2 : Px(12) + logo / 2, height / 2);
        RouteLine.Logo(draw, center, logo, moving);
        if (narrow) return;
        var line = ImGui.GetTextLineHeight();
        var text = new Vector2(center.X + logo / 2 + Px(10), start.Y + (height - 2 * line + Px(3)) / 2);
        Bold(draw, text, Text, "Tireless");
        Caption(draw, text + new Vector2(0, line - Px(1)), hovered ? Text2 : Text4, "Navigation");
    }

    private void Pages(NavItem active, bool narrow)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        foreach (var category in categories)
        {
            var isOpen = narrow ? category == active.Category || layout.IsOpen(category.Name) : layout.IsOpen(category.Name);
            if (!narrow) Section(draw, category, width, isOpen, category == active.Category && !isOpen);
            else if (category != categories[0])
            {
                var line = ImGui.GetCursorScreenPos() + new Vector2(Px(12), Px(5));
                draw.AddLine(line, line + new Vector2(width - Px(24), 0), U32(Line2));
                ImGui.Dummy(new Vector2(width, Px(10)));
            }
            if (!isOpen) continue;
            foreach (var item in category.Items)
                if (!item.Hidden) Page(draw, item, width, narrow, item == active);
        }
    }

    private void Section(ImDrawListPtr draw, NavCategory category, float width, bool isOpen, bool holdsActive)
    {
        var start = ImGui.GetCursorScreenPos();
        var height = Px(category == categories[0] ? 24 : 30);
        if (ImGui.InvisibleButton("##section" + category.Name, new Vector2(width, height)))
        {
            layout.Switch(category.Name);
            save();
        }
        var hovered = ImGui.IsItemHovered();
        var y = start.Y + height - Px(12);
        Caption(draw, new Vector2(start.X + Px(14), y - ImGui.GetTextLineHeight() * 0.43f), holdsActive ? Accent : hovered ? Text2 : Text4, L.T(category.Name));
        Glyph(new Vector2(start.X + width - Px(16), y), isOpen ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, hovered ? Text2 : Line2, Px(8));
    }

    private void Page(ImDrawListPtr draw, NavItem item, float width, bool narrow, bool selected)
    {
        var height = Px(25);
        var start = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(item.Id, new Vector2(width, height))) open(item);
        var hovered = ImGui.IsItemHovered();
        var margin = Px(6);
        var (min, max) = (start + new Vector2(margin, Px(0.5f)), start + new Vector2(width - margin, height - Px(0.5f)));
        if (selected) draw.AddRectFilled(min, max, U32(AccentSoft), Rounding);
        else if (hovered) draw.AddRectFilled(min, max, U32(Field with { W = 0.55f }), Rounding);
        var own = Kind is UiThemeKind.Custom || IsPride(ThemePart.Icons);
        var color = own ? Tint(item.Tint) : selected ? Accent : hovered ? Text2 : Text4;
        var icon = new Vector2(narrow ? start.X + width / 2 : start.X + Px(24), start.Y + height / 2);
        Glyph(icon, item.IconText, color, Px(narrow ? 13 : 12));
        if (narrow)
        {
            if (hovered) ImGui.SetTooltip(item.Name);
            return;
        }
        var text = new Vector2(start.X + Px(40), start.Y + (height - ImGui.GetTextLineHeight()) / 2);
        Fitted(draw, text, max.X - Px(4) - text.X, selected ? Text : hovered ? Text : Text2, item.Name, selected);
    }

    private void Foot(ImDrawListPtr draw, Vector2 start, float width, float height, bool narrow)
    {
        draw.AddLine(start + new Vector2(Px(10), 0), start + new Vector2(width - Px(10), 0), U32(Line2));
        var row = Px(14);
        if (narrow)
        {
            ImGui.SetCursorScreenPos(start + new Vector2((width - Px(26)) / 2, Px(4)));
            if (IconButton("##themes", FontAwesomeIcon.Palette, "Theme", size: 26)) ImGui.OpenPopup("##themeChoice");
            using var popup = ImRaii.Popup("##themeChoice");
            if (popup)
                foreach (var kind in Kinds)
                    if (ImGui.Selectable(L.T(kind.ToString()), Kind == kind)) choose(kind);
        }
        else
        {
            var gap = Px(7);
            var x = start.X + Px(14);
            foreach (var kind in Kinds)
            {
                ImGui.SetCursorScreenPos(new Vector2(x, start.Y + Px(10)));
                ThemeDot(draw, kind, row);
                x += row + gap;
            }
            var text = new Vector2(start.X + Px(14), start.Y + height - Px(26));
            Caption(draw, text, Text4, version);
            ImGui.SetCursorScreenPos(text);
            ImGui.Dummy(new Vector2(CaptionWidth(version), ImGui.GetTextLineHeight()));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(Credits);
        }
        if (!CanWiden) return;
        ImGui.SetCursorScreenPos(new Vector2(narrow ? start.X + (width - Px(26)) / 2 : start.X + width - Px(32), start.Y + height - Px(29)));
        if (!IconButton("##narrow", narrow ? FontAwesomeIcon.AngleDoubleRight : FontAwesomeIcon.AngleDoubleLeft, narrow ? "Show page names" : "Show only icons")) return;
        layout.NarrowSidebar = !layout.NarrowSidebar;
        save();
    }

    private void ThemeDot(ImDrawListPtr draw, UiThemeKind kind, float side)
    {
        var start = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("##theme" + kind, new Vector2(side))) choose(kind);
        var hovered = ImGui.IsItemHovered();
        var center = start + new Vector2(side / 2);
        if (Swatch(kind) is { } color) draw.AddCircleFilled(center, Px(4.5f), U32(color with { W = 1 }), 16);
        else RainbowFill(draw, center - new Vector2(Px(5), Px(3)), center + new Vector2(Px(5), Px(3)));
        if (Kind == kind) draw.AddCircle(center, Px(7), U32(Text), 20, Px(1.2f));
        else if (hovered) draw.AddCircle(center, Px(7), U32(Text4), 20, Px(1));
        if (hovered)
            ImGui.SetTooltip(kind switch
            {
                UiThemeKind.Dalamud => "Dalamud theme: your Dalamud style and font",
                UiThemeKind.Custom => "Custom theme: click again to edit the colors",
                _ => $"{kind} theme"
            });
    }

    private Vector4? Swatch(UiThemeKind kind) => kind switch
    {
        UiThemeKind.Tireless => TirelessAccent,
        UiThemeKind.Knight => KnightAccent,
        UiThemeKind.Punish => PunishAccent,
        UiThemeKind.Dalamud => DalamudAccent,
        UiThemeKind.Custom when !Custom.Accent.Pride => Custom.Accent.Color,
        _ => null
    };

    internal const float JourneyHeight = 60;

    /// <summary>Returns whether Stop was clicked.</summary>
    internal bool JourneyBar(Journey journey)
    {
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Px(JourneyHeight));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + size, U32(IsPride(ThemePart.Panels) ? Pane with { W = 0.38f } : Pane));

        var line = ImGui.GetTextLineHeight();
        var top = start.Y + (size.Y - 2 * line - Px(2)) / 2;
        var right = start.X + size.X - Px(8);
        for (var i = journey.Facts.Count - 1; i >= 0; i--)
            right = Fact(draw, journey.Facts[i], i, right, start.Y, size.Y, top, line);

        var stopped = false;
        if (journey.Running)
        {
            var width = BoldWidth(L.T("Stop")) + Px(26);
            right -= width + Px(8);
            ImGui.SetCursorScreenPos(new Vector2(right, start.Y + (size.Y - Px(30)) / 2));
            stopped = Button(L.T("Stop") + "##journey", ButtonKind.Danger, width, Px(30));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Stop travel, local movement, guidance and route previews.  /mtr stop");
        }

        var left = start.X + Px(2 * CardPadding);
        var room = right - Px(18) - left;
        if (room > Px(60)) Way(draw, journey, new Vector2(left, top), room, line);
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(MathF.Max(1, room), size.Y));
        if (journey.Tooltip is { Length: > 0 } tooltip && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
        return stopped;
    }

    private static void Way(ImDrawListPtr draw, Journey journey, Vector2 start, float width, float line)
    {
        var x = start.X;
        if (journey.Outcome != NavigationActivity.Result.None)
        {
            Glyph(new Vector2(x + Px(7), start.Y + line / 2), StatusHud.Icon(journey.Outcome), StatusHud.Mark(journey.Outcome), Px(12));
            x += Px(20);
        }
        var room = start.X + width - x;
        if (journey.Stops == 0 || journey.Outcome != NavigationActivity.Result.None)
        {
            Fitted(draw, new Vector2(x, start.Y), room, Text, journey.Title, true);
            if (journey.Running) RouteLine.Bar(draw, new Vector2(start.X, start.Y + line * 1.5f + Px(3)), width, -1);
            else Fitted(draw, new Vector2(start.X, start.Y + line + Px(2)), width, Text3, journey.Note);
            return;
        }
        var goal = MathF.Min(ImGui.CalcTextSize(journey.Goal).X + 1, width * 0.45f);
        Fitted(draw, new Vector2(x, start.Y), room - goal - Px(14), Text, journey.Title, true);
        Fitted(draw, new Vector2(start.X + width - goal, start.Y), goal, IsPride(ThemePart.Route) ? Text : Goal, journey.Goal);
        RouteLine.Draw(draw, new Vector2(start.X + Px(5), start.Y + line * 1.5f + Px(4)), width - Px(12), journey.Stops, journey.Step, journey.Running);
    }

    private float Fact(ImDrawListPtr draw, JourneyFact fact, int index, float right, float y, float height, float top, float line)
    {
        var detail = fact.Detail is { Length: > 0 } text ? text : null;
        var width = MathF.Max(Px(74), MathF.Max(CaptionWidth(fact.Label), BoldWidth(fact.Value)) + Px(20));
        var left = right - width;
        ImGui.SetCursorScreenPos(new Vector2(left, y));
        if (ImGui.InvisibleButton($"##fact{index}", new Vector2(width, height))) open(fact.Page);
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            draw.AddRectFilled(new Vector2(left, y + Px(6)), new Vector2(right, y + height - Px(6)), U32(Field), Rounding);
            ImGui.SetTooltip(detail == null ? fact.Page.Name : $"{detail}\n{fact.Page.Name}");
        }
        var x = left + Px(10);
        Caption(draw, new Vector2(x, top + Px(1)), Text4, fact.Label);
        Bold(draw, new Vector2(x, top + line + Px(1)), Text, fact.Value);
        if (fact.Progress >= 0) RouteLine.Bar(draw, new Vector2(x, y + height - Px(8)), width - Px(20), fact.Progress, 2);
        return left;
    }

    /// <summary>The name of the page, above it.</summary>
    internal void Heading(NavItem page)
    {
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Px(38));
        Headline(ImGui.GetWindowDrawList(), start + new Vector2(Px(2 * CardPadding), Px(9)), page.Name);
        if (page.Inspector != null)
        {
            ImGui.SetCursorScreenPos(start + new Vector2(size.X - Px(34), Px(7)));
            if (IconButton("##inspector", FontAwesomeIcon.Columns, "Show or hide the inspector", layout.ShowInspector))
            {
                layout.ShowInspector = !layout.ShowInspector;
                save();
            }
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }
}
