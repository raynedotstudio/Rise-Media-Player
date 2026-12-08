using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using Rise.App.Player.Services;
using Windows.ApplicationModel.DataTransfer;

namespace Rise.App.Player;

public sealed partial class SettingsPlaybackPage : UserControl
{
    private static readonly (string Name, string Hex)[] SubtitleColours =
    [
        ("White", "#FFFFFF"),
        ("Yellow", "#FFFF00"),
        ("Black", "#000000"),
        ("Grey", "#808080"),
        ("Red", "#FF0000"),
        ("Blue", "#0000FF"),
    ];

    private bool initializing;
    private bool crossfadeInitializing;

    public SettingsPlaybackPage()
    {
        InitializeComponent();
        InitializeNowPlayingSettings();
    }

    public PlayerViewModel ViewModel { get; set; } = null!;

    private void OnTransportLayoutChanged(object? sender, EventArgs e) => RefreshNowPlayingSettings();

    internal SettingsViewModel Settings { get; set; } = null!;

    internal void SyncFromState()
    {
        OpenEqualiserCard.Command = ViewModel.OpenEqualiserCommand;
        initializing = true;
        try
        {
            PreservePitchToggle.IsOn = ViewModel.IsPitchPreserved;
            CrossfadeToggle.IsOn = Settings.CrossfadeEnabled;
            InitializeCrossfadeLengthCombo(Settings.CrossfadeSeconds);
            ComboBoxTagHelper.SelectByTag(SoundProfileCombo, ViewModel.SoundProfile.ToString(), selectFirstWhenMissing: true);
            EmbedExternalSubtitlesToggle.IsOn = Settings.EmbedExternalSubtitles;
            SyncSubtitleControls(Settings.SubtitleStyle);
            RefreshNowPlayingSettings();
            ViewModel.TransportLayoutChanged -= OnTransportLayoutChanged;
            ViewModel.TransportLayoutChanged += OnTransportLayoutChanged;
        }
        finally
        {
            initializing = false;
        }
    }

    private readonly Dictionary<TransportSection, ObservableCollection<TransportChip>> layoutItems = new();
    private TransportControl? draggedLayoutControl;

    // One drag-enabled grid per section. The grids only show the layout; every move goes through the view model.
    private void InitializeNowPlayingSettings()
    {
        var grids = new Dictionary<TransportSection, GridView>
        {
            [TransportSection.Left] = LeftLayoutGrid,
            [TransportSection.Center] = CentreLayoutGrid,
            [TransportSection.Right] = RightLayoutGrid
        };
        foreach (var (section, grid) in grids)
        {
            var items = new ObservableCollection<TransportChip>();
            layoutItems[section] = items;
            grid.ItemsSource = items;
            grid.SizeChanged += (_, _) => StretchChips(grid);
            grid.DragItemsStarting += (_, args) =>
            {
                draggedLayoutControl = ((TransportChip)args.Items[0]).Control;
                args.Data.RequestedOperation = DataPackageOperation.Move;
            };
            grid.DragItemsCompleted += (_, _) => draggedLayoutControl = null;
            grid.DragOver += (_, args) => args.AcceptedOperation = DataPackageOperation.Move;
            grid.Drop += (_, args) =>
            {
                if (draggedLayoutControl is not { } control) return;
                ViewModel.MoveTransportItem(control, section, InsertIndex(grid, control, args.GetPosition(grid)));
                args.Handled = true;
            };
        }
        PresetPicker.ItemsSource = Enum.GetValues<TransportLayoutPreset>();
    }

    private const double MinChipWidth = 112;

    // Spreads a row's chips across its full width, in as many columns as fit the minimum chip width.
    private static void StretchChips(GridView grid)
    {
        if (grid.ItemsPanelRoot is not ItemsWrapGrid wrap || grid.ActualWidth <= 0) return;
        var columns = Math.Max(1, Math.Floor(grid.ActualWidth / MinChipWidth));
        wrap.ItemWidth = grid.ActualWidth / columns;
    }

