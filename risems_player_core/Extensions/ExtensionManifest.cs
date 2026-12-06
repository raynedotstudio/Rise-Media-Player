using System;
using System.Text.Json.Serialization;

namespace Rise.App.Player.Extensions;

// Describes a .risex package. Stored as manifest.json at the root of the archive.
public sealed class ExtensionManifest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("apiVersion")] public int ApiVersion { get; set; }
    [JsonPropertyName("entry")] public string Entry { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";

    // Segoe Fluent Icons glyph as a hex code point, e.g. "E8D6". Shown in the Settings segment and install menu.
    [JsonPropertyName("glyph")] public string Glyph { get; set; } = "";

    // Converts a hex code point such as "E8D6" to the character FontIcon needs. Returns null if it is not valid.
    public static string? ToGlyph(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var trimmed = hex.Trim();
        if (trimmed.StartsWith("&#x", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[3..].TrimEnd(';');
        else if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[2..];
        if (!int.TryParse(trimmed, System.Globalization.NumberStyles.HexNumber, null, out var codePoint)) return null;
        if (codePoint < 0 || codePoint > 0x10FFFF || (codePoint >= 0xD800 && codePoint <= 0xDFFF)) return null;
        return char.ConvertFromUtf32(codePoint);
    }
}
