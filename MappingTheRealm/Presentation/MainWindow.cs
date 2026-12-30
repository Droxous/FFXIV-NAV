using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Interface;
using MappingTheRealm.Navigation.Movement;
using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using MappingTheRealm.Navigation.TravelUI;
using static MappingTheRealm.Navigation.TravelUI.UiWidgets;
using static MappingTheRealm.Navigation.TravelUI.WorldTravelTheme;

namespace MappingTheRealm.Navigation;

public class MainWindow : Window, IDisposable
{
	private const string StopHint = "Stop travel, local movement, guidance and route previews.  /tln stop";
	private readonly NavigationSession session;
	private readonly NavigationActivity activity;
	private readonly WorldDiagnostics diagnostics;
	private readonly PerformancePage performance;
	private readonly FailurePanel failures;
	private readonly DiagnosticExport export;
	private readonly ZonePage zones;
	private readonly WorldTravelUI _travelUi;
	private readonly NavCategory[] categories;
	private static readonly string Version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? string.Empty;
	private readonly Dictionary<string, NavItem> pages = [];
	private readonly NavItem overview, groundPage, zonePage;
	private readonly UiLayout layout;
	private NavItem active;
	private readonly AppShell shell;
	private readonly Journey journey = new();
	internal SetupWindow Setup { get; }
	private Vector2 childPadding;
	private IDisposable? theme;

