using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using MappingTheRealm.Navigation.TravelUI;
using MappingTheRealm.Runtime;
using System;
using System.Globalization;
using System.Numerics;
using static MappingTheRealm.Navigation.TravelUI.UiWidgets;

namespace MappingTheRealm.Navigation;

/// <summary>What happened in the last hours, to look at in the morning.</summary>
/// <param name="running">The name of the trip that is running and its time in seconds, if there is one.</param>
internal sealed class SummaryPage(TripDiary diary, ProblemLog problems, Func<(string Name, float Seconds)?> running)
{
    private static readonly string[] Periods = ["12 hours", "24 hours", "7 days"];
    private static readonly int[] Hours = [12, 24, 168];
    private readonly string[] labels = new string[Periods.Length];
    private TripSummary? summary;
    private long read;
    private int period;
    private float cards;

    internal void Draw()
    {
        for (var i = 0; i < Periods.Length; i++) labels[i] = L.T(Periods[i]);
        var changed = Segmented("##period", labels, ref period);
        var now = DateTime.UtcNow;
        if (summary == null || changed || Environment.TickCount64 - read > 2000)
        {
            read = Environment.TickCount64;
            summary = diary.Since(now.AddHours(-Hours[period]), now, problems.Open && problems.Problems.Count > 0 ? problems.Problems[^1] : null);
        }
        ImGui.SameLine();
        if (Button(L.T("Copy as text"), ButtonKind.Normal)) ImGui.SetClipboardText(summary.Text(now));
        ImGui.SameLine();
        if (Button(L.T("Clear") + "##summary", ButtonKind.Normal))
        {
            diary.Clear();
            summary = null;
            return;
        }

        var last = summary;
        // As high as they were the last time.
        var height = cards > 0 ? cards : Px(190);
        using (var left = Column("##summaryTrips", 0, 2, height))
            if (left)
            {
                using (BeginCard(L.T("Trips"), last.Trips.ToString(CultureInfo.CurrentCulture)))
                {
                    ValueRow(L.T("Arrived"), Count(last.Arrived));
                    ValueRow(L.T("Failed"), Count(last.Failed));
                    ValueRow(L.T("Stopped"), Count(last.Stopped), L.T("Stopped by you or by the plugin that asked for the trip."));
                    ValueRow(L.T("Time on the way"), TripSummary.Time(last.Travelled));
                    if (running() is { } trip) ValueRow(L.T("Running now"), TripSummary.Time(trip.Seconds), trip.Name);
                    else ValueRow(L.T("Last trip ended"), last.LastEnd is { } end ? When(end) : "-",
                        L.T("When this is long ago, look at the plugin that asks for the trips."));
                }
                cards = ImGui.GetCursorPosY();
            }
        using (var right = Column("##summaryStuck", 1, 2, height))
            if (right)
                using (BeginCard(L.T("Getting stuck"), last.Travelled > 0 ? $"{Math.Min(100, 100 * last.Lost / last.Travelled):F0}% {L.T("of the time")}" : null))
                {
                    ValueRow(L.T("Times stuck"), Count(last.Stuck), L.T("Failed jumps count too."));
                    ValueRow(L.T("Time lost"), TripSummary.Time(last.Lost));
                    ValueRow(L.T("Started over from an aetheryte"), Count(last.Restarts),
                        L.T("The trip did not get anywhere for minutes, so it teleported and planned again."));
                    ValueRow(L.T("Slow planning"), Count(last.SlowPlans));
                    ValueRow(L.T("Bad places"), last.Worst.Length < TripSummary.MostPlaces ? Count(last.Worst.Length) : $"{TripSummary.MostPlaces}+");
                }

        using var below = Column("##summaryBelow", 0, 1);
        if (!below) return;
        using (BeginCard(L.T("Worst places")))
            if (last.Worst.Length == 0) Note(L.T("It did not get stuck in this time."));
            else DrawPlaces(last.Worst);
        if (last.Failures.Length == 0) return;
        using (BeginCard(L.T("Trips that failed"), last.Failed > last.Failures.Length ? $"{last.Failures.Length} / {last.Failed}" : null))
            foreach (var trip in last.Failures)
            {
                ImGui.TextColored(WorldTravelTheme.Text3, When(trip.Start));
                ImGui.SameLine(0, Px(8));
                ImGui.TextWrapped(trip.Name);
                if (trip.Why != null) Note(trip.Why);
            }
    }

    private static void DrawPlaces(BadPlace[] places)
    {
        using var table = ImRaii.Table("##places", 4, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        ImGui.TableSetupColumn(L.T("Zone"), ImGuiTableColumnFlags.WidthStretch, 2.4f);
        ImGui.TableSetupColumn(L.T("Position"), ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn(L.T("Times stuck"), ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn(L.T("Time lost"), ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableHeadersRow();
        foreach (var place in places)
        {
            ImGui.TableNextRow();
            Cell(place.ZoneName);
            Cell(FormattableString.Invariant($"{place.Position.X:F0}, {place.Position.Y:F0}, {place.Position.Z:F0}"));
            Cell(Count(place.Times));
            Cell(TripSummary.Time(place.Seconds));
        }

        static void Cell(string text)
        {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(text);
        }
    }

    private static string Count(int count) => count.ToString(CultureInfo.CurrentCulture);

    private static string When(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return local.ToString(local.Date == DateTime.Now.Date ? "HH:mm" : "ddd HH:mm", CultureInfo.CurrentCulture);
    }
}
