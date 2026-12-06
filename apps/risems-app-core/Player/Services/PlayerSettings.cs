using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;

namespace Rise.App.Player;

internal static class PlayerSettings
{
    private const string KeyVisualisation = "Player.Visualisation";
    private const string KeyVisualiserMode = "Player.VisualiserMode";
    private const string KeyAppTheme = "App.Theme";

    internal static (AudioVisualisation Visualisation, bool VisualiserMode) Load()
    {
        var vis = AudioVisualisation.Ambience;
        var visMode = false;

        try
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            if (values.TryGetValue(KeyVisualisation, out var visObj) && visObj is string visStr &&
                Enum.TryParse<AudioVisualisation>(visStr, out var parsedVis) && Enum.IsDefined(parsedVis))
            {
                vis = parsedVis;
            }
            if (values.TryGetValue(KeyVisualiserMode, out var modeObj) && modeObj is bool b)
            {
                visMode = b;
            }
                }
                catch { }

                return (vis, visMode);
            }

            internal static void Save(AudioVisualisation visualisation, bool visualiserMode)
            {
                try
                {
                    var values = ApplicationData.Current.LocalSettings.Values;
                    values[KeyVisualisation] = visualisation.ToString();
                    values[KeyVisualiserMode] = visualiserMode;
        }
        catch { }
    }

    internal static ElementTheme LoadTheme()
    {
        try
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            if (values.TryGetValue(KeyAppTheme, out var obj) && obj is string str &&
                Enum.TryParse<ElementTheme>(str, out var theme) && Enum.IsDefined(theme))
            {
                return theme;
            }
        }
        catch { }
        return ElementTheme.Default;
    }

    internal static void SaveTheme(ElementTheme theme)
    {
        try
        {
            ApplicationData.Current.LocalSettings.Values[KeyAppTheme] = theme.ToString();
        }
        catch { }
    }

    // Language tags: "en-GB" (default), "en-US", "es-ES". Empty means follow the system language.
    internal static string LoadLanguage()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("App.Language", out var obj) && obj is string s
                && SupportedLanguages.Contains(s))
                return s;
        }
        catch { }
        return "en-GB";
    }

    internal static void SaveLanguage(string tag)
    {
        try { ApplicationData.Current.LocalSettings.Values["App.Language"] = tag; }
        catch { }
    }

    internal static readonly string[] SupportedLanguages = { "en-GB", "en-US", "es-ES" };

    // Subtitle appearance. Colours are #RRGGBB and map to mpv's sub-* properties.
    internal sealed record SubtitleStyle(
        int FontSize,
        string TextColour,
        bool Outline,
        string OutlineColour,
        int OutlineSize,
        int ShadowDepth,
        bool Background,
        string BackgroundColour,
        int BackgroundOpacity,
        int BottomMargin,
        int Padding = 8,
        int CornerRadius = 6,
        int BlurRadius = 6,
        string FontFamily = "")
    {
        public static SubtitleStyle Default { get; } = new(55, "#FFFFFF", false, "#000000", 3, 2, false, "#000000", 75, 22, 8, 6, 6, "");

        // mpv property writes for this style, as (name, value) pairs.
        public IEnumerable<(string Name, string Value)> ToMpvProperties()
        {
            var opacity = (int)Math.Round(BackgroundOpacity * 255 / 100.0);
            yield return ("sub-font-size", FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
            yield return ("sub-color", MpvColour(TextColour, 255));
            yield return ("sub-border-style", Background ? "opaque-box" : "outline-and-shadow");
            yield return ("sub-border-size", (Outline ? OutlineSize : 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
            yield return ("sub-border-color", MpvColour(OutlineColour, 255));
            yield return ("sub-shadow-offset", ShadowDepth.ToString(System.Globalization.CultureInfo.InvariantCulture));
            yield return ("sub-back-color", Background ? MpvColour(BackgroundColour, opacity) : MpvColour("#000000", 0));
            yield return ("sub-margin-y", BottomMargin.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // The WinUI overlay renders the subtitles, so mpv's own drawing is switched off.
        public static string MpvVisibility => "no";

        // mpv colours are #AARRGGBB.
        private static string MpvColour(string rgb, int alpha) => $"#{alpha:X2}{rgb.Substring(1)}";
    }

    internal static SubtitleStyle LoadSubtitleStyle()
    {
        var d = SubtitleStyle.Default;
        try
        {
            var v = ApplicationData.Current.LocalSettings.Values;
            return new SubtitleStyle(
                FontSize: ReadInt(v, "Subtitle.FontSize", d.FontSize, 20, 120),
                TextColour: ReadColour(v, "Subtitle.TextColour", d.TextColour),
                Outline: !v.TryGetValue("Subtitle.Outline", out var o) || o is not bool ob || ob,
                OutlineColour: ReadColour(v, "Subtitle.OutlineColour", d.OutlineColour),
                OutlineSize: ReadInt(v, "Subtitle.OutlineSize", d.OutlineSize, 0, 10),
                ShadowDepth: ReadInt(v, "Subtitle.ShadowDepth", d.ShadowDepth, 0, 10),
                Background: v.TryGetValue("Subtitle.Background", out var bg) && bg is bool bgb && bgb,
                BackgroundColour: ReadColour(v, "Subtitle.BackgroundColour", d.BackgroundColour),
                BackgroundOpacity: ReadInt(v, "Subtitle.BackgroundOpacity", d.BackgroundOpacity, 0, 100),
                BottomMargin: ReadInt(v, "Subtitle.BottomMargin", d.BottomMargin, 0, 60),
                Padding: ReadInt(v, "Subtitle.Padding", d.Padding, 0, 40),
                CornerRadius: ReadInt(v, "Subtitle.CornerRadius", d.CornerRadius, 0, 40),
                BlurRadius: ReadInt(v, "Subtitle.BlurRadius", d.BlurRadius, 0, 30),
                FontFamily: v.TryGetValue("Subtitle.FontFamily", out var ff) && ff is string ffs ? ffs : d.FontFamily);
        }
        catch { return d; }
    }

    internal static void SaveSubtitleStyle(SubtitleStyle style)
    {
        try
        {
            var v = ApplicationData.Current.LocalSettings.Values;
            v["Subtitle.FontSize"] = style.FontSize;
            v["Subtitle.TextColour"] = style.TextColour;
            v["Subtitle.Outline"] = style.Outline;
            v["Subtitle.OutlineColour"] = style.OutlineColour;
            v["Subtitle.OutlineSize"] = style.OutlineSize;
            v["Subtitle.ShadowDepth"] = style.ShadowDepth;
            v["Subtitle.Background"] = style.Background;
            v["Subtitle.BackgroundColour"] = style.BackgroundColour;
            v["Subtitle.BackgroundOpacity"] = style.BackgroundOpacity;
            v["Subtitle.BottomMargin"] = style.BottomMargin;
            v["Subtitle.Padding"] = style.Padding;
            v["Subtitle.CornerRadius"] = style.CornerRadius;
            v["Subtitle.BlurRadius"] = style.BlurRadius;
            v["Subtitle.FontFamily"] = style.FontFamily;
        }
        catch { }
    }

    private static int ReadInt(Windows.Foundation.Collections.IPropertySet v, string key, int fallback, int min, int max) =>
        v.TryGetValue(key, out var o) && o is int i ? Math.Clamp(i, min, max) : fallback;

    private static string ReadColour(Windows.Foundation.Collections.IPropertySet v, string key, string fallback) =>
        v.TryGetValue(key, out var o) && o is string s && s.Length == 7 && s[0] == '#' ? s : fallback;

    internal static bool LoadAdvancedMode()
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.AdvancedMode", out var obj) && obj is bool b && b;
        }
        catch { return false; }
    }

    internal static void SaveAdvancedMode(bool enabled)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.AdvancedMode"] = enabled; }
        catch { }
    }

    internal static int LoadVolume()
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.Volume", out var obj) && obj is int i
                ? Math.Clamp(i, 0, 100)
                : 100;
        }
        catch { return 100; }
    }

    internal static void SaveVolume(int volume)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.Volume"] = Math.Clamp(volume, 0, 100); }
        catch { }
    }

    internal static string LoadNowPlayingBackdrop()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.NowPlayingBackdrop", out var obj)
                && obj is string s && s is "Acrylic" or "Mica" or "Tabbed")
                return s;
        }
        catch { }
        return "Mica";
    }

    internal static void SaveNowPlayingBackdrop(string backdrop)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.NowPlayingBackdrop"] = backdrop; }
        catch { }
    }

    internal static (bool ShowMenu, bool ShowProperties, bool ShowConvert) LoadAmmContextMenu()
    {
        try
        {
            var v = ApplicationData.Current.LocalSettings.Values;
            bool menu = !v.TryGetValue("Amm.ShowContextMenu", out var m) || m is not bool mb || mb;
            bool props = !v.TryGetValue("Amm.ShowProperties", out var p) || p is not bool pb || pb;
            bool conv = !v.TryGetValue("Amm.ShowConvert", out var c) || c is not bool cb || cb;
            return (menu, props, conv);
        }
        catch { return (true, true, true); }
    }

    internal static void SaveAmmContextMenu(bool showMenu, bool showProperties, bool showConvert)
    {
        try
        {
            var v = ApplicationData.Current.LocalSettings.Values;
            v["Amm.ShowContextMenu"] = showMenu;
            v["Amm.ShowProperties"] = showProperties;
            v["Amm.ShowConvert"] = showConvert;
        }
        catch { }
    }

    // Colours are on for every source except the built-in visualiser palette.
    internal static bool LoadUseAlbumArtVisualiserColors() => LoadVisualiserColourSource() != "BuiltIn";

    internal static void SaveUseAlbumArtVisualiserColors(bool value)
    {
        SaveVisualiserColourSource(value ? "AlbumArt" : "BuiltIn");
    }

    // Values: "AlbumArt", "SystemAccent", "BuiltIn", "Custom".
    internal static string LoadVisualiserColourSource()
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.VisualiserColourSource", out var val) && val is string s
                ? s
                : "AlbumArt";
        }
        catch { return "AlbumArt"; }
    }

    internal static void SaveVisualiserColourSource(string value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.VisualiserColourSource"] = value; }
        catch { }
    }

    // Stored as comma-separated #RRGGBB values; between 1 and 8 entries.
    internal static List<string> LoadCustomVisualiserColours()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.CustomVisualiserColours", out var val) && val is string s)
            {
                var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length > 0) return parts.Take(8).ToList();
            }
        }
        catch { }
        return new List<string> { "#FF3B30" };
    }

    internal static void SaveCustomVisualiserColours(IEnumerable<string> colours)
    {
        try
        {
            var list = colours.Take(8).ToList();
            if (list.Count == 0) list.Add("#FF3B30");
            ApplicationData.Current.LocalSettings.Values["Player.CustomVisualiserColours"] = string.Join(",", list);
        }
        catch { }
    }

    internal static double LoadSidebarWidth(double fallback)
    {
        try { return ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.SidebarWidth", out var val) && val is double d ? d : fallback; }
        catch { return fallback; }
    }

    internal static void SaveSidebarWidth(double width)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.SidebarWidth"] = width; }
        catch { }
    }

    internal static bool LoadLyricsInternetFallback()
    {
        try { return !ApplicationData.Current.LocalSettings.Values.TryGetValue("Lyrics.InternetFallback", out var val) || val is not bool b || b; }
        catch { return true; }
    }

    internal static void SaveLyricsInternetFallback(bool value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Lyrics.InternetFallback"] = value; }
        catch { }
    }

    internal static bool LoadLyricsLrclib()
    {
        try { return !ApplicationData.Current.LocalSettings.Values.TryGetValue("Lyrics.Lrclib", out var val) || val is not bool b || b; }
        catch { return true; }
    }

    internal static void SaveLyricsLrclib(bool value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Lyrics.Lrclib"] = value; }
        catch { }
    }

    internal static bool LoadLyricsUnison()
    {
        try { return !ApplicationData.Current.LocalSettings.Values.TryGetValue("Lyrics.Unison", out var val) || val is not bool b || b; }
        catch { return true; }
    }

    internal static void SaveLyricsUnison(bool value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Lyrics.Unison"] = value; }
        catch { }
    }

    internal static bool LoadLyricsEmbed()
    {
        try { return ApplicationData.Current.LocalSettings.Values.TryGetValue("Lyrics.EmbedFound", out var val) && val is bool b && b; }
        catch { return false; }
    }

    internal static void SaveLyricsEmbed(bool value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Lyrics.EmbedFound"] = value; }
        catch { }
    }

    internal const int MinCrossfadeSeconds = 1;
    internal const int MaxCrossfadeSeconds = 12;

    internal static bool LoadCrossfadeEnabled()
    {
        try { return ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.Crossfade.Enabled", out var val) && val is bool b && b; }
        catch { return false; }
    }

    internal static void SaveCrossfadeEnabled(bool value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.Crossfade.Enabled"] = value; }
        catch { }
    }

    internal static int LoadCrossfadeSeconds()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.Crossfade.Seconds", out var val) && val is int i)
                return Math.Clamp(i, MinCrossfadeSeconds, MaxCrossfadeSeconds);
        }
        catch { }
        return 3;
    }

    internal static void SaveCrossfadeSeconds(int seconds)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.Crossfade.Seconds"] = Math.Clamp(seconds, MinCrossfadeSeconds, MaxCrossfadeSeconds); }
        catch { }
    }

    internal static (int Width, int Height)? LoadWindowSize()
    {
        try
        {
            var v = ApplicationData.Current.LocalSettings.Values;
            if (v.TryGetValue("Window.Width", out var w) && w is int width
                && v.TryGetValue("Window.Height", out var h) && h is int height
                && width >= 360 && height >= 300)
                return (width, height);
        }
        catch { }
        return null;
    }

    internal static void SaveWindowSize(int width, int height)
    {
        try
        {
            var v = ApplicationData.Current.LocalSettings.Values;
            v["Window.Width"] = width;
            v["Window.Height"] = height;
        }
        catch { }
    }

    internal static bool LoadHasSeenWelcome()
    {
        try { return ApplicationData.Current.LocalSettings.Values["Player.HasSeenWelcome"] is true; }
        catch { return false; }
    }

    internal static void SaveHasSeenWelcome()
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.HasSeenWelcome"] = true; }
        catch { }
    }

    internal static bool IsComponentEnabled(string key)
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.TryGetValue($"Component.{key}.Enabled", out var raw) && raw is bool b ? b : true;
        }
        catch { return true; }
    }

}
