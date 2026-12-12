using System;
using System.Runtime.InteropServices;

namespace Rise.App.Player.Services;

// Renders Segoe Fluent Icons transport glyphs into HICONs for the taskbar thumbnail toolbar.
internal static class TransportGlyphIcons
{
    private const int Size = 32;

    // Glyph is drawn in the given RGB color; coverage becomes alpha so the background is transparent.
    public static IntPtr Create(char glyph, uint rgb)
    {
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = Size,
                biHeight = -Size,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            }
        };
        var color = CreateDIBSection(mem, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var oldBmp = SelectObject(mem, color);
        Marshal.Copy(new int[Size * Size], 0, bits, Size * Size);

        var font = CreateFontW(-26, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe Fluent Icons");
        var oldFont = SelectObject(mem, font);
        SetBkMode(mem, 1);
        SetTextColor(mem, 0x00FFFFFF);
        // The DIB is cleared to black and the glyph is drawn white, so coverage is read from the color channels below.
        var rect = new RECT { Left = 0, Top = 0, Right = Size, Bottom = Size };
        DrawTextW(mem, glyph.ToString(), 1, ref rect, 0x25);
        SelectObject(mem, oldFont);
        DeleteObject(font);

        var pixels = new int[Size * Size];
        Marshal.Copy(bits, pixels, 0, pixels.Length);
        for (var i = 0; i < pixels.Length; i++)
        {
            var v = pixels[i];
            var alpha = Math.Max((v >> 16) & 0xFF, Math.Max((v >> 8) & 0xFF, v & 0xFF));
            pixels[i] = (alpha << 24) | (int)(rgb & 0x00FFFFFF);
        }
        Marshal.Copy(pixels, 0, bits, pixels.Length);

        var mask = CreateBitmap(Size, Size, 1, 1, IntPtr.Zero);
        var info = new ICONINFO { fIcon = true, hbmMask = mask, hbmColor = color };
        var icon = CreateIconIndirect(ref info);

        SelectObject(mem, oldBmp);
        DeleteObject(color);
        DeleteObject(mask);
        DeleteDC(mem);
        ReleaseDC(IntPtr.Zero, screen);
        return icon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, IntPtr lpvBits);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(IntPtr hdc, string text, int count, ref RECT rect, uint format);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);
}
