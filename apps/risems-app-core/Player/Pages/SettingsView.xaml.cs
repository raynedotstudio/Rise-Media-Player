using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Rise.App.Player.Extensions;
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
        InitializeComponent();

        if (compactSidebar)
        {
            // The sidebar shows only the sections that matter while playing; the full page keeps all of them.
            SettingsTitle.Visibility = Visibility.Collapsed;
            AppearanceSection.Visibility = Visibility.Collapsed;
            AmmSection.Visibility = Visibility.Collapsed;
            ExtensionsSection.Visibility = Visibility.Collapsed;
            AboutSection.Visibility = Visibility.Collapsed;
            ResetSection.Visibility = Visibility.Collapsed;
        }

        UpdateComponentStates();
        RefreshExtensionList();

        RootGrid.RequestedTheme = PlayerSettings.LoadTheme();
        SyncControlsFromState();
    }

    private void RefreshExtensionList()
    {
        InstalledExtensionsList.ItemsSource = ExtensionStore.ListInstalled()
            .Select(m => new InstalledExtensionItem(m.Id, m.Name, m.Version))
            .ToList();
    }

    private async void OnInstallExtensionClick(object sender, RoutedEventArgs e)
    {
        var owner = App.CurrentWindowHandle;
        await ViewModel.InstallExtensionAsync(owner);
        RefreshExtensionList();
    }

    private void OnRemoveExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var name = ExtensionStore.ListInstalled().FirstOrDefault(m => m.Id == id)?.Name ?? id;
        ViewModel.RemoveExtension(id, name);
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
        }
        finally
        {
            initializing = false;
        }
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
        LanguageRestartNote.Visibility = Visibility.Visible;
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

    private async void OnOpenDefaultAppsClick(object sender, RoutedEventArgs e)
    {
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
            ClassicVisualiser.UseAlbumArtColors = false;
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
            Check("VisualiserMode", ViewModel.VisualiserMode == !origVisMode && ClassicVisualiser.TransparentBackground == origVisMode);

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
            ClassicVisualiser.UseAlbumArtColors = origArtColors;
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

        EqualiserSection.Visibility = eqInstalled ? Visibility.Visible : Visibility.Collapsed;
        AmmSection.Visibility = ammInstalled ? Visibility.Visible : Visibility.Collapsed;
    }
}
