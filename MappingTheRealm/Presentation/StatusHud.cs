using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using MappingTheRealm.Navigation.TravelUI;
using static MappingTheRealm.Navigation.TravelUI.UiWidgets;
using static MappingTheRealm.Navigation.TravelUI.WorldTravelTheme;

namespace MappingTheRealm.Navigation;

internal sealed partial class StatusHud : Window
{
    private readonly NavigationActivity activity;
    private readonly UiLayout layout;
    private readonly Action stop, openMain, save;
    private IDisposable? theme;
    private bool dragged;
    private static bool Detailed => NavigationPreferences.Current.Display.DetailedStatusHud;
    // Maps that only wait for their turn say nothing about the zone here.
    private BuildRow? CurrentBuild => flight.Running && (!ground.Running || flight.Work >= ground.Work)
        ? flight : ground.Running ? ground : queue.Running && queue.Phase != "Queued" ? queue : null;

    internal StatusHud(NavigationSession session, NavigationActivity activity, UiLayout layout, Action stop, Action openMain, Action<bool> openZones, Action save)
        : base("Tireless Navigation status###MappingTheRealmStatusHud",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav)
    {
        this.session = session;
        this.openZones = openZones;
        this.activity = activity;
        this.layout = layout;
        this.stop = stop;
        this.openMain = openMain;
        this.save = save;
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    public override bool DrawConditions()
    {
        if (NavigationPreferences.Current.Display.UseDtrBar && Svc.ClientState.IsLoggedIn)
        {
            UpdateDtr();
            return false;
        }
        RemoveDtr();
        if (!Svc.ClientState.IsLoggedIn) return false;
        UpdateBuilds();
        return activity.Running || activity.ShowingOutcome ||
            (Detailed ? flight.Visible || ground.Visible || queue.Visible : CurrentBuild != null);
    }

    public override void PreDraw()
    {
        theme = WorldTravelTheme.Push();
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(viewport.WorkPos.X + viewport.WorkSize.X / 2, viewport.WorkPos.Y + viewport.WorkSize.Y - Px(90)),
            ImGuiCond.FirstUseEver, new Vector2(0.5f, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Px(4)));
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        theme?.Dispose();
        theme = null;
    }

    public override void Draw()
    {
        using var font = UiFonts.PushText();
        var viewport = ImGui.GetMainViewport();
        var pos = ImGui.GetWindowPos();
        var clamped = Vector2.Clamp(pos, viewport.WorkPos, viewport.WorkPos + Vector2.Max(Vector2.Zero, viewport.WorkSize - ImGui.GetWindowSize()));
        if (pos != clamped) ImGui.SetWindowPos(clamped);

        var build = Detailed ? null : CurrentBuild;
        if (activity.Running)
        {
            var title = build?.SimpleTitle;
            if (layout.HudCollapsed) DrawBubble(title ?? activity.FullTitle);
            else DrawBar(title);
        }
        else if (build != null && activity.Outcome != NavigationActivity.Result.Failed)
            DrawBuild(build, "##build");
        else if (activity.ShowingOutcome) DrawBar();
        if (!Detailed) return;
        if (flight.Visible) DrawBuild(flight, "##flight");
        if (ground.Visible) DrawBuild(ground, "##ground");
        if (queue.Visible) DrawBuild(queue, "##queue");
    }