    private void RefreshNowPlayingSettings()
    {
        foreach (var (section, items) in layoutItems)
        {
            items.Clear();
            foreach (var control in ViewModel.TransportLayout.Items(section))
                if (control != TransportControl.Time || !ViewModel.TimeOnSeekBar) items.Add(TransportChip.For(control));
        }
        PresetPicker.SelectedItem = ViewModel.TransportPreset;
        TimeOnSeekBarCheck.IsChecked = ViewModel.TimeOnSeekBar;
    }

    // The position, among the other chips in reading order, that the pointer is in front of.
    private static int InsertIndex(GridView grid, TransportControl dragged, Windows.Foundation.Point pointer)
    {
        var index = 0;
        for (var i = 0; i < grid.Items.Count; i++)
        {
            if (((TransportChip)grid.Items[i]).Control == dragged) continue;
            if (grid.ContainerFromIndex(i) is not FrameworkElement chip) continue;
            var centre = chip.TransformToVisual(grid).TransformPoint(new Windows.Foundation.Point(chip.ActualWidth / 2, chip.ActualHeight / 2));
            var sameRow = Math.Abs(pointer.Y - centre.Y) <= chip.ActualHeight / 2;
            if (pointer.Y < centre.Y - chip.ActualHeight / 2 || (sameRow && pointer.X < centre.X)) return index;
            index++;
        }
        return index;
    }

