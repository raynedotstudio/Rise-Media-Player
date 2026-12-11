using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.UI;

namespace Rise.App.Player;

// Recolors a monochrome artist logo that would blend into the current theme:
// a white logo becomes black on light theme, and a black logo becomes white on dark theme.
// Colored logos and logos that already contrast with the theme are returned unchanged.
internal static class ArtistLogoTint
{
    private const int AlphaThreshold = 128;
    private const int GreyTolerance = 40;
    private const double GreyShareRequired = 0.9;
    private const double LightAverage = 0.6;
    private const double DarkAverage = 0.4;

    // When an Apple text colour is supplied, monochrome logos take that colour instead of plain black or white.
    public static async Task<Uri> ForThemeAsync(Uri logo, bool lightTheme, Color? textColor = null)
    {
        try
        {
            var sourcePath = logo.LocalPath;
            var suffix = textColor is { } tc
                ? $".{tc.R:X2}{tc.G:X2}{tc.B:X2}.png"
                : lightTheme ? ".black.png" : ".white.png";
            var variantPath = sourcePath + suffix;
            if (File.Exists(variantPath)) return new Uri(variantPath);

            using var input = File.OpenRead(sourcePath).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input);
            var data = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Straight,
                new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();

            var target = GetTintTarget(pixels, lightTheme);
            if (target is null) return logo;

            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] == 0) continue;
                if (textColor is { } c)
                {
                    pixels[i] = c.B;
                    pixels[i + 1] = c.G;
                    pixels[i + 2] = c.R;
                }
                else
                {
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = target!.Value;
                }
            }

            var tempPath = variantPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var output = File.Create(tempPath).AsRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, decoder.PixelWidth, decoder.PixelHeight, decoder.DpiX, decoder.DpiY, pixels);
                await encoder.FlushAsync();
            }

            File.Move(tempPath, variantPath, overwrite: true);
            return new Uri(variantPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return logo;
        }
    }

    // Returns the channel value to recolor to, or null when the logo should be left alone.
    private static byte? GetTintTarget(byte[] pixels, bool lightTheme)
    {
        var visible = 0;
        var grey = 0;
        double lumaSum = 0;

        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < AlphaThreshold) continue;

            byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            visible++;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            if (max - min <= GreyTolerance) grey++;
            lumaSum += 0.299 * r + 0.587 * g + 0.114 * b;
        }

        if (visible == 0 || grey < visible * GreyShareRequired) return null;

        var average = lumaSum / visible / 255.0;
        if (lightTheme && average >= LightAverage) return 0;
        if (!lightTheme && average <= DarkAverage) return 255;
        return null;
    }
}
