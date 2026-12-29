using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using static MappingTheRealm.Navigation.TravelUI.UiWidgets;
using static MappingTheRealm.Navigation.TravelUI.WorldTravelTheme;

namespace MappingTheRealm.Navigation.TravelUI;

/// <summary>The route as a line of stops, and the logo drawn from the same line. Both follow the theme's colours.</summary>
internal static class RouteLine
{
    private const int MostStops = 16, LogoPieces = 56;

    /// <summary>Draws a way with its stops. The part before <paramref name="step"/> is done; -1 is a route that hasn't started.</summary>
    internal static void Draw(ImDrawListPtr draw, Vector2 start, float width, int stops, int step, bool moving, float thickness = 3)
    {
        if (stops <= 0 || width < Px(24)) return;
        var line = Px(thickness);
        var dot = line * 1.25f;
        var end = start + new Vector2(width, 0);
        var done = step < 0 ? 0 : Math.Clamp((float)step / stops, 0, 1);
        var reached = start.X + width * done;
        draw.AddLine(start, end, U32(Line2), line);
        if (done > 0) Fill(draw, start, reached, width, line);
        if (moving && step >= 0 && step < stops) Steps(draw, new Vector2(reached, start.Y), width / stops, line, done);

        if (stops <= MostStops)
            for (var i = 1; i < stops; i++)
            {
                var fraction = (float)i / stops;
                var center = start + new Vector2(width * fraction, 0);
                draw.AddCircleFilled(center, dot + line * 0.6f, U32(Pane), 16);
                draw.AddCircleFilled(center, dot, U32(i <= step ? Way(fraction) : Line2), 16);
            }
        draw.AddCircleFilled(start, dot, U32(Way(0)), 16);
        Goal(draw, end, line * 2.1f, step >= stops);
        if (step >= 0 && step < stops) Here(draw, new Vector2(reached, start.Y), line * 2f, done, moving);
    }

    /// <summary>A plain bar in the same look. A negative fraction only shows that something is going on.</summary>
    internal static void Bar(ImDrawListPtr draw, Vector2 start, float width, float fraction, float thickness = 3)
    {
        var line = Px(thickness);
        draw.AddRectFilled(start - new Vector2(0, line / 2), start + new Vector2(width, line / 2), U32(Line2), line / 2);
        if (fraction < 0)
        {
            var part = width * 0.28f;
            var at = (float)(ImGui.GetTime() * 0.45 % 1) * (width + part) - part;
            var left = MathF.Max(0, at);
            var right = MathF.Min(width, at + part);
            if (right > left) draw.AddRectFilled(start + new Vector2(left, -line / 2), start + new Vector2(right, line / 2), U32(Accent), line / 2);
        }
        else if (fraction > 0) Fill(draw, start, start.X + width * MathF.Min(fraction, 1), width, line);
    }

    private static Vector4 Way(float fraction) => IsPride(ThemePart.Route) ? RainbowAt(fraction) : Along(fraction);

    private static void Fill(ImDrawListPtr draw, Vector2 start, float reached, float width, float line)
    {
        var min = start - new Vector2(0, line / 2);
        var max = new Vector2(reached, start.Y + line / 2);
        if (IsPride(ThemePart.Route)) { RainbowFill(draw, min, max); return; }
        var (left, right) = (U32(Way(0)), U32(Way((reached - start.X) / width)));
        draw.AddRectFilledMultiColor(min, max, left, right, right, left);
    }

    // Footsteps towards the next stop.
    private static void Steps(ImDrawListPtr draw, Vector2 from, float length, float line, float done)
    {
        const int count = 3;
        for (var i = 0; i < count; i++)
        {
            var along = (float)((ImGui.GetTime() * 0.55 + (double)i / count) % 1);
            var alpha = MathF.Sin(along * MathF.PI);
            draw.AddCircleFilled(from + new Vector2(length * along, 0), line * 0.62f, U32(Way(done) with { W = alpha }), 10);
        }
    }

    private static void Here(ImDrawListPtr draw, Vector2 center, float radius, float fraction, bool moving)
    {
        var color = Way(fraction);
        if (moving)
        {
            var wave = (float)(ImGui.GetTime() * 0.8 % 1);
            draw.AddCircleFilled(center, radius * (1 + wave), U32(color with { W = 0.28f * (1 - wave) }), 24);
        }
        draw.AddCircleFilled(center, radius, U32(Pane), 20);
        draw.AddCircle(center, radius - Px(0.75f), U32(color), 20, Px(1.75f));
        draw.AddCircleFilled(center, radius * 0.42f, U32(color), 14);
    }

    private static void Goal(ImDrawListPtr draw, Vector2 center, float radius, bool reached)
    {
        var color = IsPride(ThemePart.Route) ? RainbowAt(1) : TravelUI.WorldTravelTheme.Goal;
        if (!reached) draw.AddCircleFilled(center, radius, U32(Pane), 4);
        Diamond(draw, center, radius, color, reached);
    }

    /// <summary>The sign of a destination: a crystal seen from the front.</summary>
    internal static void Diamond(ImDrawListPtr draw, Vector2 center, float radius, Vector4 color, bool filled)
    {
        var side = radius * 0.78f;
        var (top, right, bottom, left) = (center - new Vector2(0, radius), center + new Vector2(side, 0), center + new Vector2(0, radius), center - new Vector2(side, 0));
        draw.AddQuadFilled(top, right, bottom, left, U32(filled ? color : color with { W = 0.3f }));
        draw.AddQuad(top, right, bottom, left, U32(color), Px(1.5f));
    }

    /// <summary>The logo: a way that never ends. While the character travels, a light runs along it.</summary>
    internal static void Logo(ImDrawListPtr draw, Vector2 center, float width, bool moving)
    {
        var line = width * 0.105f;
        var half = width / 2 - line;
        var pride = IsPride(ThemePart.Icons);
        for (var i = 0; i < LogoPieces; i++) draw.PathLineTo(Loop(center, half, (float)i / LogoPieces));
        var first = draw.VtxBuffer.Size;
        draw.PathStroke(uint.MaxValue, ImDrawFlags.Closed, line);
        // One line in one go keeps the edges smooth. The colours come afterwards and leave the soft edge as it is.
        for (var i = first; i < draw.VtxBuffer.Size; i++)
        {
            ref var corner = ref draw.VtxBuffer.Ref(i);
            var fraction = (corner.Pos.X - center.X + half) / (2 * half);
            corner.Col = U32(pride ? RainbowAt(fraction) : Mark(fraction)) & 0x00FFFFFF | corner.Col & 0xFF000000;
        }
        var light = Loop(center, half, moving ? (float)(ImGui.GetTime() * 0.35 % 1) : 0);
        draw.AddCircleFilled(light, line * 1.35f, U32(WorldTravelTheme.Bar with { W = 1 }), 20);
        draw.AddCircleFilled(light, line * 0.85f, U32(Text), 16);
    }

    private static Vector4 Mark(float fraction) => Kind == UiThemeKind.Custom ? Custom.Icons.Color : Along(fraction);

    // A lemniscate, starting at its right end.
    private static Vector2 Loop(Vector2 center, float half, float fraction)
    {
        var (sin, cos) = MathF.SinCos(fraction * MathF.Tau);
        var scale = half / (1 + sin * sin);
        return center + new Vector2(cos * scale, sin * cos * scale * 1.18f);
    }
}
