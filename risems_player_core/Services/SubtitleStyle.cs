using System;
using System.Collections.Generic;

namespace Rise.App.Player;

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
    int BottomMargin)
{
    public static SubtitleStyle Default { get; } = new(55, "#FFFFFF", true, "#000000", 3, 0, false, "#000000", 75, 22);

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

    // mpv colours are #AARRGGBB.
    private static string MpvColour(string rgb, int alpha) => $"#{alpha:X2}{rgb.Substring(1)}";
}
