using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CommunityToolkit.WinUI.Controls;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class SettingsView : UserControl
{
    private readonly Action<ElementTheme> onThemeChanged;
    private bool initializing;

    public PlayerViewModel ViewModel { get; }

    public SettingsView(PlayerViewModel viewModel, Action<ElementTheme> onThemeChanged, bool compactSidebar = false)
    {
        ViewModel = viewModel;
        this.onThemeChanged = onThemeChanged;
        // Controls raise change events while XAML loads and while combos are filled; those must not save.
        initializing = true;
        InitializeComponent();
        FeedbackButton.Visibility = GitHubFeedback.Available ? Visibility.Visible : Visibility.Collapsed;
        lyricsDefaultIcon = LyricsSegment.Icon ?? new FontIcon();
        ammDefaultIcon = AmmSegment.Icon ?? new FontIcon();
        visualiserDefaultIcon = VisualiserSegment.Icon ?? new FontIcon();

        var segmentLabels = new (SegmentedItem Segment, string Label)[]
        {
            (CoreSegment, Strings.Get("Settings_Segment_Core.Content")),
            (VisualiserSegment, Strings.Get("Settings_Segment_Visualiser.Content")),
            (LyricsSegment, Strings.Get("Settings_Segment_Lyrics.Content")),
            (AmmSegment, Strings.Get("Settings_Segment_Amm.Content")),
        };
        foreach (var (segment, label) in segmentLabels)
        {
            ToolTipService.SetToolTip(segment, label);
            AutomationProperties.SetName(segment, label);
        }
        ViewModel.LyricsChanged += OnExtensionsChanged;
        Unloaded += (_, _) => ViewModel.LyricsChanged -= OnExtensionsChanged;

        if (compactSidebar)
        {
            // The sidebar shows only the sections that matter while playing; the full page keeps all of them.
            SettingsTitle.Visibility = Visibility.Collapsed;
            AppearanceSection.Visibility = Visibility.Collapsed;
            AboutSection.Visibility = Visibility.Collapsed;
        }

        UpdateComponentStates();
        RefreshExtensionList();
        ShowPage(0);

        RootGrid.RequestedTheme = PlayerSettings.LoadTheme();
        initializing = false;
        SyncControlsFromState();
    }

    private void RefreshExtensionList()
    {
        BuildSegmentFlyout(VisualiserSegmentFlyout, ExtensionStore.VisualiserExtensionId);
        BuildSegmentFlyout(LyricsSegmentFlyout, ExtensionStore.LyricsExtensionId);
        BuildSegmentFlyout(AmmSegmentFlyout, ExtensionStore.AmmExtensionId);
        UpdateSegmentGlyphs();
        UpdateComponentStates();
    }

    private readonly IconElement lyricsDefaultIcon;
    private readonly IconElement ammDefaultIcon;
    private readonly IconElement visualiserDefaultIcon;

    // Shows each extension's manifest glyph on its segment, when the extension is installed.
    private void UpdateSegmentGlyphs()
    {
        var installed = ExtensionStore.ListInstalled();
        SetSegmentGlyph(VisualiserSegment, visualiserDefaultIcon, installed.FirstOrDefault(m => m.Id == ExtensionStore.VisualiserExtensionId)?.Glyph);
        SetSegmentGlyph(LyricsSegment, lyricsDefaultIcon, installed.FirstOrDefault(m => m.Id == ExtensionStore.LyricsExtensionId)?.Glyph);
        SetSegmentGlyph(AmmSegment, ammDefaultIcon, installed.FirstOrDefault(m => m.Id == ExtensionStore.AmmExtensionId)?.Glyph);
    }

    private static void SetSegmentGlyph(SegmentedItem segment, IconElement defaultIcon, string? glyph)
    {
        var character = ExtensionManifest.ToGlyph(glyph);
        segment.Icon = character is not null ? new FontIcon { Glyph = character } : defaultIcon;
    }

    // Right-click on an extension segment: name and version as a disabled header, then Remove.
    private void BuildSegmentFlyout(MenuFlyout flyout, string id)
    {
        flyout.Items.Clear();
        var manifest = ExtensionStore.ListInstalled().FirstOrDefault(m => m.Id == id);
        if (manifest is null) return;

        var header = new MenuFlyoutItem
        {
            Text = $"{manifest.Name} {manifest.Version}",
            IsEnabled = false
        };
        var remove = new MenuFlyoutItem { Tag = id, Icon = new FontIcon { Glyph = "\uE74D" } };
        remove.Text = Strings.Get("Settings_RemoveExtension.Content");
        remove.Click += OnRemoveExtensionClick;

        flyout.Items.Add(header);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(remove);
    }

    private void OnSegmentChanged(object sender, SelectionChangedEventArgs args) =>
        ShowPage(segmentedControl.SelectedIndex);

    private void OnExtensionsChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(RefreshExtensionList);

    // Index order matches the segmented items: 0 Core, 1 Visualiser, 2 Lyrics, 3 AMM.
    private void ShowPage(int index)
    {
        // The segmented control can raise SelectionChanged while InitializeComponent is still
        // building the tree, before the page fields are assigned.
        if (CorePage is null || VisualiserPage is null || LyricsPage is null || AmmPage is null) return;

        CorePage.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        VisualiserPage.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        LyricsPage.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        AmmPage.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Builds the install menu: catalogue packages first, then a local import below them.
    private async void OnInstallExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;
        var flyout = new MenuFlyout();
        var entries = await ExtensionStore.FetchCatalogAsync();
        var installed = ExtensionStore.ListInstalled().ToDictionary(m => m.Id, m => m.Version, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            // Only offer packages that are missing or newer than the installed copy.
            if (installed.TryGetValue(entry.Id, out var currentVersion)
                && !ExtensionStore.IsNewerVersion(entry.Version, currentVersion)) continue;

            var label = string.IsNullOrEmpty(entry.Version) ? entry.Name : $"{entry.Name} {entry.Version}";
            var item = new MenuFlyoutItem { Text = label, Tag = entry };
            var glyph = ExtensionManifest.ToGlyph(entry.Glyph);
            if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
            item.Click += OnCatalogItemClick;
            flyout.Items.Add(item);
        }
        if (entries.Count > 0) flyout.Items.Add(new MenuFlyoutSeparator());

        var import = new MenuFlyoutItem { Text = Strings.Get("Settings_ImportLocalExtension.Text") };
        import.Click += OnImportLocalClick;
        flyout.Items.Add(import);

        flyout.ShowAt(anchor);
    }

    private async void OnCatalogItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: CatalogEntry entry }) return;
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, entry.Name, entry.Version)) return;
        await ViewModel.InstallFromCatalogAsync(entry);
        RefreshExtensionList();
    }

    private async void OnImportLocalClick(object sender, RoutedEventArgs e)
    {
        var path = await ExtensionStore.PickPackageAsync(App.CurrentWindowHandle);
        if (path == null) return;

        var manifest = ExtensionStore.ReadLocalPackage(path);
        if (manifest == null)
        {
            ViewModel.Error = Strings.Get("Settings_InvalidPackage.Text");
            return;
        }
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, manifest.Name, manifest.Version)) return;

        ViewModel.InstallLocalExtension(path);
        RefreshExtensionList();
    }

    private async void OnRemoveExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string id }) return;
        if (await ExtensionDialogs.ConfirmRemoveAsync(XamlRoot, ViewModel, id))
            RefreshExtensionList();
    }


    private void SyncControlsFromState()
    {
        initializing = true;
        try
        {
            SelectByTag(ThemeCombo, PlayerSettings.LoadTheme().ToString());
            SelectByTag(LanguageCombo, PlayerSettings.LoadLanguage());
            SelectByTag(LayoutCombo, ViewModel.LayoutMode.ToString());
            SelectByTag(BackdropCombo, PlayerSettings.LoadNowPlayingBackdrop());
            SelectByTag(VisualisationCombo, ViewModel.Visualisation.ToString());
            VisualiserModeToggle.IsOn = ViewModel.VisualiserMode;
            SelectByTag(VisualiserColourSourceCombo, PlayerSettings.LoadVisualiserColourSource());
            RebuildCustomColourSwatches();
            PreservePitchToggle.IsOn = ViewModel.IsPitchPreserved;
            CrossfadeToggle.IsOn = PlayerSettings.LoadCrossfadeEnabled();
            InitializeCrossfadeLengthCombo(PlayerSettings.LoadCrossfadeSeconds());
            SelectByTag(SoundProfileCombo, ViewModel.SoundProfile.ToString());
            AdvancedModeToggle.IsOn = PlayerSettings.LoadAdvancedMode();
            LyricsInternetToggle.IsOn = PlayerSettings.LoadLyricsInternetFallback();
            LyricsUnisonCheck.IsChecked = PlayerSettings.LoadLyricsUnison();
            LyricsLrclibCheck.IsChecked = PlayerSettings.LoadLyricsLrclib();
            LyricsEmbedToggle.IsOn = PlayerSettings.LoadLyricsEmbed();

            var (ammMenu, ammProps, ammConv) = PlayerSettings.LoadAmmContextMenu();
            AmmShowMenuToggle.IsOn = ammMenu;
            AmmShowPropertiesToggle.IsOn = ammProps;
            AmmShowConvertToggle.IsOn = ammConv;
            AmmShowPropertiesToggle.IsEnabled = ammMenu;
            AmmShowConvertToggle.IsEnabled = ammMenu;
            SyncSubtitleControls(PlayerSettings.LoadSubtitleStyle());
        }
        finally
        {
            initializing = false;
        }
    }

    private static readonly (string Name, string Hex)[] SubtitleColours =
    [
        ("White", "#FFFFFF"),
        ("Yellow", "#FFFF00"),
        ("Black", "#000000"),
        ("Grey", "#808080"),
        ("Red", "#FF0000"),
        ("Blue", "#0000FF"),
    ];

    private void SyncSubtitleControls(PlayerSettings.SubtitleStyle style)
    {
        SubtitleSizeSlider.Value = style.FontSize;
        SubtitleShadowSlider.Value = style.ShadowDepth;
        SubtitleBackgroundOpacitySlider.Value = style.BackgroundOpacity;
        SubtitleBottomMarginSlider.Value = style.BottomMargin;
        SubtitleOutlineToggle.IsOn = style.Outline;
        SubtitleBackgroundToggle.IsOn = style.Background;
        FillColourCombo(SubtitleTextColourCombo, style.TextColour);
        FillColourCombo(SubtitleOutlineColourCombo, style.OutlineColour);
        FillColourCombo(SubtitleBackgroundColourCombo, style.BackgroundColour);
    }

    private static void FillColourCombo(ComboBox combo, string hex)
    {
        combo.Items.Clear();
        foreach (var (name, value) in SubtitleColours) combo.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        SelectByTag(combo, hex);
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || ThemeCombo.SelectedItem is not ComboBoxItem item) return;
        if (!Enum.TryParse<ElementTheme>(item.Tag?.ToString(), out var theme)) return;
        PlayerSettings.SaveTheme(theme);
        RootGrid.RequestedTheme = theme;
        onThemeChanged(theme);
    }

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || LanguageCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (string.IsNullOrEmpty(tag) || tag == PlayerSettings.LoadLanguage()) return;
        PlayerSettings.SaveLanguage(tag);
        ViewModel.RequestRestart(Strings.Format("Settings_Language_RestartBar.Title", item.Content?.ToString() ?? tag));
    }

    private void OnLayoutSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || LayoutCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
            ViewModel.SelectPlayerLayoutCommand.Execute(tag);
    }

    private async void OnVisualisationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || VisualisationCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
        {
            try { await ViewModel.ChangeVisualisationCommand.ExecuteAsync(tag); }
            catch { }
        }
    }

    private void OnVisualiserModeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        ViewModel.VisualiserMode = VisualiserModeToggle.IsOn;
    }

    private bool crossfadeInitializing;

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
        PlayerSettings.SaveCrossfadeEnabled(CrossfadeToggle.IsOn);
        ApplyCrossfadeToPlayback();
    }

    private void OnCrossfadeLengthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || crossfadeInitializing || CrossfadeLengthCombo.SelectedIndex < 0) return;
        PlayerSettings.SaveCrossfadeSeconds(CrossfadeLengthCombo.SelectedIndex + PlayerSettings.MinCrossfadeSeconds);
        ApplyCrossfadeToPlayback();
    }

    private void ApplyCrossfadeToPlayback() => ViewModel.ApplyCrossfadeSettings();

    private void OnSubtitleStyleChanged(object sender, RangeBaseValueChangedEventArgs e) => SaveSubtitleFromControls();

    private void OnSubtitleStyleToggled(object sender, RoutedEventArgs e) => SaveSubtitleFromControls();

    private void OnSubtitleStyleComboChanged(object sender, SelectionChangedEventArgs e) => SaveSubtitleFromControls();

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
            BottomMargin: (int)SubtitleBottomMarginSlider.Value);
        PlayerSettings.SaveSubtitleStyle(style);
        ViewModel.ApplySubtitleStyle();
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

    private void OnBackdropSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || BackdropCombo.SelectedItem is not ComboBoxItem item) return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
        {
            PlayerSettings.SaveNowPlayingBackdrop(tag);
            ViewModel.NotifyBackdropChanged();
        }
    }

    private void OnAdvancedModeToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveAdvancedMode(AdvancedModeToggle.IsOn);
    }

    private void OnLyricsUnisonChecked(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveLyricsUnison(LyricsUnisonCheck.IsChecked == true);
    }

    private void OnLyricsLrclibChecked(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveLyricsLrclib(LyricsLrclibCheck.IsChecked == true);
    }

    private async void OnFeedbackClick(object sender, RoutedEventArgs e)
        => await GitHubFeedback.OpenAsync();

    private async void OnOpenDefaultAppsClick(object sender, RoutedEventArgs e)
    {
        // Packaged apps that declare file types are addressed by their AUMID rather than a registered app name.
        var aumid = Uri.EscapeDataString($"{Windows.ApplicationModel.Package.Current.Id.FamilyName}!App");
        var launched = await Launcher.LaunchUriAsync(new Uri($"ms-settings:defaultapps?registeredAUMID={aumid}"));
        if (!launched)
            await Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps"));
    }

    private void OnLyricsInternetToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveLyricsInternetFallback(LyricsInternetToggle.IsOn);
    }

    private void OnLyricsEmbedToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        PlayerSettings.SaveLyricsEmbed(LyricsEmbedToggle.IsOn);
    }

    private void OnAmmContextMenuToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        bool menuOn = AmmShowMenuToggle.IsOn;
        AmmShowPropertiesToggle.IsEnabled = menuOn;
        AmmShowConvertToggle.IsEnabled = menuOn;
        PlayerSettings.SaveAmmContextMenu(
            menuOn,
            AmmShowPropertiesToggle.IsOn,
            AmmShowConvertToggle.IsOn);
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { ShellContextMenuRegistrar.Register(); }
            catch { }
        });
    }

    private async void OnResetSettingsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            PlayerSettings.SaveTheme(ElementTheme.Default);
            RootGrid.RequestedTheme = ElementTheme.Default;
            onThemeChanged(ElementTheme.Default);

            ViewModel.SelectPlayerLayoutCommand.Execute(PlayerLayoutMode.Default.ToString());
            await ViewModel.ChangeVisualisationCommand.ExecuteAsync(AudioVisualisation.AlbumArt.ToString());
            ViewModel.VisualiserMode = false;
            PlayerSettings.SaveUseAlbumArtVisualiserColors(false);
            VisualiserExtensionHost.Renderer?.SetUseAlbumArtColors(false);
            PlayerSettings.SaveNowPlayingBackdrop("Acrylic");
            ViewModel.NotifyBackdropChanged();
            PlayerSettings.SaveAdvancedMode(false);
            PlayerSettings.SaveLyricsUnison(true);
            PlayerSettings.SaveLyricsLrclib(true);
            PlayerSettings.SaveLyricsInternetFallback(true);
            PlayerSettings.SaveLyricsEmbed(false);
            if (!ViewModel.IsPitchPreserved)
                ViewModel.TogglePreservePitchCommand.Execute(null);
            ViewModel.SelectSoundProfileCommand.Execute(SoundProfile.Flat.ToString());

            SyncControlsFromState();
        }
        catch { }
    }

    private void OnVisualiserColourSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || VisualiserColourSourceCombo.SelectedItem is not ComboBoxItem item) return;
        var source = item.Tag?.ToString() ?? "AlbumArt";
        PlayerSettings.SaveVisualiserColourSource(source);
        CustomColoursCard.Visibility = source == "Custom" ? Visibility.Visible : Visibility.Collapsed;
        ViewModel.RefreshVisualiserPalette();
    }

    private void RebuildCustomColourSwatches()
    {
        CustomColourSwatches.Children.Clear();
        var colours = PlayerSettings.LoadCustomVisualiserColours();
        CustomColoursCard.Visibility = PlayerSettings.LoadVisualiserColourSource() == "Custom" ? Visibility.Visible : Visibility.Collapsed;
        AddCustomColourButton.IsEnabled = colours.Count < 8;
        for (var i = 0; i < colours.Count; i++)
        {
            var index = i;
            var colour = new Microsoft.UI.Xaml.Media.SolidColorBrush(ParseHexColor(colours[i]));
            var swatch = new Button
            {
                Padding = new Thickness(0),
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
                Background = colour,
                Content = null,
            };
            swatch.Click += (_, _) => OpenCustomColourPicker(index, swatch);

            var removeItem = new MenuFlyoutItem { Text = "Remove", Icon = new FontIcon { Glyph = "\uE74D" }, IsEnabled = colours.Count > 1 };
            removeItem.Click += (_, _) => RemoveCustomColour(index);
            swatch.ContextFlyout = new MenuFlyout { Items = { removeItem } };

            var remove = new Button
            {
                Content = new FontIcon { Glyph = "\uE711", FontSize = 10 },
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                MinWidth = 0,
                MinHeight = 0,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, -6, -6, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                IsEnabled = colours.Count > 1,
            };
            remove.Click += (_, _) => RemoveCustomColour(index);

            var cell = new Grid { Width = 36, Height = 36 };
            cell.Children.Add(swatch);
            cell.Children.Add(remove);
            CustomColourSwatches.Children.Add(cell);
        }
    }

    private void RemoveCustomColour(int index)
    {
        var list = PlayerSettings.LoadCustomVisualiserColours();
        if (list.Count <= 1 || index < 0 || index >= list.Count) return;
        list.RemoveAt(index);
        PlayerSettings.SaveCustomVisualiserColours(list);
        RebuildCustomColourSwatches();
        ViewModel.RefreshVisualiserPalette();
    }

    private void OpenCustomColourPicker(int index, Button anchor)
    {
        var colours = PlayerSettings.LoadCustomVisualiserColours();
        var picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
            Color = ParseHexColor(colours[index]),
        };
        var flyout = new Flyout { Content = picker };
        picker.ColorChanged += (_, args) =>
        {
            var list = PlayerSettings.LoadCustomVisualiserColours();
            list[index] = $"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}";
            PlayerSettings.SaveCustomVisualiserColours(list);
            RebuildCustomColourSwatches();
            ViewModel.RefreshVisualiserPalette();
        };
        flyout.ShowAt(anchor);
    }

    private void OnAddCustomColourClick(object sender, RoutedEventArgs e)
    {
        var list = PlayerSettings.LoadCustomVisualiserColours();
        if (list.Count >= 8) return;
        list.Add("#FF3B30");
        PlayerSettings.SaveCustomVisualiserColours(list);
        RebuildCustomColourSwatches();
        ViewModel.RefreshVisualiserPalette();
    }

    private static Windows.UI.Color ParseHexColor(string hex)
    {
        var text = hex.TrimStart('#');
        return Windows.UI.Color.FromArgb(0xFF,
            Convert.ToByte(text[..2], 16),
            Convert.ToByte(text[2..4], 16),
            Convert.ToByte(text[4..6], 16));
    }

    internal async System.Threading.Tasks.Task RunSettingsSelfTestAsync(Action<string> log)
    {
        void Check(string name, bool ok, string detail = "") =>
            log(ok ? $"PASS: Setting '{name}'{(string.IsNullOrEmpty(detail) ? "" : $" ({detail})")}"
                   : $"FAIL: Setting '{name}'{(string.IsNullOrEmpty(detail) ? "" : $" ({detail})")}");

        await System.Threading.Tasks.Task.Delay(150);

        var origTheme = PlayerSettings.LoadTheme();
        var origLayout = ViewModel.LayoutMode;
        var origBackdrop = PlayerSettings.LoadNowPlayingBackdrop();
        var origVis = ViewModel.Visualisation;
        var origVisMode = ViewModel.VisualiserMode;
        var origArtColors = PlayerSettings.LoadUseAlbumArtVisualiserColors();
        var origColourSource = PlayerSettings.LoadVisualiserColourSource();
        var origPitch = ViewModel.IsPitchPreserved;
        var origSound = ViewModel.SoundProfile;
        var origAdv = PlayerSettings.LoadAdvancedMode();
        var origAmm = PlayerSettings.LoadAmmContextMenu();

        try
        {
            SelectByTag(ThemeCombo, "Light");
            await System.Threading.Tasks.Task.Delay(50);
            Check("AppTheme=Light", PlayerSettings.LoadTheme() == ElementTheme.Light && RootGrid.RequestedTheme == ElementTheme.Light);

            SelectByTag(LayoutCombo, "WindowsMediaPlayer");
            await System.Threading.Tasks.Task.Delay(50);
            Check("PlayerLayout=WMP", ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer && ViewModel.WmpLayoutVisibility == "Visible");

            SelectByTag(BackdropCombo, "Mica");
            await System.Threading.Tasks.Task.Delay(50);
            Check("NowPlayingBackdrop=Mica", PlayerSettings.LoadNowPlayingBackdrop() == "Mica");
            SelectByTag(BackdropCombo, "Tabbed");
            await System.Threading.Tasks.Task.Delay(50);
            Check("NowPlayingBackdrop=Tabbed", PlayerSettings.LoadNowPlayingBackdrop() == "Tabbed");

            SelectByTag(VisualisationCombo, "Bars");
            await System.Threading.Tasks.Task.Delay(650);
            Check("AudioVisualisation=Bars", ViewModel.Visualisation == AudioVisualisation.Bars);

            VisualiserModeToggle.IsOn = !origVisMode;
            await System.Threading.Tasks.Task.Delay(50);
            Check("VisualiserMode", ViewModel.VisualiserMode == !origVisMode);

            SelectByTag(VisualiserColourSourceCombo, "Custom");
            await System.Threading.Tasks.Task.Delay(50);
            Check("VisualiserColourSource=Custom", PlayerSettings.LoadVisualiserColourSource() == "Custom" && CustomColoursCard.Visibility == Visibility.Visible);
            SelectByTag(VisualiserColourSourceCombo, origColourSource);
            await System.Threading.Tasks.Task.Delay(50);
            Check("VisualiserColourSource restored", PlayerSettings.LoadVisualiserColourSource() == origColourSource);

            PreservePitchToggle.IsOn = !origPitch;
            await System.Threading.Tasks.Task.Delay(50);
            Check("PreservePitch", ViewModel.IsPitchPreserved == !origPitch);

            if (ViewModel.IsEqualiserInstalled)
            {
                SelectByTag(SoundProfileCombo, "BassBoost");
                await System.Threading.Tasks.Task.Delay(50);
                Check("SoundProfile=BassBoost", ViewModel.SoundProfile == SoundProfile.BassBoost);
            }

            AdvancedModeToggle.IsOn = !origAdv;
            await System.Threading.Tasks.Task.Delay(50);
            Check("AdvancedMode", PlayerSettings.LoadAdvancedMode() == !origAdv);

            if (ShellContextMenuRegistrar.IsAmmInstalled())
            {
                AmmShowMenuToggle.IsOn = false;
                await System.Threading.Tasks.Task.Delay(50);
                Check("AmmContextMenuDisabled", !PlayerSettings.LoadAmmContextMenu().ShowMenu && !AmmShowPropertiesToggle.IsEnabled && !AmmShowConvertToggle.IsEnabled);
                AmmShowMenuToggle.IsOn = origAmm.ShowMenu;
                AmmShowPropertiesToggle.IsOn = origAmm.ShowProperties;
                AmmShowConvertToggle.IsOn = origAmm.ShowConvert;
            }

            OnResetSettingsClick(this, new RoutedEventArgs());
            await System.Threading.Tasks.Task.Delay(450);
            Check("ResetSettings",
                PlayerSettings.LoadTheme() == ElementTheme.Default &&
                ViewModel.LayoutMode == PlayerLayoutMode.Default &&
                ViewModel.Visualisation == AudioVisualisation.AlbumArt &&
                !ViewModel.VisualiserMode &&
                !PlayerSettings.LoadUseAlbumArtVisualiserColors() &&
                PlayerSettings.LoadNowPlayingBackdrop() == "Acrylic" &&
                !PlayerSettings.LoadAdvancedMode() &&
                ViewModel.IsPitchPreserved);
        }
        finally
        {
            PlayerSettings.SaveTheme(origTheme);
            onThemeChanged(origTheme);
            ViewModel.SelectPlayerLayoutCommand.Execute(origLayout.ToString());
            await ViewModel.ChangeVisualisationCommand.ExecuteAsync(origVis.ToString());
            ViewModel.VisualiserMode = origVisMode;
            PlayerSettings.SaveVisualiserColourSource(origColourSource);
            VisualiserExtensionHost.Renderer?.SetUseAlbumArtColors(origArtColors);
            PlayerSettings.SaveNowPlayingBackdrop(origBackdrop);
            ViewModel.NotifyBackdropChanged();
            PlayerSettings.SaveAdvancedMode(origAdv);
            if (ViewModel.IsPitchPreserved != origPitch)
                ViewModel.TogglePreservePitchCommand.Execute(null);
            ViewModel.SelectSoundProfileCommand.Execute(origSound.ToString());
        }
    }

    private void UpdateComponentStates()
    {
        var eqEnabled = PlayerSettings.IsComponentEnabled("Equaliser");
        var eqInstalled = eqEnabled && ViewModel.IsEqualiserInstalled;
        var ammInstalled = ViewModel.AmmExtensionLoaded;
        var lyricsInstalled = ViewModel.LyricsExtensionLoaded;
        var visualiserInstalled = ViewModel.VisualiserExtensionLoaded;

        EqualiserSection.Visibility = eqInstalled ? Visibility.Visible : Visibility.Collapsed;
        FeedbackButton.Visibility = GitHubFeedback.Available ? Visibility.Visible : Visibility.Collapsed;
        VisualiserSegment.IsEnabled = visualiserInstalled;
        VisualisationCombo.IsEnabled = visualiserInstalled;
        VisualiserModeToggle.IsEnabled = visualiserInstalled;
        LyricsSegment.IsEnabled = lyricsInstalled;
        AmmSegment.IsEnabled = ammInstalled;

        // Hide a segment's page if its extension is gone while it was showing.
        if (!visualiserInstalled && VisualiserPage.Visibility == Visibility.Visible) segmentedControl.SelectedIndex = 0;
        if (!lyricsInstalled && LyricsPage.Visibility == Visibility.Visible) segmentedControl.SelectedIndex = 0;
        if (!ammInstalled && AmmPage.Visibility == Visibility.Visible) segmentedControl.SelectedIndex = 0;
    }
}
