using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Rise.App.Player.Extensions;

// Typed access to the visualiser extension. The only class that knows its message names and JSON shapes.
internal sealed class VisualiserSession
{
    private readonly LoadedExtension extension;

    internal VisualiserSession(LoadedExtension extension) => this.extension = extension;

    internal bool UsesFrequencyData(string effectId) =>
        Call("visualiser.usesFrequencyData", new JsonObject { ["effectId"] = effectId }) is { ValueKind: JsonValueKind.True };

    internal int OutputWidth => OutputSize("width");

    internal int OutputHeight => OutputSize("height");

    // Renders one frame. The buffers are passed by address so no frame data is serialised.
    // The caller must keep both buffers pinned until this returns.
    internal int Draw(string effectId, IntPtr frequencyImage, int frequencyLength, IntPtr output, int outputLength, int width, int height, int stride)
    {
        var request = new JsonObject
        {
            ["effectId"] = effectId,
            ["frequencyAddress"] = frequencyImage.ToInt64(),
            ["frequencyLength"] = frequencyLength,
            ["outputAddress"] = output.ToInt64(),
            ["outputLength"] = outputLength,
            ["width"] = width,
            ["height"] = height,
            ["stride"] = stride,
        };
        return Call("visualiser.draw", request) is { ValueKind: JsonValueKind.Number } length ? length.GetInt32() : 0;
    }

    internal void SetTransparentBackground(bool transparent) =>
        Call("visualiser.setTransparentBackground", new JsonObject { ["transparent"] = transparent });

    internal void SetUseAlbumArtColors(bool useAlbumArtColors) =>
        Call("visualiser.setUseAlbumArtColours", new JsonObject { ["useAlbumArtColors"] = useAlbumArtColors });

    internal void SetPalette((byte R, byte G, byte B)[]? palette)
    {
        var request = new JsonObject();
        if (palette != null)
            request["palette"] = new JsonArray(palette.Select(c => (JsonNode)new JsonObject { ["r"] = c.R, ["g"] = c.G, ["b"] = c.B }).ToArray());
        Call("visualiser.setPalette", request);
    }

    internal void SetPaletteFromSource(string source, IReadOnlyList<string> customColours) =>
        Call("visualiser.setPaletteFromSource", new JsonObject
        {
            ["source"] = source,
            ["customColours"] = new JsonArray(customColours.Select(c => (JsonNode)c).ToArray()),
        });

    internal Task SetPaletteFromAlbumArtAsync(byte[]? albumArt) =>
        InvokeAsync("visualiser.setPaletteFromAlbumArt", new JsonObject
        {
            ["albumArt"] = albumArt == null ? null : Convert.ToBase64String(albumArt),
        });

    // Name and extension of the stored custom preset, or null when none is imported.
    internal (string Name, string Extension)? CustomPresetInfo()
    {
        if (Call("visualiser.menu", new JsonObject()) is not { ValueKind: JsonValueKind.Object } menu) return null;
        if (!menu.TryGetProperty("presetName", out var name) || name.ValueKind != JsonValueKind.String) return null;
        var extension = menu.TryGetProperty("presetExtension", out var ext) ? ext.GetString() ?? "" : "";
        return (name.GetString() ?? "", extension);
    }

    // Picks and imports a preset. Returns true when one was imported.
    internal bool AddCustomPreset() =>
        Call("visualiser.addPreset", new JsonObject()) is { ValueKind: JsonValueKind.Object };

    // Applies the stored preset to the renderer. Returns false when there is none.
    internal bool SelectCustomPreset() =>
        Call("visualiser.selectPreset", new JsonObject()) is { ValueKind: JsonValueKind.Object };

    private int OutputSize(string property) =>
        Call("visualiser.outputSize", new JsonObject()) is { ValueKind: JsonValueKind.Object } size && size.TryGetProperty(property, out var value)
            ? value.GetInt32()
            : 0;

    private JsonElement? Call(string name, JsonObject payload) =>
        InvokeAsync(name, payload).GetAwaiter().GetResult();

    private Task<JsonElement?> InvokeAsync(string name, JsonObject payload) =>
        extension.Invoke(name, JsonSerializer.SerializeToElement(payload));
}