	internal MainWindow(NavigationSession session, WorldTravelUI travelUi, FishingMapWindow fishingMap, MapTools tools, NavigationActivity activity, PreferencesPanel preferences)
		: base("Tireless Navigation###World Travel", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
	{
		this.session = session;
		export = new(session, preferences.Dialogs);
		this.activity = activity;
		_travelUi = travelUi;
		diagnostics = new(session, travelUi);
		performance = new(session, diagnostics);
		try
		{
			var quick = () =>
			{
				NavigationSettingsPanel.DrawStyleCombo(NavigationPreferences.Current);
				NavigationSettingsPanel.DrawQuick(NavigationPreferences.Current, Svc.ClientState.TerritoryType);
			};
			overview = new NavItem("Overview", FontAwesomeIcon.LocationArrow, DrawOverview);
			groundPage = new("Ground inspector", FontAwesomeIcon.LayerGroup, diagnostics.DrawGround);
			var flightPage = new NavItem("Flight inspector", FontAwesomeIcon.Plane, diagnostics.DrawFlight);
			zones = new(session, () => Open(groundPage), () => Open(flightPage), fishingMap);
			zonePage = new("Zone management", FontAwesomeIcon.Database, zones.Draw);
			Setup = new(session.Travel.Shared, travelUi, preferences, diagnostics.DrawOverlays, zones);
			preferences.PickAndGo = diagnostics.PickAndGo;
			preferences.ShowPage = id =>
			{
				if (id == null) IsOpen = !IsOpen;
				else if (pages.TryGetValue(id, out var page)) { Open(page); IsOpen = true; }
			};
			var currents = new NavItem("Aether currents", FontAwesomeIcon.Wind, new DiscoveryPage(session.Travel, DiscoveryKind.AetherCurrent).Draw);
			var unlocks = new NavItem("Unlocks", FontAwesomeIcon.Key, new UnlockPage(session).Draw);
			failures = new(session, () => Open(currents), () => Open(unlocks), export);
			categories =
			[
				new("Travel",
				[
					overview,
					new("Summary", FontAwesomeIcon.ClipboardList, new SummaryPage(session.Diary, session.Problems,
						() => session.Travel.LatestReport is { } trip && trip.Read().Active ? (trip.Title, trip.ElapsedMs / 1000f) : null).Draw),
					new("Exploration", FontAwesomeIcon.Compass, new ExplorationPage(session).Draw),
					unlocks,
					new("Transport network", FontAwesomeIcon.ProjectDiagram, new NetworkPage(session).Draw),
					new("Fishing", FontAwesomeIcon.Fish, new FishingPage(session).Draw),
					currents,
					new("Sightseeing", FontAwesomeIcon.Binoculars, new DiscoveryPage(session.Travel, DiscoveryKind.Sightseeing).Draw),
					new("Address book", FontAwesomeIcon.AddressBook, () => travelUi.DrawAddresses(preferences.DrawBinding)) { Hidden = !session.Travel.Shared.ShowWorldAndHousingUI },
					new("World Visit", FontAwesomeIcon.Globe, travelUi.DrawWorldVisit) { Hidden = !session.Travel.Shared.ShowWorldAndHousingUI },
				]),
				new("Navigation",
				[
					new("Route planner", FontAwesomeIcon.Crosshairs, diagnostics.DrawPlanner, quick, "Movement"),
					zonePage,
					new("Reachability", FontAwesomeIcon.Bullseye, travelUi.DrawReachability),
				]),
				new("Settings",
				[
					new("Shortcuts", FontAwesomeIcon.Keyboard, preferences.DrawShortcuts),
					new("General", FontAwesomeIcon.SlidersH, () => travelUi.DrawSettings(preferences, Setup)),
					new("Navigation", FontAwesomeIcon.Route, () => NavigationSettingsPanel.Draw(NavigationPreferences.Current, Svc.ClientState.TerritoryType, preferences)),
					new("Display", FontAwesomeIcon.Eye, diagnostics.DrawDisplay),
					new("Theme", FontAwesomeIcon.Palette, new ThemePage(session.Travel.Shared.Layout, SaveLayout).Draw),
					new("Map tools", FontAwesomeIcon.MapMarkedAlt, tools.Options),
				]),
				new("Developer",
				[
					new("Runtime diagnostics", FontAwesomeIcon.TachometerAlt, new RuntimeDiagnostics(session).Draw),
					new("Performance", FontAwesomeIcon.Stopwatch, performance.Draw),
					groundPage,
					flightPage,
					new("Walkable grid", FontAwesomeIcon.Th, diagnostics.DrawWalkableGrid),
					new("Collision inspector", FontAwesomeIcon.Cube, diagnostics.DrawCollision),
					new("Layout inspector", FontAwesomeIcon.Sitemap, diagnostics.DrawLayout),
					new("NPC inspector", FontAwesomeIcon.User, new NpcPage(session).Draw),
					new("Travel database", FontAwesomeIcon.Database, DrawDatabase),
					new("Travel diagnostics", FontAwesomeIcon.Bug, DrawTravelDebug),
				]),
			];
			foreach (var category in categories)
				foreach (var item in category.Items)
					pages[item.Id] = item;

			layout = session.Travel.Shared.Layout;
			layout.Upgrade();
			shell = new(categories, layout, SaveLayout, Open, ChooseTheme, overview, Version);
			WorldTravelTheme.Kind = Enum.TryParse<UiThemeKind>(layout.Theme, out var kind) && Enum.IsDefined(kind) ? kind : UiThemeKind.Tireless;
			WorldTravelTheme.Custom = layout.CustomTheme ??= WorldTravelTheme.CustomFrom(UiThemeKind.Tireless);
			active = pages.TryGetValue(layout.ActivePage, out var last) && !last.Hidden ? last : overview;
			active.Category.Last = active;

			SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(720, 460), MaximumSize = new Vector2(float.MaxValue) };
			Size = new Vector2(1100, 720);
			SizeCondition = ImGuiCond.FirstUseEver;
			RespectCloseHotkey = true;
		}
		catch (Exception error)
		{
			diagnostics.Rollback(error);
			throw;
		}
	}

	public void Dispose()
	{
		performance.Dispose();
		zones.Dispose();
		diagnostics.Dispose();
	}
	internal void OpenZoneManagement(bool queue)
	{
		zones.SelectQueue = queue;
		Open(zonePage);
		IsOpen = true;
		BringToFront();
	}

	internal void OpenFromMenu()
	{
		if (!Svc.ClientState.IsLoggedIn) Open(zonePage);
		IsOpen = true;
	}

