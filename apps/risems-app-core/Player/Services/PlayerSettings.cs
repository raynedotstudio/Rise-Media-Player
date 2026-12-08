using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Rise.App.Player;

// Persisted player preferences. Every read falls back to a default and every write is best-effort,
// so a damaged or unavailable settings store never stops the app from starting.
internal static class PlayerSettings
{
    private const string KeyVisualisation = "Player.Visualisation";
    private const string KeyVisualiserMode = "Player.VisualiserMode";
    private const string KeyAppTheme = "App.Theme";
    private const string KeyLanguage = "App.Language";
    private const string KeyAdvancedMode = "Player.AdvancedMode";
    private const string KeyVolume = "Player.Volume";
    private const string KeyNowPlayingBackdrop = "Player.NowPlayingBackdrop";
    private const string KeyVisualiserColourSource = "Player.VisualiserColourSource";
    private const string KeyCustomVisualiserColours = "Player.CustomVisualiserColours";
    private const string KeySidebarWidth = "Player.SidebarWidth";
    private const string KeyEmbedExternalSubtitles = "Player.Subtitles.EmbedExternal";
    private const string KeyCrossfadeEnabled = "Player.Crossfade.Enabled";
    private const string KeyCrossfadeSeconds = "Player.Crossfade.Seconds";
    private const string KeyWindowWidth = "Window.Width";
    private const string KeyWindowHeight = "Window.Height";
    private const string KeyHasSeenWelcome = "Player.HasSeenWelcome";
    private const string KeyLyricsInternetFallback = "Lyrics.InternetFallback";
    private const string KeyLyricsLrclib = "Lyrics.Lrclib";
    private const string KeyLyricsUnison = "Lyrics.Unison";
    private const string KeyLyricsEmbed = "Lyrics.EmbedFound";
    private const string KeyAmmShowContextMenu = "Amm.ShowContextMenu";
    private const string KeyAmmShowProperties = "Amm.ShowProperties";
    private const string KeyAmmShowConvert = "Amm.ShowConvert";
    private const string KeyTransportLayout = "Player.TransportLayout";
    private const string KeyTransportPreset = "Player.TransportPreset";
    private const string KeyTimeOnSeekBar = "Player.TimeOnSeekBar";

    private const string DefaultLanguage = "en-GB";
    private const string DefaultBackdrop = "Mica";
    private const string DefaultColourSource = "AlbumArt";
    internal const string DefaultCustomColour = "#FF3B30";
    private const int DefaultCrossfadeSeconds = 3;
    private const int MinWindowWidth = 360;
    private const int MinWindowHeight = 300;

    internal const int MinCrossfadeSeconds = 1;
    internal const int MaxCrossfadeSeconds = 12;

    internal static readonly string[] SupportedLanguages = { "en-GB", "en-US", "es-ES" };

    private static IPropertySet Values => ApplicationData.Current.LocalSettings.Values;

    // Returns the stored value when it has type T and passes the optional normaliser, otherwise the fallback.
    private static T Read<T>(string key, T fallback, Func<T, T>? normalise = null)
    {
        try
        {
            if (Values.TryGetValue(key, out var raw) && raw is T value)
                return normalise is null ? value : normalise(value);
        }
        catch { }
        return fallback;
    }

    private static void Write(string key, object value)
    {
        try { Values[key] = value; }
        catch { }
    }

    // A flag that is on unless explicitly stored as false.
    private static bool ReadFlagDefaultOn(string key) => ReadFlagDefaultOn(Values, key);

    private static bool ReadFlagDefaultOn(IPropertySet v, string key) =>
        !v.TryGetValue(key, out var o) || o is not bool b || b;

    internal static (AudioVisualisation Visualisation, bool VisualiserMode) Load()
    {
        var vis = AudioVisualisation.Ambience;
        if (Read<string?>(KeyVisualisation, null) is { } visStr
            && Enum.TryParse<AudioVisualisation>(visStr, out var parsed) && Enum.IsDefined(parsed))
        {
            vis = parsed;
        }
        return (vis, Read(KeyVisualiserMode, false));
    }

    internal static void Save(AudioVisualisation visualisation, bool visualiserMode)
    {
        Write(KeyVisualisation, visualisation.ToString());
        Write(KeyVisualiserMode, visualiserMode);
    }

    internal static string? LoadTransportLayout() => Read<string?>(KeyTransportLayout, null);

    internal static void SaveTransportLayout(string layout) => Write(KeyTransportLayout, layout);