    private void OnPresetPickerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PresetPicker.SelectedItem is TransportLayoutPreset preset) ViewModel.SelectTransportPreset(preset);
    }

    private void OnTimeOnSeekBarClick(object sender, RoutedEventArgs e) =>
        ViewModel.SetTimeOnSeekBar(TimeOnSeekBarCheck.IsChecked == true);

    internal void ApplyComponentStates(bool equaliserInstalled) =>
        EqualiserSection.Visibility = equaliserInstalled.ToVisibility();

    internal void SetPitchPreservedDisplay(bool on) => PreservePitchToggle.IsOn = on;

    internal void SetSoundProfileTag(string tag) => ComboBoxTagHelper.SelectByTag(SoundProfileCombo, tag, selectFirstWhenMissing: true);

    internal void SetSubtitleStyleFromSettings() => SyncSubtitleControls(Settings.SubtitleStyle);

    internal void SetInitializing(bool value) => initializing = value;
    // Subtitle font and colour controls must be filled before any change event can save the style.
    private void SyncSubtitleControls(PlayerSettings.SubtitleStyle style)
    {
        SubtitleSizeSlider.Value = style.FontSize;
        SubtitleShadowSlider.Value = style.ShadowDepth;
        SubtitleBackgroundOpacitySlider.Value = style.BackgroundOpacity;
        SubtitleBottomMarginSlider.Value = style.BottomMargin;
        SubtitlePaddingSlider.Value = style.Padding;
        SubtitleCornerRadiusSlider.Value = style.CornerRadius;
        SubtitleBlurSlider.Value = style.BlurRadius;
        FillFontCombo(style.FontFamily);
        SubtitleOutlineToggle.IsOn = style.Outline;
        SubtitleBackgroundToggle.IsOn = style.Background;
        UpdateSubtitleDependentControls();
        FillColourCombo(SubtitleTextColourCombo, style.TextColour);
        FillColourCombo(SubtitleOutlineColourCombo, style.OutlineColour);
        FillColourCombo(SubtitleBackgroundColourCombo, style.BackgroundColour);
        RefreshSubtitlePreview(style);
    }

    // Outline and background options only apply while their toggle is on.
    private void UpdateSubtitleDependentControls()
    {
        SubtitleOutlineColourCombo.IsEnabled = SubtitleOutlineToggle.IsOn;
        SubtitleBackgroundColourCombo.IsEnabled = SubtitleBackgroundToggle.IsOn;
        SubtitleBackgroundOpacitySlider.IsEnabled = SubtitleBackgroundToggle.IsOn;
    }

    // Font names come from the installed-font registry table; the empty entry means the default font.
    private void FillFontCombo(string selected)
    {
        SubtitleFontCombo.Items.Clear();
        SubtitleFontCombo.Items.Add(new ComboBoxItem { Content = Strings.Get("Settings_SubtitleFont_Default.Text"), Tag = "" });
        foreach (var family in InstalledFontFamilies())
            SubtitleFontCombo.Items.Add(new ComboBoxItem { Content = family, Tag = family });
        var index = 0;
        for (var i = 0; i < SubtitleFontCombo.Items.Count; i++)
        {
            if (string.Equals((SubtitleFontCombo.Items[i] as ComboBoxItem)?.Tag?.ToString(), selected, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        SubtitleFontCombo.SelectedIndex = index;
    }

    private static IEnumerable<string> InstalledFontFamilies()
    {
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var fonts = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts");
            if (fonts is null) return names;
            foreach (var value in fonts.GetValueNames())
            {
                // Entries look like "Segoe UI Bold (TrueType)"; keep the family part only.
                var name = value;
                var open = name.IndexOf(" (", StringComparison.Ordinal);
                if (open > 0) name = name[..open];
                foreach (var style in new[] { " Bold", " Italic", " Light", " Semibold", " Black" })
                    if (name.EndsWith(style, StringComparison.Ordinal)) name = name[..^style.Length];
                if (name.Length > 0) names.Add(name);
            }
        }
        catch { }
        return names;
    }

    private static void FillColourCombo(ComboBox combo, string hex)
    {
        combo.Items.Clear();
        foreach (var (name, value) in SubtitleColours) combo.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        ComboBoxTagHelper.SelectByTag(combo, hex);
    }

    private void InitializeCrossfadeLengthCombo(int seconds)
    {
        crossfadeInitializing = true;
        try
        {
            CrossfadeLengthCombo.Items.Clear();
            for (var s = PlayerSettings.MinCrossfadeSeconds; s <= PlayerSettings.MaxCrossfadeSeconds; s++)
                CrossfadeLengthCombo.Items.Add($"{s} s");
            CrossfadeLengthCombo.SelectedIndex = Math.Clamp(seconds, PlayerSettings.MinCrossfadeSeconds, PlayerSettings.MaxCrossfadeSeconds) - PlayerSettings.MinCrossfadeSeconds;
        }
        finally { crossfadeInitializing = false; }
    }

    private void OnCrossfadeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Settings.CrossfadeEnabled = CrossfadeToggle.IsOn;
    }

    private void OnCrossfadeLengthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || crossfadeInitializing || CrossfadeLengthCombo.SelectedIndex < 0) return;
        Settings.CrossfadeSeconds = CrossfadeLengthCombo.SelectedIndex + PlayerSettings.MinCrossfadeSeconds;
    }

    private void OnSubtitleStyleChanged(object sender, RangeBaseValueChangedEventArgs e) => SaveSubtitleFromControls();

    private void OnSubtitleStyleToggled(object sender, RoutedEventArgs e)
    {
        UpdateSubtitleDependentControls();
        SaveSubtitleFromControls();
    }

    private void OnSubtitleStyleComboChanged(object sender, SelectionChangedEventArgs e) => SaveSubtitleFromControls();

    private void OnEmbedExternalSubtitlesToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        Settings.EmbedExternalSubtitles = EmbedExternalSubtitlesToggle.IsOn;
    }

    private void SaveSubtitleFromControls()
    {
        if (initializing || ViewModel is null) return;
        var text = SubtitleTextColourCombo?.SelectedItem as ComboBoxItem;
        var outline = SubtitleOutlineColourCombo?.SelectedItem as ComboBoxItem;
        var background = SubtitleBackgroundColourCombo?.SelectedItem as ComboBoxItem;
        if (text is null || outline is null || background is null || SubtitleSizeSlider is null) return;
        var style = new PlayerSettings.SubtitleStyle(
            FontSize: (int)SubtitleSizeSlider.Value,
            TextColour: (string)text.Tag,
            Outline: SubtitleOutlineToggle.IsOn,
            OutlineColour: (string)outline.Tag,
            OutlineSize: PlayerSettings.SubtitleStyle.Default.OutlineSize,
            ShadowDepth: (int)SubtitleShadowSlider.Value,
            Background: SubtitleBackgroundToggle.IsOn,
            BackgroundColour: (string)background.Tag,
            BackgroundOpacity: (int)SubtitleBackgroundOpacitySlider.Value,
            BottomMargin: (int)SubtitleBottomMarginSlider.Value,
            Padding: (int)SubtitlePaddingSlider.Value,
            CornerRadius: (int)SubtitleCornerRadiusSlider.Value,
            BlurRadius: (int)SubtitleBlurSlider.Value,
            FontFamily: (SubtitleFontCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty);
        Settings.SubtitleStyle = style;
        RefreshSubtitlePreview(style);
    }

    // Mirrors PlayerPage.ApplySubtitleOverlayStyle so the preview matches the rendered overlay.
    private void RefreshSubtitlePreview(PlayerSettings.SubtitleStyle style)
    {
        if (SubtitlePreviewText is null) return;
        SubtitleStyling.ApplyText(SubtitlePreviewText, SubtitlePreviewShadow, SubtitlePreviewShadowOffset, style);
        SubtitleStyling.ApplyDropShadow(SubtitlePreviewText, style);
        SubtitlePreviewBox.Padding = new Thickness(style.Padding);
        SubtitlePreviewBox.CornerRadius = new CornerRadius(style.CornerRadius);
        SubtitlePreviewBox.Background = SubtitleStyling.BoxBackground(style);
    }

    private void OnPreservePitchToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        if (ViewModel.IsPitchPreserved != PreservePitchToggle.IsOn)
            ViewModel.TogglePreservePitchCommand.Execute(null);
    }

    private void OnSoundProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || SoundProfileCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
            ViewModel.SelectSoundProfileCommand.Execute(tag);
    }
}

