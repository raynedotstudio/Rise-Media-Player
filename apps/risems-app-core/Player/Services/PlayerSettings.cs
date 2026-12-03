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
    private const string KeyLayoutMode = "Player.LayoutMode";
    private const string KeyAppTheme = "App.Theme";

    internal static (AudioVisualisation Visualisation, bool VisualiserMode, PlayerLayoutMode LayoutMode) Load()
    {
        var vis = AudioVisualisation.AlbumArt;
        var visMode = false;
        var layout = PlayerLayoutMode.Default;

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
            if (values.TryGetValue(KeyLayoutMode, out var layoutObj) && layoutObj is string layoutStr &&
                Enum.TryParse<PlayerLayoutMode>(layoutStr, out var parsedLayout) && Enum.IsDefined(parsedLayout))
            {
                layout = parsedLayout;
            }
        }
        catch { }

        return (vis, visMode, layout);
    }

    internal static void Save(AudioVisualisation visualisation, bool visualiserMode, PlayerLayoutMode layoutMode)
    {
        try
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            values[KeyVisualisation] = visualisation.ToString();
            values[KeyVisualiserMode] = visualiserMode;
            values[KeyLayoutMode] = layoutMode.ToString();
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

    internal static string LoadNowPlayingBackdrop()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.NowPlayingBackdrop", out var obj)
                && obj is string s && s is "Acrylic" or "Mica" or "Tabbed")
                return s;
        }
        catch { }
        return "Acrylic";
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

    internal static void SetComponentEnabled(string key, bool enabled)
    {
        try { ApplicationData.Current.LocalSettings.Values[$"Component.{key}.Enabled"] = enabled; }
        catch { }
    }
}