    // A stored layout from before presets existed counts as Custom, so existing customisation is kept.
    internal static TransportLayoutPreset LoadTransportPreset()
    {
        if (Read<string?>(KeyTransportPreset, null) is { } name && Enum.TryParse<TransportLayoutPreset>(name, out var preset) && Enum.IsDefined(preset))
            return preset;
        return Read<string?>(KeyTransportLayout, null) is null ? TransportLayoutPreset.Default : TransportLayoutPreset.Custom;
    }

    internal static void SaveTransportPreset(TransportLayoutPreset preset) => Write(KeyTransportPreset, preset.ToString());

    internal static bool LoadTimeOnSeekBar() => Read(KeyTimeOnSeekBar, false);

    internal static void SaveTimeOnSeekBar(bool enabled) => Write(KeyTimeOnSeekBar, enabled);

    internal static ElementTheme LoadTheme()
    {
        if (Read<string?>(KeyAppTheme, null) is { } str
            && Enum.TryParse<ElementTheme>(str, out var theme) && Enum.IsDefined(theme))
        {
            return theme;
        }
        return ElementTheme.Default;
    }

    internal static void SaveTheme(ElementTheme theme) => Write(KeyAppTheme, theme.ToString());

    // Language tags: "en-GB" (default), "en-US", "es-ES". Empty means follow the system language.
    internal static string LoadLanguage() =>
        Read<string?>(KeyLanguage, null, s => s is not null && SupportedLanguages.Contains(s) ? s : null) ?? DefaultLanguage;

