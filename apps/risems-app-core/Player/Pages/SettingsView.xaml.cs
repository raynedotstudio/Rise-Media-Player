using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Runtime.InteropServices;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class SettingsView : UserControl
{
    private readonly Action<ElementTheme> onThemeChanged;
    private bool initializing;

    public PlayerViewModel ViewModel { get; }

    public SettingsView(PlayerViewModel viewModel, Action<ElementTheme> onThemeChanged)
    {
        ViewModel = viewModel;
        this.onThemeChanged = onThemeChanged;
        InitializeComponent();

        UpdateComponentStates();

        RootGrid.RequestedTheme = PlayerSettings.LoadTheme();
        SyncControlsFromState();
    }

    private void SyncControlsFromState()
    {
        initializing = true;
        try
        {
            SelectByTag(ThemeCombo, PlayerSettings.LoadTheme().ToString());
            SelectByTag(LayoutCombo, ViewModel.LayoutMode.ToString());
            SelectByTag(BackdropCombo, PlayerSettings.LoadNowPlayingBackdrop());
            SelectByTag(VisualisationCombo, ViewModel.Visualisation.ToString());
            VisualiserModeToggle.IsOn = ViewModel.VisualiserMode;
            UseAlbumArtColorsToggle.IsOn = PlayerSettings.LoadUseAlbumArtVisualiserColors();
            PreservePitchToggle.IsOn = ViewModel.IsPitchPreserved;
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

    private void OnUseAlbumArtColorsToggled(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        bool on = UseAlbumArtColorsToggle.IsOn;
        PlayerSettings.SaveUseAlbumArtVisualiserColors(on);
        ClassicVisualiser.UseAlbumArtColors = on;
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

            UseAlbumArtColorsToggle.IsOn = !origArtColors;
            await System.Threading.Tasks.Task.Delay(50);
            Check("UseAlbumArtColors", PlayerSettings.LoadUseAlbumArtVisualiserColors() == !origArtColors && ClassicVisualiser.UseAlbumArtColors == !origArtColors);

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
            PlayerSettings.SaveUseAlbumArtVisualiserColors(origArtColors);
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
        var ammEnabled = PlayerSettings.IsComponentEnabled("Amm");
        var ammInstalled = ShellContextMenuRegistrar.IsAmmInstalled();

        EqualiserComponentStatus.Text = !eqEnabled ? "Removed" : (eqInstalled ? "Installed" : "Not installed");
        AmmComponentStatus.Text = !ammEnabled ? "Removed" : (ammInstalled ? "Installed" : "Not installed");

        EqualiserComponentToggleButton.Content = eqEnabled ? "Remove" : "Install";
        AmmComponentToggleButton.Content = ammEnabled ? "Remove" : "Install";

        EqualiserSection.Visibility = eqInstalled ? Visibility.Visible : Visibility.Collapsed;
        AmmSection.Visibility = ammEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnToggleComponentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        var nextEnabled = !PlayerSettings.IsComponentEnabled(key);
        PlayerSettings.SetComponentEnabled(key, nextEnabled);

        if (key == "Equaliser")
        {
            ViewModel.IsEqualiserInstalled = nextEnabled && await EqualiserBridge.IsInstalledAsync();
        }
        else if (key == "Amm")
        {
            ShellContextMenuRegistrar.Register();
        }

        UpdateComponentStates();
        SyncControlsFromState();
    }
}