// One now-playing bar control as shown in settings: its icon and label.
internal sealed record TransportChip(TransportControl Control, string Glyph, FontFamily Font, string Label)
{
    private static readonly FontFamily Segoe = new("Segoe Fluent Icons");

    internal static TransportChip For(TransportControl control)
    {
        var media = (FontFamily)Application.Current.Resources["MediaPlayerIcons"];
        return control switch
        {
            TransportControl.Play => new(control, "\uE768", Segoe, "Play"),
            TransportControl.SkipBack => new(control, "\uED3C", media, "Skip back"),
            TransportControl.Previous => new(control, "\uE892", Segoe, "Previous"),
            TransportControl.Next => new(control, "\uE893", Segoe, "Next"),
            TransportControl.SkipForward => new(control, "\uED3D", media, "Skip forward"),
            TransportControl.Chapters => new(control, "\uE8FD", Segoe, "Chapters"),
            TransportControl.Time => new(control, "\uE916", Segoe, "Time"),
            TransportControl.Volume => new(control, "\uE995", Segoe, "Volume"),
            TransportControl.Tracks => new(control, "\uED1E", Segoe, "Subtitles"),
            TransportControl.Lyrics => new(control, "\uF12E", Segoe, "Lyrics"),
            TransportControl.Queue => new(control, "\uE90B", Segoe, "Queue"),
            TransportControl.Fit => new(control, "\uE799", Segoe, "Zoom"),
            TransportControl.FullScreen => new(control, "\uE740", Segoe, "Full screen"),
            _ => new(control, "\uE713", Segoe, "Settings")
        };
    }
}