    internal static void SaveLanguage(string tag) => Write(KeyLanguage, tag);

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
            yield return ("sub-font-size", Invariant(FontSize));
            yield return ("sub-color", MpvColour(TextColour, 255));
            yield return ("sub-border-style", Background ? "opaque-box" : "outline-and-shadow");
            yield return ("sub-border-size", Invariant(Outline ? OutlineSize : 0));
            yield return ("sub-border-color", MpvColour(OutlineColour, 255));
            yield return ("sub-shadow-offset", Invariant(ShadowDepth));
            yield return ("sub-back-color", Background ? MpvColour(BackgroundColour, opacity) : MpvColour("#000000", 0));
            yield return ("sub-margin-y", Invariant(BottomMargin));
        }

        // The WinUI overlay renders the subtitles, so mpv's own drawing is switched off.
        public static string MpvVisibility => "no";

        // mpv colours are #AARRGGBB.
        private static string MpvColour(string rgb, int alpha) => $"#{alpha:X2}{rgb.Substring(1)}";

        private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    internal static SubtitleStyle LoadSubtitleStyle()
    {
        var d = SubtitleStyle.Default;
        try
        {
            var v = Values;
            return new SubtitleStyle(
                FontSize: ReadInt(v, "Subtitle.FontSize", d.FontSize, 20, 120),
                TextColour: ReadColour(v, "Subtitle.TextColour", d.TextColour),
                Outline: ReadFlagDefaultOn(v, "Subtitle.Outline"),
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
            var v = Values;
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

    private static int ReadInt(IPropertySet v, string key, int fallback, int min, int max) =>
        v.TryGetValue(key, out var o) && o is int i ? Math.Clamp(i, min, max) : fallback;

    private static string ReadColour(IPropertySet v, string key, string fallback) =>
        v.TryGetValue(key, out var o) && o is string s && s.Length == 7 && s[0] == '#' ? s : fallback;

    internal static bool LoadAdvancedMode() => Read(KeyAdvancedMode, false);

    internal static void SaveAdvancedMode(bool enabled) => Write(KeyAdvancedMode, enabled);

    internal static int LoadVolume() => Read(KeyVolume, 100, v => Math.Clamp(v, 0, 100));

    internal static void SaveVolume(int volume) => Write(KeyVolume, Math.Clamp(volume, 0, 100));

    internal static string LoadNowPlayingBackdrop() =>
        Read<string?>(KeyNowPlayingBackdrop, null, s => s is "Acrylic" or "Mica" or "Tabbed" ? s : null) ?? DefaultBackdrop;

    internal static void SaveNowPlayingBackdrop(string backdrop) => Write(KeyNowPlayingBackdrop, backdrop);

    internal static (bool ShowMenu, bool ShowProperties, bool ShowConvert) LoadAmmContextMenu()
    {
        try
        {
            var v = Values;
            return (ReadFlagDefaultOn(v, KeyAmmShowContextMenu),
                    ReadFlagDefaultOn(v, KeyAmmShowProperties),
                    ReadFlagDefaultOn(v, KeyAmmShowConvert));
        }
        catch { return (true, true, true); }
    }

    internal static void SaveAmmContextMenu(bool showMenu, bool showProperties, bool showConvert)
    {
        try
        {
            var v = Values;
            v[KeyAmmShowContextMenu] = showMenu;
            v[KeyAmmShowProperties] = showProperties;
            v[KeyAmmShowConvert] = showConvert;
        }
        catch { }
    }

    // Colours are on for every source except the built-in visualiser palette.
    internal static bool LoadUseAlbumArtVisualiserColors() => LoadVisualiserColourSource() != "BuiltIn";

    internal static void SaveUseAlbumArtVisualiserColors(bool value) =>
        SaveVisualiserColourSource(value ? "AlbumArt" : "BuiltIn");

    // Values: "AlbumArt", "SystemAccent", "BuiltIn", "Custom".
    internal static string LoadVisualiserColourSource() => Read(KeyVisualiserColourSource, DefaultColourSource);

    internal static void SaveVisualiserColourSource(string value) => Write(KeyVisualiserColourSource, value);

    // Stored as comma-separated #RRGGBB values; between 1 and 8 entries.
    internal static List<string> LoadCustomVisualiserColours()
    {
        if (Read<string?>(KeyCustomVisualiserColours, null) is { } s)
        {
            var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length > 0) return parts.Take(8).ToList();
        }
        return new List<string> { DefaultCustomColour };
    }

    internal static void SaveCustomVisualiserColours(IEnumerable<string> colours)
    {
        var list = colours.Take(8).ToList();
        if (list.Count == 0) list.Add(DefaultCustomColour);
        Write(KeyCustomVisualiserColours, string.Join(",", list));
    }

    internal static double LoadSidebarWidth(double fallback) => Read(KeySidebarWidth, fallback);

    internal static void SaveSidebarWidth(double width) => Write(KeySidebarWidth, width);

    internal static bool LoadLyricsInternetFallback() => ReadFlagDefaultOn(KeyLyricsInternetFallback);

    internal static void SaveLyricsInternetFallback(bool value) => Write(KeyLyricsInternetFallback, value);

    internal static bool LoadLyricsLrclib() => ReadFlagDefaultOn(KeyLyricsLrclib);

    internal static void SaveLyricsLrclib(bool value) => Write(KeyLyricsLrclib, value);

    internal static bool LoadLyricsUnison() => ReadFlagDefaultOn(KeyLyricsUnison);

    internal static void SaveLyricsUnison(bool value) => Write(KeyLyricsUnison, value);

    internal static bool LoadLyricsEmbed() => Read(KeyLyricsEmbed, false);

    internal static void SaveLyricsEmbed(bool value) => Write(KeyLyricsEmbed, value);

    internal static bool LoadEmbedExternalSubtitles() => Read(KeyEmbedExternalSubtitles, false);

    internal static void SaveEmbedExternalSubtitles(bool value) => Write(KeyEmbedExternalSubtitles, value);

    internal static bool LoadCrossfadeEnabled() => Read(KeyCrossfadeEnabled, false);

    internal static void SaveCrossfadeEnabled(bool value) => Write(KeyCrossfadeEnabled, value);

    internal static int LoadCrossfadeSeconds() =>
        Read(KeyCrossfadeSeconds, DefaultCrossfadeSeconds, s => Math.Clamp(s, MinCrossfadeSeconds, MaxCrossfadeSeconds));

    internal static void SaveCrossfadeSeconds(int seconds) =>
        Write(KeyCrossfadeSeconds, Math.Clamp(seconds, MinCrossfadeSeconds, MaxCrossfadeSeconds));

    internal static (int Width, int Height)? LoadWindowSize()
    {
        try
        {
            var v = Values;
            if (v.TryGetValue(KeyWindowWidth, out var w) && w is int width
                && v.TryGetValue(KeyWindowHeight, out var h) && h is int height
                && width >= MinWindowWidth && height >= MinWindowHeight)
                return (width, height);
        }
        catch { }
        return null;
    }

    internal static void SaveWindowSize(int width, int height)
    {
        try
        {
            var v = Values;
            v[KeyWindowWidth] = width;
            v[KeyWindowHeight] = height;
        }
        catch { }
    }

    internal static bool LoadHasSeenWelcome() => Read(KeyHasSeenWelcome, false);

    internal static void SaveHasSeenWelcome() => Write(KeyHasSeenWelcome, true);

    internal static bool IsComponentEnabled(string key) => Read($"Component.{key}.Enabled", true);
}