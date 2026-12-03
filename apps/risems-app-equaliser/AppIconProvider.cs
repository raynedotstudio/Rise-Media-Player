using System;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace RiseMS.Equaliser;

// Loads the executable icon for a running process so each app row can show it.
internal static class AppIconProvider
{
    internal static Microsoft.UI.Xaml.Media.ImageSource? Load(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var path = process.MainModule?.FileName;
            if (string.IsNullOrEmpty(path)) return null;

            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;

            using var bitmap = icon.ToBitmap();
            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            stream.Position = 0;

            var image = new BitmapImage();
            image.SetSource(stream.AsRandomAccessStream());
            return image;
        }
        catch
        {
            return null;
        }
    }
}
