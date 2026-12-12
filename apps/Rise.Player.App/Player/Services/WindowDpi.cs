using Microsoft.UI.Windowing;
using System;
using System.Runtime.InteropServices;

namespace Rise.App.Player.Services;

internal static class WindowDpi
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    internal static double ScaleFor(IntPtr hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    internal static double ResizeScaled(AppWindow appWindow, IntPtr hwnd, int baseWidth, int baseHeight)
    {
        var scale = ScaleFor(hwnd);
        appWindow.Resize(new Windows.Graphics.SizeInt32(
            (int)Math.Round(baseWidth * scale),
            (int)Math.Round(baseHeight * scale)));
        return scale;
    }

    internal static int Scaled(int value, double scale) => (int)Math.Round(value * scale);
}
