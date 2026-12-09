using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Rise.App.Player;

// Loads embedded album art on demand with the Windows thumbnail provider, as Screenbox does.
// Nothing is written to disk.
internal static class AlbumArtLoader
{
    private const uint RequestedSize = 300;

    public static async Task<BitmapImage?> LoadAsync(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, RequestedSize, ThumbnailOptions.UseCurrentScale);
            if (thumbnail is not { Type: ThumbnailType.Image }) return null;

            var image = new BitmapImage { DecodePixelWidth = (int)RequestedSize };
            await image.SetSourceAsync(thumbnail);
            return image;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
