using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI;

namespace RiseMS.Equaliser;

public sealed partial class MainWindow : Window
{
    private static string GetSharedStateFilePath()
    {
        try
        {
            var folder = ApplicationData.Current.GetPublisherCacheFolder("RiseEqualiser");
            return Path.Combine(folder.Path, "equaliser.json");
        }
        catch
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMediaPlayer");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "equaliser.json");
        }
    }

    private static readonly int[] Frequencies = { 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    private static readonly string[] BandLabels = { "62 Hz", "125 Hz", "250 Hz", "500 Hz", "1 kHz", "2 kHz", "4 kHz", "8 kHz", "16 kHz" };
    private readonly Slider[] sliders = new Slider[9];
    private readonly ScaleTransform[] meterTransforms = new ScaleTransform[9];
    private readonly double[] bandLevels = new double[9];
    private readonly AudioSpectrumCapture spectrum = new();
    private readonly Dictionary<int, AppAudioRow> appRows = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer syncTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer meterTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer appScanTimer;
    private List<AppAudioRow> shownRows = new();
    private AppAudioRow? coreAppRow;
    private bool suppressEvents;
    private bool initialized;
    private long lastRevision;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const int BaseWindowWidth = 680;
    private const int BaseWindowHeight = 440;
    private double lastScale = -1;

    private void ApplyDpiScaledSize(double scale)
    {
        if (scale <= 0 || lastScale > 0) return;
        lastScale = scale;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(
            (int)Math.Round(BaseWindowWidth * scale),
            (int)Math.Round(BaseWindowHeight * scale)));
    }

    public MainWindow()
    {
        InitializeComponent();
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue("App.Theme", out var themeObj)
                && themeObj is string themeStr
                && Enum.TryParse<ElementTheme>(themeStr, out var savedTheme))
            {
                RootGrid.RequestedTheme = savedTheme;
            }
        }
        catch { }
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        SetTitleBar(EqTitleBar);
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        ApplyDpiScaledSize(dpi > 0 ? dpi / 96.0 : 1.0);
        RootGrid.Loaded += (_, _) =>
        {
            if (RootGrid.XamlRoot == null) return;
            ApplyDpiScaledSize(RootGrid.XamlRoot.RasterizationScale);
        };
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = true;
            presenter.IsMaximizable = true;
        }

        var accent = Application.Current.Resources.TryGetValue("SystemAccentColor", out var accentObj) && accentObj is Color accentColor
            ? accentColor
            : Color.FromArgb(255, 96, 165, 250);
        for (var i = 0; i < 9; i++)
        {
            var idx = i;
            var stack = new Grid { RowSpacing = 8 };
            stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var sliderHost = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };

            var meterTransform = new ScaleTransform { ScaleY = 0 };
            meterTransforms[i] = meterTransform;
            var meterBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 1),
                EndPoint = new Point(0.5, 0),
                GradientStops =
                {
                    new GradientStop { Color = WithAlpha(accent, 90), Offset = 0.0 },
                    new GradientStop { Color = WithAlpha(accent, 160), Offset = 0.65 },
                    new GradientStop { Color = WithAlpha(accent, 220), Offset = 1.0 }
                }
            };
            var meterBar = new Border
            {
                Width = 10,
                CornerRadius = new CornerRadius(5),
                Margin = new Thickness(0, 10, 0, 10),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false,
                Background = meterBrush,
                RenderTransformOrigin = new Point(0.5, 1.0),
                RenderTransform = meterTransform
            };
            sliderHost.Children.Add(meterBar);

            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Minimum = -12,
                Maximum = 12,
                StepFrequency = 0.5,
                TickFrequency = 6,
                TickPlacement = TickPlacement.Outside,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            slider.ValueChanged += (_, args) => OnBandChanged(idx, args.OldValue, args.NewValue);
            sliders[i] = slider;
            sliderHost.Children.Add(slider);

            Grid.SetRow(sliderHost, 0);
            stack.Children.Add(sliderHost);

            var label = new TextBlock
            {
                Text = BandLabels[i],
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetRow(label, 1);
            stack.Children.Add(label);

            Grid.SetColumn(stack, i);
            SlidersGrid.Children.Add(stack);
        }

        initialized = true;
        LoadFromRegistry();
        syncTimer = DispatcherQueue.CreateTimer();
        syncTimer.Interval = TimeSpan.FromMilliseconds(250);
        syncTimer.Tick += (_, _) => LoadFromRegistry();
        syncTimer.Start();

        spectrum.Start();
        meterTimer = DispatcherQueue.CreateTimer();
        meterTimer.Interval = TimeSpan.FromMilliseconds(33);
        meterTimer.Tick += (_, _) =>
        {
            spectrum.CopyLevels(bandLevels);
            for (var i = 0; i < 9; i++)
                meterTransforms[i].ScaleY = bandLevels[i];
            OnAppMeterTick();
        };
        meterTimer.Start();

        appScanTimer = DispatcherQueue.CreateTimer();
        appScanTimer.Interval = TimeSpan.FromSeconds(1.5);
        appScanTimer.Tick += (_, _) =>
        {
            if (volumeMixerActive) RefreshAppList();
            RefreshCoreAppRow();
        };
        appScanTimer.Start();

        Closed += (_, _) =>
        {
            syncTimer.Stop();
            meterTimer.Stop();
            appScanTimer.Stop();
            spectrum.Dispose();
            foreach (var row in appRows.Values)
                row.Dispose();
            appRows.Clear();
            DetachCoreAppRow();
        };
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || suppressEvents || PresetCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;
        if (tag == "Custom")
        {
            foreach (var s in sliders) s.IsEnabled = true;
            SaveToRegistry();
            return;
        }
        var enabled = tag != "Off";
        var bands = GetPresetBands(tag);
        suppressEvents = true;
        for (var i = 0; i < 9; i++)
        {
            sliders[i].IsEnabled = enabled;
            sliders[i].Value = bands[i];
        }
        suppressEvents = false;
        SaveToRegistry();
    }

    private bool volumeMixerActive;

    private void OnTabChanged(object sender, SelectionChangedEventArgs args)
    {
        volumeMixerActive = TabBar.SelectedItem is SegmentedItem item && item.Tag as string == "VolumeMixer";
        if (volumeMixerActive) RefreshAppList();
    }

    private void RefreshAppList()
    {
        var scanned = AudioSessionScanner.GetActiveAudioProcesses();
        var scannedPids = scanned.Select(p => p.Pid).ToHashSet();

        // Every listed app is captured, so drop a row as soon as its app leaves the scan.
        foreach (var row in appRows.Values.ToList())
        {
            if (scannedPids.Contains(row.ProcessId)) continue;
            row.Dispose();
            appRows.Remove(row.ProcessId);
        }

        foreach (var (pid, name) in scanned)
        {
            if (!appRows.ContainsKey(pid))
                {
                    var row = new AppAudioRow(pid, name);
                    appRows[pid] = row;
                }
        }

        var rows = appRows.Values.OrderBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        // Only rebind when the set of apps changes, so the list doesn't flicker on every rescan.
        if (!rows.SequenceEqual(shownRows))
        {
            shownRows = rows;
            AppsList.ItemsSource = rows;
        }
        AppsEmptyText.Text = "No apps are playing audio right now.";
        AppsEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        RefreshCoreAppRow();
    }

    private void RefreshCoreAppRow()
    {
        var corePid = AudioSessionScanner.FindProcessId(AudioSessionScanner.CoreAppProcessName);
        if (corePid is int pid)
        {
            if (coreAppRow is null || coreAppRow.ProcessId != pid)
            {
                DetachCoreAppRow();
                coreAppRow = new AppAudioRow(pid, AudioSessionScanner.CoreAppProcessName);
                coreAppRow.PropertyChanged += OnCoreAppRowChanged;
                CoreOutputCombo.ItemsSource = coreAppRow.OutputDevices;
                CoreOutputCombo.SelectedItem = coreAppRow.SelectedOutputDevice;
                CoreVolumeSlider.Value = coreAppRow.Volume;
                CoreMuteGlyph.Glyph = coreAppRow.MuteGlyph;
            }
            CoreAppHost.Visibility = Visibility.Visible;
            if (coreAppRow is not null)
                CoreLevelBar.Value = coreAppRow.Level;
        }
        else if (coreAppRow is not null)
        {
            DetachCoreAppRow();
            CoreAppHost.Visibility = Visibility.Collapsed;
        }
    }

    private void DetachCoreAppRow()
    {
        if (coreAppRow is null) return;
        coreAppRow.PropertyChanged -= OnCoreAppRowChanged;
        coreAppRow.Dispose();
        coreAppRow = null;
    }

    private void OnCoreAppRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (coreAppRow is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (coreAppRow is null) return;
            switch (e.PropertyName)
            {
                case nameof(AppAudioRow.MuteGlyph):
                    CoreMuteGlyph.Glyph = coreAppRow.MuteGlyph;
                    break;
                case nameof(AppAudioRow.Level):
                    CoreLevelBar.Value = coreAppRow.Level;
                    break;
            }
        });
    }

    private void OnCoreMuteClick(object sender, RoutedEventArgs e)
    {
        if (coreAppRow is not null)
            coreAppRow.IsMuted = !coreAppRow.IsMuted;
    }

    private void OnCoreVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (coreAppRow is null) return;
        coreAppRow.Volume = e.NewValue;
    }

    private void OnCoreOutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (coreAppRow is not null && CoreOutputCombo.SelectedItem is string device)
            coreAppRow.SelectedOutputDevice = device;
    }

    private void OnAppMuteClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AppAudioRow row })
            row.IsMuted = !row.IsMuted;
    }

    private void OnAppMeterTick()
    {
        foreach (var row in appRows.Values)
            row.Refresh();
    }

    private void OnBandChanged(int index, double oldValue, double newValue)
    {
        if (!initialized || suppressEvents) return;
        suppressEvents = true;
        if (MoveNearbyCheck.IsChecked == true)
        {
            var delta = newValue - oldValue;
            for (var i = 0; i < 9; i++)
            {
                if (i == index) continue;
                var dist = Math.Abs(i - index);
                if (dist <= 2)
                {
                    var factor = dist == 1 ? 0.55 : 0.22;
                    sliders[i].Value = Math.Clamp(sliders[i].Value + delta * factor, -12, 12);
                }
            }
        }
        SelectPresetTag("Custom");
        suppressEvents = false;
        SaveToRegistry();
    }

    private void SelectPresetTag(string tag)
    {
        foreach (var obj in PresetCombo.Items)
        {
            if (obj is ComboBoxItem item && item.Tag as string == tag)
            {
                PresetCombo.SelectedItem = item;
                return;
            }
        }
    }

    private void LoadFromRegistry()
    {
        try
        {
            var path = GetSharedStateFilePath();
            if (!File.Exists(path))
            {
                if (PresetCombo.SelectedIndex < 0) SelectPresetTag("Flat");
                return;
            }
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                if (PresetCombo.SelectedIndex < 0) SelectPresetTag("Flat");
                return;
            }
            var state = JsonSerializer.Deserialize<EqualiserState>(json);
            if (state == null || state.Revision == lastRevision) return;
            lastRevision = state.Revision;
            suppressEvents = true;
            var profile = string.IsNullOrWhiteSpace(state.Profile) ? (state.Enabled ? "Flat" : "Off") : state.Profile;
            var enabled = state.Enabled && profile != "Off";
            for (var i = 0; i < 9; i++)
            {
                sliders[i].IsEnabled = enabled;
                sliders[i].Value = state.Bands != null && state.Bands.Length == 9 ? Math.Clamp(state.Bands[i], -12, 12) : 0;
            }
            SelectPresetTag(profile);
            suppressEvents = false;
        }
        catch { }
    }

    private void SaveToRegistry()
    {
        try
        {
            var tag = (PresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Custom";
            var bands = new double[9];
            for (var i = 0; i < 9; i++) bands[i] = sliders[i].Value;
            var state = new EqualiserState
            {
                Enabled = tag != "Off",
                Profile = tag,
                Target = "RiseMediaPlayer",
                Bands = bands,
                Revision = DateTimeOffset.UtcNow.Ticks
            };
            lastRevision = state.Revision;
            var path = GetSharedStateFilePath();
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state));
            File.Move(temp, path, overwrite: true);
        }
        catch { }
    }

    private static double[] GetPresetBands(string profile) => profile switch
    {
        "BassBoost" => new[] { 8.0, 6.5, 4.0, 1.5, 0.0, 0.0, 0.0, 0.0, 0.0 },
        "Vocal" => new[] { -4.0, -2.5, 0.0, 3.0, 6.0, 6.0, 3.5, 1.0, 0.0 },
        "TrebleBoost" => new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 2.5, 5.5, 7.5, 8.0 },
        "NightMode" => new[] { 2.5, 1.5, 0.0, 0.0, 1.5, 1.5, 0.0, -1.5, -2.5 },
        "Cinema" => new[] { 6.0, 4.5, 2.5, 0.0, 0.0, 2.0, 3.5, 4.0, 2.5 },
        _ => new double[9]
    };

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private sealed class EqualiserState
    {
        public bool Enabled { get; set; } = true;
        public string? Profile { get; set; } = "Flat";
        public string? Target { get; set; } = "RiseMediaPlayer";
        public double[]? Bands { get; set; }
        public long Revision { get; set; }
    }
}
