using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Rise.Visualiser;

// Renders one visualiser frame into a BGRA buffer. Implemented by the visualiser .risex extension.
public interface IVisualiserRenderer
{
    // True when the effect needs the frequency image. False for effects that draw nothing (album art).
    bool UsesFrequencyData(string effectId);

    // Returns the rendered frame bytes. The size is given by OutputWidth and OutputHeight.
    ReadOnlySpan<byte> Draw(string effectId, ReadOnlySpan<byte> frequencyImage, int width, int height, int stride);

    int OutputWidth { get; }
    int OutputHeight { get; }

    // Draw the effect on a transparent background instead of solid black.
    void SetTransparentBackground(bool transparent);

    // Use album-art colours from the palette. When false, effects use their built-in colours.
    void SetUseAlbumArtColors(bool useAlbumArtColors);

    // Replaces the palette. Null means no palette is available.
    void SetPalette((byte R, byte G, byte B)[]? palette);

    // Builds a palette from a colour source ("SystemAccent", "Custom", or anything else for none).
    void SetPaletteFromSource(string source, IReadOnlyList<string> customColours);

    // Builds the album-art palette from the artwork bytes. Null clears it.
    Task SetPaletteFromAlbumArtAsync(byte[]? albumArt);

    // Sets the .milk or .avs preset used by the custom effect. Null clears it.
    void SetCustomPreset(string? path);
}