	internal bool EditingShortcuts => IsOpen && (active == pages["Settings/Shortcuts"] || active == pages["Travel/Address book"]);
	internal void ClearPlanner() { performance.Cancel(); diagnostics.ClearPlanner(); }
	public void StartFrame() { diagnostics.Begin(); performance.Tick(); }
	public void EndFrame() => diagnostics.Finish(IsOpen && active == groundPage);

	internal void SetGroundPreviewRoute(List<Waypoint> route) => diagnostics.Preview(route);

	internal void SaveLayout()
	{
		layout.Version = UiLayout.Latest;
		layout.Theme = WorldTravelTheme.Kind.ToString();
		layout.ActivePage = active.Category.Last.Id;
		Svc.PluginInterface.SavePluginConfig(session.Travel.Shared);
	}

	private void ChooseTheme(UiThemeKind kind)
	{
		if (WorldTravelTheme.Kind != kind || layout.Version == 0)
		{
			WorldTravelTheme.Kind = kind;
			SaveLayout();
		}
		else if (kind == UiThemeKind.Custom) Open(pages["Settings/Theme"]);
	}

	private void Open(NavItem page)
	{
		if (page == active) return;
		active = page;
		if (page.Hidden) return;
		page.Category.Last = page;
		SaveLayout();
	}

	public override void PreDraw()
	{
		shell.DalamudAccent = ImGui.GetStyle().Colors[(int)ImGuiCol.CheckMark];
		WorldTravelTheme.CaptureStyle();
		theme = WorldTravelTheme.Push();
		childPadding = new Vector2(Px(CardPadding), Px(8));
		ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
	}

	public override void PostDraw()
	{
		ImGui.PopStyleVar();
		theme?.Dispose();
		theme = null;
	}

	public override void Draw()
	{
		using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, childPadding);
		using var font = UiFonts.PushText();
		using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
		DrawWindowBackground();
		var moving = activity.Running;
		shell.Sidebar(active, moving);
		ImGui.SameLine(0, 0);
		using var main = ImRaii.Child("##main", ImGui.GetContentRegionAvail(), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
		if (!main) return;
		FillJourney();
		if (shell.JourneyBar(journey)) _travelUi.Stop();

		var bodyHeight = MathF.Max(Px(100), ImGui.GetContentRegionAvail().Y);
		var inspector = layout.ShowInspector ? active.Inspector : null;
		var inspectorWidth = inspector != null ? Px(layout.InspectorWidth) + Px(5) : 0;
		Content(new Vector2(MathF.Max(Px(200), ImGui.GetContentRegionAvail().X - inspectorWidth), bodyHeight));
		if (inspector == null) return;
		ImGui.SameLine(0, 0);
		var width = layout.InspectorWidth;
		Splitter("##inspectorSplit", ref width, -1, bodyHeight);
		layout.InspectorWidth = Math.Clamp(width, 200, 460);
		Inspector(inspector, bodyHeight);
	}

