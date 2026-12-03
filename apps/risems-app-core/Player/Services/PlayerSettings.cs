using Microsoft.UI.Xaml;
using System;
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

    internal static bool LoadUseAlbumArtVisualiserColors()
    {
        try { return ApplicationData.Current.LocalSettings.Values.TryGetValue("Player.UseAlbumArtVisualiserColors", out var val) && val is bool b && b; }
        catch { return false; }
    }

    internal static void SaveUseAlbumArtVisualiserColors(bool value)
    {
        try { ApplicationData.Current.LocalSettings.Values["Player.UseAlbumArtVisualiserColors"] = value; }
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
