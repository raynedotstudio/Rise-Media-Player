using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.UI;

namespace Rise.App.Player;

// Picks a muted colour from an artist photo to use as the page background when Apple Music has none.
internal static class ArtistArtColor
{
    private const uint SampleSize = 64;
    private const int AlphaThreshold = 128;
    private const int MinSaturation = 20;
    private const double MaxBrightness = 0.45;

    public static async Task<Color> DominantAsync(Uri image)
    {
        var fallback = Color.FromArgb(255, 32, 32, 32);
        try
        {
            using var input = File.OpenRead(image.LocalPath).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input);
            var transform = new BitmapTransform
            {
                ScaledWidth = SampleSize,
                ScaledHeight = SampleSize,
                InterpolationMode = BitmapInterpolationMode.Linear,
            };
            var data = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Straight,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();

            long r = 0, g = 0, b = 0;
            var count = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < AlphaThreshold) continue;
                byte pb = pixels[i], pg = pixels[i + 1], pr = pixels[i + 2];
                var max = Math.Max(pr, Math.Max(pg, pb));
                var min = Math.Min(pr, Math.Min(pg, pb));
                if (max - min < MinSaturation) continue;
                r += pr; g += pg; b += pb;
                count++;
            }

            if (count == 0) return fallback;

            // Scale down so the background stays dark enough for the text and controls.
            var scale = Math.Min(1.0, MaxBrightness * 255 / Math.Max(1.0, Math.Max(r, Math.Max(g, b)) / (double)count));
            return Color.FromArgb(
                255,
                (byte)(r / count * scale),
                (byte)(g / count * scale),
                (byte)(b / count * scale));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return fallback;
        }
    }
}