	private void DrawOverview()
	{
		var gap = Px(8);
		var width = ImGui.GetContentRegionAvail().X;
		var left = MathF.Max(Px(340), MathF.Floor((width - gap) / 2.2f));
		using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Px(CardPadding), 0)))
		{
			using (var column = ImRaii.Child("##overviewLeft", new Vector2(left, 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
				if (column) OverviewLeft();
			ImGui.SameLine(0, gap);
			using (var column = ImRaii.Child("##overviewRight", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
				if (column) OverviewRight();
		}
	}

	private void OverviewLeft()
	{
		using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, childPadding);
		var busy = activity.Running || session.Guide.Path.Count > 0;
		using (var card = BeginCard(L.T("Travel to")))
		{
			var back = card.HeaderControl(_travelUi.DestinationKindsWidth);
			_travelUi.DrawDestinationKinds(busy);
			ImGui.SetCursorScreenPos(back);
			_travelUi.DrawDestinationRows(busy);
			var previewWidth = ImGui.CalcTextSize(L.T("Preview route")).X + Px(24);
			var actionWidth = ImGui.GetContentRegionAvail().X - previewWidth - Px(6);
			var buttonHeight = ImGui.GetFrameHeight() + Px(4);
			if (busy)
			{
				if (Button(L.T("Stop navigation"), ButtonKind.Danger, actionWidth, buttonHeight)) _travelUi.Stop();
				if (ImGui.IsItemHovered()) ImGui.SetTooltip(StopHint);
			}
			else
				using (ImRaii.Disabled(!_travelUi.CanStart))
					if (Button(L.T("Start travel"), ButtonKind.Primary, actionWidth, buttonHeight)) _travelUi.StartSelected();
			ImGui.SameLine(0, Px(6));
			using (ImRaii.Disabled(busy || !_travelUi.CanStart || _travelUi.PreviewPending))
				if (Button(L.T("Preview route"), ButtonKind.Normal, previewWidth, buttonHeight)) _travelUi.PreviewSelected();
			if (busy && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Available when no route is running");
			_travelUi.DrawTravelNotes();
		}
		var steps = _travelUi.RouteSteps.Count;
		using (BeginCard(L.T("Route"), steps == 0 ? null : steps == 1 ? "1 step" : $"{steps} steps"))
			_travelUi.DrawRoute();
		using (var card = BeginCard(L.T("Movement")))
		{
			var back = card.HeaderControl(NavigationSettingsPanel.StyleComboWidth(), ImGui.GetFrameHeight() / ImGuiHelpersScale);
			NavigationSettingsPanel.DrawStyleCombo(NavigationPreferences.Current);
			ImGui.SetCursorScreenPos(back);
			NavigationSettingsPanel.DrawQuick(NavigationPreferences.Current, Svc.ClientState.TerritoryType);
		}
	}

	private void OverviewRight()
	{
		using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, childPadding);
		using (var card = BeginCard(L.T("Zone data"), zones.OverviewMeta, inline: true))
		{
			var back = card.HeaderControl(ZonePage.ScopeWidth);
			zones.DrawScope();
			ImGui.SetCursorScreenPos(back);
			zones.DrawOverview(() => Open(zonePage));
		}
		export.Draw();
		if (_travelUi.LatestReport is { } report)
			using (BeginCard(L.T("Route activity")))
				_travelUi.DrawRouteActivity(report);
		if (_travelUi.HasComparison)
			using (BeginCard(L.T("Compare profiles")))
				_travelUi.DrawComparison();
	}

	private void FillJourney()
	{
		var steps = _travelUi.RouteSteps;
		var stepIndex = steps.Count == 0 ? -1 : _travelUi.RouteStepIndex;
		var index = Math.Clamp(stepIndex, 0, Math.Max(0, steps.Count - 1));
		var seconds = 0f;
		var gil = 0ul;
		uint teleport = 0;
		for (var i = index; i < steps.Count; i++)
		{
			seconds += steps[i].Cost;
			gil += steps[i].GilCost;
			if (teleport == 0 && steps[i].GilCost > 0) teleport = steps[i].ToTerritoryId;
		}

		journey.Running = activity.Running;
		journey.Outcome = !activity.Running && activity.ShowingOutcome ? activity.Outcome : NavigationActivity.Result.None;
		journey.Stops = steps.Count;
		journey.Step = stepIndex;
		journey.Goal = steps.Count == 0 ? string.Empty : _travelUi.StepGoal(steps[^1]);
		journey.Tooltip = null;
		if (journey.Outcome != NavigationActivity.Result.None)
			(journey.Title, journey.Note) = (activity.OutcomeTitle, activity.OutcomeDetail);
		else if (activity.Running)
		{
			journey.Title = stepIndex >= 0 ? $"{index + 1}/{steps.Count}  {WorldTravelUI.StepViaLabel(steps[index])}" : activity.Planning ?? activity.Title;
			journey.Tooltip = $"{activity.FullTitle}\n{Clock(activity.Elapsed)}";
		}
		else
		{
			var here = Svc.ClientState.TerritoryType;
			journey.Title = here == 0 ? "Tireless Navigation" : TravelTerritories.TerritoryName(here);
			journey.Note = L.T("No route yet");
		}

		var culture = System.Globalization.CultureInfo.CurrentCulture;
		var territory = session.Territory;
		var progress = territory.LoadTaskProgress;
		journey.Facts.Clear();
		journey.Facts.Add(new(L.T("Arrival"), steps.Count == 0 ? "-" : $"~{Clock(TimeSpan.FromSeconds(seconds))}",
			steps.Count == 0 ? null : string.Format(culture, L.T("{0} steps"), steps.Count - index), pages["Navigation/Route planner"]));
		journey.Facts.Add(new(L.T("Teleport"), steps.Count == 0 ? "-" : $"{gil:N0} gil",
			teleport == 0 ? null : TravelTerritories.TerritoryName(teleport), pages["Settings/General"]));
		journey.Facts.Add(new(L.T("Zone data"), progress >= 0 ? $"{progress * 100:F0}%" : L.T(territory.Map != null ? "Ready" : "Not ready"),
			null, zonePage, progress));
	}

	private void Splitter(string id, ref float width, float direction, float height)
	{
		ImGui.SameLine(0, 0);
		var start = ImGui.GetCursorScreenPos();
		var size = new Vector2(Px(5), height);
		ImGui.InvisibleButton(id, size);
		var hot = ImGui.IsItemHovered() || ImGui.IsItemActive();
		if (hot) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
		var x = start.X + size.X / 2;
		ImGui.GetWindowDrawList().AddLine(new Vector2(x, start.Y), new Vector2(x, start.Y + height), U32(hot ? Accent : Line), hot ? Px(2) : 1);
		if (ImGui.IsItemActive()) width += direction * ImGui.GetIO().MouseDelta.X / ImGuiHelpersScale;
		if (ImGui.IsItemDeactivated()) SaveLayout();
		ImGui.SameLine(0, 0);
	}

	private static float ImGuiHelpersScale => Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;

	private void Content(Vector2 size)
	{
		using var content = ImRaii.Child("##content", size, false, ImGuiWindowFlags.NoScrollbar);
		if (!content) return;
		shell.Heading(active);
		using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Px(CardPadding), Px(4)))
			.Push(ImGuiStyleVar.ItemSpacing, new Vector2(Px(7), Px(6)));
		using var body = ImRaii.Child("##body", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
		if (!body) return;
		failures.Draw();
		active.Draw();
	}

	private void Inspector(Action draw, float height)
	{
		using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Bar with { W = IsPride(ThemePart.Bars) ? 0.32f : 1 });
		using var pane = ImRaii.Child("##inspector", new Vector2(Px(layout.InspectorWidth), height), false, ImGuiWindowFlags.NoScrollbar);
		if (!pane) return;
		var start = ImGui.GetCursorScreenPos();
		var header = Px(28);
		var list = ImGui.GetWindowDrawList();
		list.AddLine(start + new Vector2(0, header - 1), start + new Vector2(ImGui.GetContentRegionAvail().X, header - 1), U32(Line));
		list.AddText(start + new Vector2(Px(10), (header - ImGui.GetTextLineHeight()) / 2), U32(Text3), "INSPECTOR");
		list.AddText(start + new Vector2(Px(10) + ImGui.CalcTextSize("INSPECTOR  ").X, (header - ImGui.GetTextLineHeight()) / 2), U32(Text4), active.InspectorTitle);
		ImGui.Dummy(new Vector2(0, header));
		using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Px(8), Px(6)))
			.Push(ImGuiStyleVar.ItemSpacing, new Vector2(Px(6), Px(4)));
		using var body = ImRaii.Child("##inspectorBody", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
		if (body) draw();
	}

	private void DrawDatabase()
	{
		if (_travelUi.DrawDatabase())
			Open(overview);
	}

	private void DrawTravelDebug()
	{
		export.Draw();
		using var tabs = ImRaii.TabBar("##TravelDebugTabs");
		if (!tabs)
			return;
		using (var settings = ImRaii.TabItem(L.T("Settings")))
			if (settings)
				_travelUi.DrawDebugSettings();
		using (var data = ImRaii.TabItem("Travel data"))
			if (data)
				_travelUi.DrawData();
	}
}
