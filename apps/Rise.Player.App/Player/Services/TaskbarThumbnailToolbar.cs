using System;
using System.Runtime.InteropServices;

namespace Rise.App.Player.Services;

internal sealed class TaskbarThumbnailToolbar : IDisposable
{
    private const uint WM_COMMAND = 0x0111;
    private const uint THBN_CLICKED = 0x1800;
    private const uint THB_ICON = 0x2;
    private const uint THB_TOOLTIP = 0x4;
    private const uint THB_FLAGS = 0x8;
    private const uint THBF_ENABLED = 0x0;
    private const uint THBF_HIDDEN = 0x8;
    private const char GlyphPrevious = '\uE892';
    private const char GlyphPlay = '\uE768';
    private const char GlyphPause = '\uE769';
    private const char GlyphNext = '\uE893';
    private const int ButtonPrevious = 1;
    private const int ButtonPlayPause = 2;
    private const int ButtonNext = 3;
    private const uint SubclassId = 0x52495345;

    private readonly IntPtr hwnd;
    private readonly Action<TransportCommand> onCommand;
    private readonly SubclassProc subclassProc;
    private ITaskbarList3? taskbar;
    private bool isPlaying;
    private bool hasMedia;
    private bool added;
    private readonly System.Collections.Generic.Dictionary<(char Glyph, uint Rgb), IntPtr> iconCache = new();
    private bool disposed;

    public TaskbarThumbnailToolbar(IntPtr hwnd, Action<TransportCommand> onCommand)
    {
        this.hwnd = hwnd;
        this.onCommand = onCommand;
        subclassProc = WndProc;
        var clsid = new Guid("56FDF344-FD6D-11d0-958A-006097C9A090");
        taskbar = (ITaskbarList3)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid)!)!;
        taskbar.HrInit();
        SetWindowSubclass(hwnd, subclassProc, SubclassId, IntPtr.Zero);
    }

    public void SetPlaying(bool playing, bool mediaLoaded)
    {
        if (disposed || taskbar == null) return;
        if (added && isPlaying == playing && hasMedia == mediaLoaded) return;
        isPlaying = playing;
        hasMedia = mediaLoaded;
        if (!added && !mediaLoaded) return;

        var glyphRgb = IsLightTaskbar() ? 0x000000u : 0xFFFFFFu;
        var buttons = new[]
        {
            Button(ButtonPrevious, Strings.Get("Ui_Previous.Text"), GlyphPrevious, glyphRgb),
            Button(ButtonPlayPause, playing ? Strings.Get("Ui_Pause.Text") : Strings.Get("Ui_Play.Text"), playing ? GlyphPause : GlyphPlay, glyphRgb),
            Button(ButtonNext, Strings.Get("Ui_Next.Text"), GlyphNext, glyphRgb)
        };
        if (!added)
        {
            taskbar.ThumbBarAddButtons(hwnd, (uint)buttons.Length, buttons);
            added = true;
        }
        else
        {
            taskbar.ThumbBarUpdateButtons(hwnd, (uint)buttons.Length, buttons);
        }
    }

    private static bool IsLightTaskbar()
    {
        var value = Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 0);
        return value is int light && light != 0;
    }

    private THUMBBUTTON Button(int id, string tip, char glyph, uint rgb)
    {
        var key = (glyph, rgb);
        if (!iconCache.TryGetValue(key, out var icon))
        {
            icon = TransportGlyphIcons.Create(glyph, rgb);
            iconCache[key] = icon;
        }
        return new THUMBBUTTON
        {
            dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS,
            iId = (uint)id,
            hIcon = icon,
            dwFlags = hasMedia ? THBF_ENABLED : THBF_HIDDEN,
            szTip = tip
        };
    }

    private IntPtr WndProc(IntPtr window, uint msg, IntPtr wParam, IntPtr lParam, IntPtr subclassId, IntPtr refData)
    {
        if (msg == WM_COMMAND && ((uint)wParam.ToInt64() >> 16) == THBN_CLICKED)
        {
            var id = (int)((ulong)wParam.ToInt64() & 0xFFFF);
            var command = id switch
            {
                ButtonPrevious => TransportCommand.Previous,
                ButtonPlayPause => isPlaying ? TransportCommand.Pause : TransportCommand.Play,
                ButtonNext => TransportCommand.Next,
                _ => (TransportCommand?)null
            };
            if (command is { } c) onCommand(c);
            return IntPtr.Zero;
        }
        return DefSubclassProc(window, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        RemoveWindowSubclass(hwnd, subclassProc, SubclassId);
        if (taskbar != null) Marshal.ReleaseComObject(taskbar);
        taskbar = null;
        foreach (var icon in iconCache.Values) DestroyIcon(icon);
        iconCache.Clear();
    }

    private delegate IntPtr SubclassProc(IntPtr window, uint msg, IntPtr wParam, IntPtr lParam, IntPtr subclassId, IntPtr refData);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, uint uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, uint uIdSubclass);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct THUMBBUTTON
    {
        public uint dwMask;
        public uint iId;
        public uint iBitmap;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szTip;
        public uint dwFlags;
    }

    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);
        void SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        void SetProgressState(IntPtr hwnd, int tbpFlags);
        void RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        void UnregisterTab(IntPtr hwndTab);
        void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        void SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        [PreserveSig]
        int ThumbBarAddButtons(IntPtr hwnd, uint cButtons, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] pButtons);
        [PreserveSig]
        int ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] pButtons);
    }
}
