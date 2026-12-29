using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using MappingTheRealm.Navigation.TravelUI;
using System;
using System.IO;

namespace MappingTheRealm.Navigation;

/// <summary>Barlow, drawn after road signs. Dalamud's own font is used for its theme and for languages Barlow has no letters for.</summary>
internal static class UiFonts
{
    private const string Medium = "BarlowSemiCondensed-Medium.ttf", SemiBold = "BarlowSemiCondensed-SemiBold.ttf";
    private static readonly Handle text = new(Medium, 1.06f), strong = new(SemiBold, 1.06f), title = new(SemiBold, 1.5f);

    internal static IDisposable? PushText() => text.Push();

    internal static IDisposable? PushStrong() => strong.Push();

    internal static IDisposable? PushTitle() => title.Push();

    internal static void Dispose()
    {
        text.Dispose();
        strong.Dispose();
        title.Dispose();
    }

    private sealed class Handle(string file, float scale) : IDisposable
    {
        // Arrows and other signs that Barlow lacks.
        private static readonly ushort[] Signs = [0x2010, 0x2027, 0x2030, 0x205E, 0x2190, 0x21FF, 0x2200, 0x22FF, 0x25A0, 0x26FF, 0];

        private IFontHandle? font;
        private bool missing;

        internal IDisposable? Push()
        {
            if (WorldTravelTheme.Kind == UiThemeKind.Dalamud || !L.Latin || missing) return null;
            if (font == null)
            {
                var path = Path.Combine(Svc.PluginInterface.AssemblyLocation.Directory!.FullName, "Fonts", file);
                if (!File.Exists(path))
                {
                    missing = true;
                    return null;
                }
                font = Svc.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(toolkit =>
                {
                    var size = UiBuilder.DefaultFontSizePx * scale;
                    var added = toolkit.AddFontFromFile(path, new SafeFontConfig { SizePx = size });
                    toolkit.AddDalamudAssetFont(Dalamud.DalamudAsset.NotoSansCjkMedium,
                        new SafeFontConfig { SizePx = size, MergeFont = added, GlyphRanges = Signs });
                    toolkit.AttachExtraGlyphsForDalamudLanguage(new SafeFontConfig { SizePx = size, MergeFont = added });
                }));
            }
            return font.Available ? font.Push() : null;
        }

        public void Dispose() => font?.Dispose();
    }
}
