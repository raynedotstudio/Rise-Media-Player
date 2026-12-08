using Rise.App.Player.Extensions;

namespace Rise.App.Player;

// Pushes the palette for the current track to the loaded visualiser. The album-art source reads the art asynchronously.
internal static class VisualiserPalette
{
    internal static void Apply(byte[]? albumArt)
    {
        if (!FrameRendererFacade.IsAvailable) return;
        var source = PlayerSettings.LoadVisualiserColourSource();
        if (source != "AlbumArt")
        {
            FrameRendererFacade.SetPaletteFromSource(source, PlayerSettings.LoadCustomVisualiserColours());
            return;
        }
        _ = FrameRendererFacade.SetPaletteFromAlbumArtAsync(albumArt);
    }
}
