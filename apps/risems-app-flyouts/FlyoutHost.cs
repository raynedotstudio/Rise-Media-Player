using System;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinRT.Interop;

namespace RiseMS.Flyouts;

// Owns the volume flyout surface, the Ctrl+Shift+Up/Down hotkeys, and the tray icon.
internal sealed class FlyoutHost
{
    private const int HotkeyVolumeUp = 1;
    private const int HotkeyVolumeDown = 2;
    private const uint ModControlShift = 0x0002 | 0x0004;
    private const uint WmHotkey = 0x0312;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

    private const uint WmTrayIcon = 0x8001;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const int TrayIconId = 1;
    private const uint NimAdd = 0;
    private const uint NimDelete = 2;
    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint IdiApplication = 32512;

    private readonly VolumeService volume = new();
    private readonly MediaService media = new();
    private readonly DispatcherTimer hideTimer;
    private readonly FontIcon icon;
    private readonly Slider slider;
    private readonly TextBlock valueText;
    private readonly Grid root;
    private readonly MediaCard mediaCard;
    private readonly Window window;
    private readonly AppWindow volumeAppWindow;
    private readonly IntPtr hwnd;
    private readonly Window trayWindow;
    private readonly AppWindow trayAppWindow;
    private readonly Grid trayAnchor;
    private readonly MenuFlyout trayMenu;
    private Window? settingsWindow;
    private bool hovering;

    public FlyoutHost()
    {
        hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        hideTimer.Tick += (_, _) =>
        {
            hideTimer.Stop();
            if (!hovering) volumeAppWindow.Hide();
        };

        icon = new FontIcon { FontSize = 20, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 28 };
        slider = new Slider { Minimum = 0, Maximum = 100 };
        valueText = new TextBlock { FontSize = 14 };
        slider.ValueChanged += (_, e) =>
        {
            volume.Volume = (int)e.NewValue;
            UpdateVisuals((int)e.NewValue);
        };
        slider.Value = volume.Volume;
        UpdateVisuals(volume.Volume);

        // The transparent background lets the grid receive pointer events for the hover check.
        root = new Grid
        {
            Background = new SolidColorBrush(Colors.Transparent),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        root.PointerEntered += (_, _) => { hovering = true; hideTimer.Stop(); };
        root.PointerExited += (_, _) => { hovering = false; RestartHideTimer(); };

        mediaCard = new MediaCard(media);
        mediaCard.PlayRequested += media.Play;
        mediaCard.PreviousRequested += media.Previous;
        mediaCard.NextRequested += media.Next;

        window = new Window { Content = root, SystemBackdrop = new DesktopAcrylicBackdrop(), Title = "Volume" };
        media.Changed += () => window.DispatcherQueue.TryEnqueue(ApplyLayout);
        // Activate first so the XAML island and HWND are realised before AppWindow access.
        window.Activate();
        volumeAppWindow = ConfigureSurface(window, alwaysOnTop: true);
        hwnd = WindowNative.GetWindowHandle(window);
        volumeAppWindow.Hide();
        _ = StartMediaAsync();
        ApplyLayout();

        // A 1x1 anchor window placed at the cursor hosts the tray MenuFlyout.
        trayAnchor = new Grid { Width = 1, Height = 1 };
        trayWindow = new Window { Content = trayAnchor, Title = "Rise Flyouts menu" };
        trayAppWindow = ConfigureSurface(trayWindow, alwaysOnTop: true);
        trayAppWindow.Resize(new Windows.Graphics.SizeInt32(1, 1));
        trayWindow.Activate();
        trayAppWindow.Hide();

        trayMenu = new MenuFlyout();
        var settingsItem = new MenuFlyoutItem { Text = "Settings", Icon = new FontIcon { Glyph = "\uE713" } };
        settingsItem.Click += (_, _) => OpenSettings();
        var exitItem = new MenuFlyoutItem { Text = "Exit", Icon = new FontIcon { Glyph = "\uE7E8" } };
        exitItem.Click += (_, _) => Shutdown();
        trayMenu.Items.Add(settingsItem);
        trayMenu.Items.Add(exitItem);
        trayMenu.Closed += (_, _) => trayAppWindow.Hide();

        RegisterHotKey(hwnd, HotkeyVolumeUp, ModControlShift, VkUp);
        RegisterHotKey(hwnd, HotkeyVolumeDown, ModControlShift, VkDown);
        subclass = new SubclassProc(WndProc);
        SetWindowSubclass(hwnd, subclass, 1, IntPtr.Zero);

        AddTrayIcon();
        window.Closed += (_, _) => Shutdown();
    }

    private readonly SubclassProc subclass;

    // Media is optional: if SMTC is unavailable the flyout still shows volume.
    private async System.Threading.Tasks.Task StartMediaAsync()
    {
        try
        {
            await media.StartAsync();
        }
        catch (Exception)
        {
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        if (msg == WmHotkey)
        {
            OnHotkey(wParam.ToInt32());
        }
        else if (msg == WmTrayIcon)
        {
            var mouse = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouse == WmLButtonUp) Show();
            else if (mouse == WmRButtonUp) ShowTrayMenu();
        }
        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case HotkeyVolumeUp: volume.Volume = Math.Min(100, volume.Volume + 2); break;
            case HotkeyVolumeDown: volume.Volume = Math.Max(0, volume.Volume - 2); break;
        }
        Show();
    }