    private bool DragButton(string id, Vector2 size)
    {
        ImGui.InvisibleButton(id, size);
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 2))
        {
            dragged = true;
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        }
        var clicked = ImGui.IsItemDeactivated() && !dragged && ImGui.IsItemHovered();
        if (ImGui.IsItemDeactivated()) dragged = false;
        return clicked;
    }

    private const float BarWidth = 400, BarHeight = 46;

    private static void Panel(ImDrawListPtr draw, Vector2 start, Vector2 size, Vector4 edge)
    {
        var round = Rounding > 0 ? Rounding + Px(3) : 0;
        draw.AddRectFilled(start, start + size, U32(Pane with { W = 0.96f }), round);
        draw.AddRect(start, start + size, U32(edge with { W = 0.45f }), round);
    }

    private void DrawBubble(string title)
    {
        var side = Px(42);
        var start = ImGui.GetCursorScreenPos();
        var clicked = DragButton("##bubble", new Vector2(side));
        var draw = ImGui.GetWindowDrawList();
        var center = start + new Vector2(side / 2);
        var radius = side / 2 - Px(1.5f);
        draw.AddCircleFilled(center, radius, U32(Pane with { W = 0.96f }), 40);
        draw.AddCircle(center, radius - Px(1), U32(Line2), 40, Px(2));
        if (activity.Progress > 0)
        {
            draw.PathArcTo(center, radius - Px(1), -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * MathF.Min(1, activity.Progress), 40);
            draw.PathStroke(U32(Accent), ImDrawFlags.None, Px(2));
        }
        RouteLine.Logo(draw, center, Px(26), true);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{title}\nClick to expand. Right-click opens Tireless Navigation.");
        if (clicked) SetCollapsed(false);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) openMain();
    }

    internal static Vector4 Mark(NavigationActivity.Result outcome) => outcome switch
    {
        NavigationActivity.Result.Arrived => Success,
        NavigationActivity.Result.Failed => Danger,
        _ => Warning,
    };

    internal static FontAwesomeIcon Icon(NavigationActivity.Result outcome) => outcome switch
    {
        NavigationActivity.Result.Arrived => FontAwesomeIcon.Check,
        NavigationActivity.Result.Failed => FontAwesomeIcon.Exclamation,
        _ => FontAwesomeIcon.Stop,
    };

    private void DrawBar(string? simpleTitle = null)
    {
        var running = activity.Running;
        var failed = activity.Outcome == NavigationActivity.Result.Failed;
        var height = Px(BarHeight);
        var width = Px(BarWidth);
        var start = ImGui.GetCursorScreenPos();
        var end = start + new Vector2(width, height);
        var draw = ImGui.GetWindowDrawList();
        var mark = running ? Accent : Mark(activity.Outcome);
        Panel(draw, start, new Vector2(width, height), running ? Line2 : mark);

        var icon = start + new Vector2(Px(26), height / 2);
        if (running) RouteLine.Logo(draw, icon, Px(30), true);
        else
        {
            draw.AddCircleFilled(icon, Px(12), U32(mark with { W = 0.18f }), 24);
            Glyph(icon, Icon(activity.Outcome), mark, Px(12));
        }

        var buttonHeight = Px(26);
        var buttons = running ? Px(56 + 4 + 26) : failed ? Px(52 + 4 + 66) : Px(66);
        var info = simpleTitle != null ? string.Empty : running
            ? activity.Count > 0 ? $"{activity.Step + 1}/{activity.Count} · {Clock(activity.Elapsed)}" : Clock(activity.Elapsed)
            : failed ? Clock(activity.Duration) : $"{Math.Max(0, activity.OutcomeSecondsLeft)} s";
        var lineHeight = ImGui.GetTextLineHeight();
        var textX = start.X + Px(50);
        var textEnd = end.X - Px(8) - buttons - Px(12);
        var infoWidth = CaptionWidth(info);
        var second = running || activity.OutcomeDetail.Length > 0;
        var textY = second ? start.Y + Px(6) : start.Y + (height - lineHeight) / 2;
        Fitted(draw, new Vector2(textX, textY), textEnd - textX - infoWidth - Px(8), Text,
            simpleTitle ?? (running ? activity.Title : activity.OutcomeTitle), true);
        Caption(draw, new Vector2(textEnd - infoWidth, textY + Px(1)), Text3, info);
        var secondY = textY + lineHeight + Px(1);
        if (!running) Caption(draw, new Vector2(textX, secondY), Text3, Shorten(activity.OutcomeDetail, textEnd - textX, CaptionWidth));
        else if (simpleTitle == null && activity.Planning is { } planning)
            Caption(draw, new Vector2(textX, secondY), Text3, Shorten(planning, textEnd - textX, CaptionWidth));
        else if (simpleTitle != null || activity.Count == 0) RouteLine.Bar(draw, new Vector2(textX, secondY + Px(8)), textEnd - textX, -1);
        else RouteLine.Draw(draw, new Vector2(textX + Px(4), secondY + Px(8)), textEnd - textX - Px(10), activity.Count, activity.Step, true);

        ImGui.Dummy(new Vector2(width - buttons - Px(4), height));
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) openMain();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(running ? $"{activity.FullTitle}\nRight-click opens Tireless Navigation."
                : $"{activity.OutcomeTitle}\n{activity.OutcomeDetail}\nRight-click opens Tireless Navigation.");

        ImGui.SetCursorScreenPos(new Vector2(end.X - buttons - Px(8), start.Y + (height - buttonHeight) / 2));
        if (running)
        {
            if (Button("Stop##hud", ButtonKind.Danger, Px(56), buttonHeight)) stop();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Stop travel, local movement, guidance and route previews.  /tln stop");
            ImGui.SameLine(0, Px(4));
            if (IconButton("##collapse", FontAwesomeIcon.ChevronDown, "Shrink to a circle", size: 26)) SetCollapsed(true);
        }
        else
        {
            if (failed)
            {
                if (Button("Open##hud", ButtonKind.Normal, Px(52), buttonHeight)) openMain();
                ImGui.SameLine(0, Px(4));
            }
            if (Button("Dismiss##hud", ButtonKind.Quiet, Px(66), buttonHeight)) activity.Dismiss();
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
    }

    private void SetCollapsed(bool collapsed)
    {
        layout.HudCollapsed = collapsed;
        save();
    }
}