    private void AddTrayIcon()
    {
        var data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = hwnd,
            uID = TrayIconId,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayIcon,
            hIcon = LoadIcon(IntPtr.Zero, (IntPtr)IdiApplication),
            szTip = "Rise Flyouts",
        };
        Shell_NotifyIcon(NimAdd, ref data);
    }

    private void RemoveTrayIcon()
    {
        var data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = hwnd,
            uID = TrayIconId,
        };
        Shell_NotifyIcon(NimDelete, ref data);
    }

    private void ShowTrayMenu()
    {
        GetCursorPos(out var pt);
        trayAppWindow.Move(new Windows.Graphics.PointInt32(pt.X, pt.Y));
        trayWindow.Activate();
        trayMenu.ShowAt(trayAnchor);
    }

    private void OpenSettings()
    {
        if (settingsWindow is not null)
        {
            settingsWindow.Activate();
            return;
        }

        var orientation = new RadioButtons
        {
            Header = "Flyout orientation",
            Items = { "Horizontal", "Vertical" },
            SelectedIndex = FlyoutSettings.Vertical ? 1 : 0,
        };
        orientation.SelectionChanged += (_, _) =>
        {
            FlyoutSettings.Vertical = orientation.SelectedIndex == 1;
            ApplyLayout();
        };

        var panel = new StackPanel { Padding = new Thickness(24), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = "Settings", Style = Application.Current.Resources["SubtitleTextBlockStyle"] as Style });
        panel.Children.Add(orientation);

        settingsWindow = new Window { Content = panel, Title = "Flyout settings", SystemBackdrop = new MicaBackdrop() };
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(settingsWindow)) / 96.0;
        GetAppWindow(settingsWindow).Resize(new Windows.Graphics.SizeInt32((int)(360 * scale), (int)(200 * scale)));
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Activate();
    }

    private void Shutdown()
    {
        UnregisterHotKey(hwnd, HotkeyVolumeUp);
        UnregisterHotKey(hwnd, HotkeyVolumeDown);
        RemoveTrayIcon();
        Environment.Exit(0);
    }

    private void Show()
    {
        slider.Value = volume.Volume;
        UpdateVisuals(volume.Volume);
        volumeAppWindow.Show();
        RestartHideTimer();
    }

    // The flyout stays up while the pointer is over it, and hides a few seconds after it leaves.
    private void RestartHideTimer()
    {
        hideTimer.Stop();
        if (!hovering) hideTimer.Start();
    }

    // Horizontal: volume bar on top, media card below when playing.
    // Vertical: tall volume column on the left, media card on the right when playing.
    private void ApplyLayout()
    {
        var vertical = FlyoutSettings.Vertical;
        var showMedia = media.IsPlaying;

        root.Children.Clear();
        root.RowDefinitions.Clear();
        root.ColumnDefinitions.Clear();
        root.Padding = new Thickness(0);
        slider.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        mediaCard.Visibility = showMedia ? Visibility.Visible : Visibility.Collapsed;
        mediaCard.Refresh();

        var volumeCard = BuildVolumeCard(vertical);

        int width, height;
        if (vertical)
        {
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(volumeCard, 0);
            Grid.SetColumn(mediaCard.Root, 1);
            root.Children.Add(volumeCard);
            root.Children.Add(mediaCard.Root);
            width = showMedia ? 64 + 400 : 64;
            height = 232;
        }
        else
        {
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(volumeCard, 0);
            Grid.SetRow(mediaCard.Root, 1);
            root.Children.Add(volumeCard);
            root.Children.Add(mediaCard.Root);
            width = 340;
            height = showMedia ? 60 + 220 : 60;
        }

        // Resize takes physical pixels, so scale the DIP size by the window's DPI.
        var scale = GetDpiForWindow(hwnd) / 96.0;
        volumeAppWindow.Resize(new Windows.Graphics.SizeInt32((int)(width * scale), (int)(height * scale)));
    }

    // Shared volume controls wrapped in an acrylic-friendly card.
    private Border BuildVolumeCard(bool vertical)
    {
        // Detach controls from any previous card before reparenting them.
        if (icon.Parent is Panel oldIconParent) oldIconParent.Children.Remove(icon);
        if (slider.Parent is Panel oldSliderParent) oldSliderParent.Children.Remove(slider);
        if (valueText.Parent is Panel oldValueParent) oldValueParent.Children.Remove(valueText);

        icon.Width = vertical ? double.NaN : 28;
        valueText.Width = vertical ? double.NaN : 36;
        valueText.TextAlignment = vertical ? TextAlignment.Center : TextAlignment.Right;
        valueText.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        slider.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        slider.VerticalAlignment = vertical ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        slider.Margin = vertical ? new Thickness(0, 10, 0, 10) : new Thickness(12, 0, 12, 0);

        var grid = new Grid { Padding = vertical ? new Thickness(0, 14, 0, 14) : new Thickness(20, 0, 20, 0) };
        if (vertical)
        {
            grid.Width = 64;
            grid.Height = 232;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(icon, 0);
            Grid.SetRow(slider, 1);
            Grid.SetRow(valueText, 2);
        }
        else
        {
            grid.Height = 60;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(icon, 0);
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(valueText, 2);
        }
        grid.Children.Add(icon);
        grid.Children.Add(slider);
        grid.Children.Add(valueText);

        return new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
        };
    }

    // Icon follows the level, and shows a mute glyph when muted or at zero.
    private void UpdateVisuals(int level)
    {
        var muted = volume.Muted;
        icon.Glyph = (muted || level == 0) ? "\uE74F"
            : level < 34 ? "\uE993"
            : level < 67 ? "\uE994"
            : "\uE995";
        valueText.Text = level.ToString();
    }

    // Borderless surface for the flyout and tray anchor. The settings window keeps its title bar.
    private static AppWindow ConfigureSurface(Window w, bool alwaysOnTop)
    {
        var appWindow = GetAppWindow(w);
        appWindow.IsShownInSwitchers = false;
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = alwaysOnTop;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }
        return appWindow;
    }

    private static AppWindow GetAppWindow(Window w)
    {
        var id = Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(w));
        return AppWindow.GetFromWindowId(id);
    }

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, int vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
}
