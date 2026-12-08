using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.WinUI.Controls;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;

namespace Rise.App.Player;

public sealed partial class SettingsView : UserControl
{
    private readonly Action<ElementTheme> onThemeChanged;
    private readonly SettingsViewModel settings;
    private readonly ExtensionCatalogViewModel catalog;
    private readonly SettingsPlaybackPage playbackPage;
    private readonly SettingsPersonalisePage personalisePage;
    private readonly SettingsAboutPage aboutPage;

    public PlayerViewModel ViewModel { get; }

    public SettingsView(PlayerViewModel viewModel, Action<ElementTheme> onThemeChanged, bool compactSidebar = false)
    {
        ViewModel = viewModel;
        this.onThemeChanged = onThemeChanged;
        InitializeComponent();
        FeedbackButton.Visibility = ExtensionRegistry.Handles(ExtensionRegistry.FeedbackUriRequest).ToVisibility();

        settings = new SettingsViewModel(viewModel);
        catalog = new ExtensionCatalogViewModel(viewModel);
        settings.ThemeChanged += theme =>
        {
            RootGrid.RequestedTheme = theme;
            onThemeChanged(theme);
        };
        playbackPage = new SettingsPlaybackPage { ViewModel = viewModel, Settings = settings };
        personalisePage = new SettingsPersonalisePage { ViewModel = viewModel, Settings = settings };
        aboutPage = new SettingsAboutPage();

        var segmentLabels = new (SegmentedItem Segment, string Label)[]
        {
            (LibrarySegment, Strings.Get("Settings_Segment_Library.Content")),
            (PlaybackSegment, Strings.Get("Settings_Segment_Playback.Content")),
            (PersonaliseSegment, Strings.Get("Settings_Segment_Personalise.Content")),
            (AboutSegment, Strings.Get("Settings_Segment_About.Content")),
        };
        foreach (var (segment, label) in segmentLabels)
        {
            segment.Content = label;
            ToolTipService.SetToolTip(segment, label);
            AutomationProperties.SetName(segment, label);
        }

        if (compactSidebar)
        {
            // The sidebar shows only the playback controls; the full page keeps every section.
            SettingsTitle.Visibility = Visibility.Collapsed;
        }

        ViewModel.ExtensionsReloaded += OnExtensionsReloaded;
        Unloaded += (_, _) => ViewModel.ExtensionsReloaded -= OnExtensionsReloaded;

        RootGrid.RequestedTheme = settings.Theme;
        playbackPage.SetInitializing(true);
        personalisePage.SetInitializing(true);
        try
        {
            SyncAllFromState();
        }
        finally
        {
            playbackPage.SetInitializing(false);
            personalisePage.SetInitializing(false);
        }
        UpdateComponentStates();
        ShowPage(segmentedControl.SelectedIndex < 0 ? 1 : segmentedControl.SelectedIndex);
    }

    private void SyncAllFromState()
    {
        playbackPage.SyncFromState();
        personalisePage.SyncFromState();
    }

    private void RefreshExtensionList()
    {
        UpdateComponentStates();
        personalisePage.RefreshLyricsExtensionState();
    }

    private void OnExtensionsReloaded() => RefreshExtensionList();

    private void OnSegmentChanged(object sender, SelectionChangedEventArgs args) =>
        ShowPage(segmentedControl.SelectedIndex);


    // Index order matches the segmented items: 0 Library (disabled), 1 Playback, 2 Personalise, 3 About.
    private void ShowPage(int index)
    {
        // SelectionChanged can fire during InitializeComponent, before the page fields are assigned.
        if (SettingsFrame is null || playbackPage is null || personalisePage is null || aboutPage is null) return;

        SettingsFrame.Content = index switch
        {
            1 => playbackPage,
            2 => personalisePage,
            3 => aboutPage,
            _ => null,
        };
    }

    private void OnFeedbackClick(object sender, RoutedEventArgs e)
        => _ = ExtensionRegistry.OpenLinkAsync(ExtensionRegistry.FeedbackUriRequest);

    // Builds the install menu anchored to the Manage Extensions dialog button.
    private async void OnInstallExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;
        var flyout = await ExtensionDialogs.BuildInstallFlyoutAsync(catalog, OnCatalogItemClick, OnImportLocalClick);
        flyout.ShowAt(anchor);
    }

    private async void OnCatalogItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: CatalogEntry entry }) return;
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, entry.Name, entry.Version)) return;
        await catalog.InstallFromCatalogAsync(entry);
        RefreshExtensionList();
    }

    private async void OnImportLocalClick(object sender, RoutedEventArgs e)
    {
        var path = await ExtensionStore.PickPackageAsync(App.CurrentWindowHandle);
        if (path == null) return;
        var manifest = catalog.ReadLocalPackage(path);
        if (manifest == null) return;
        if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, manifest.Name, manifest.Version)) return;

        catalog.InstallLocalExtension(path);
        RefreshExtensionList();
    }

    // Lists installed extensions in a flyout anchored to the Manage Extensions button, each with its own Remove action and an Install entry point.
    private void OnManageExtensionsClick(object sender, RoutedEventArgs e)
    {
        var content = new StackPanel { Spacing = 8, MinWidth = 320 };
        var installButton = new Button
        {
            Content = Strings.Get("Settings_InstallExtensionCommand.Label"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var list = new StackPanel { Spacing = 8 };
        installButton.Click += OnInstallExtensionClick;
        content.Children.Add(new TextBlock
        {
            Text = Strings.Get("Settings_ManageExtensions.Title"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        content.Children.Add(installButton);
        content.Children.Add(list);
        RebuildManageList(list);

        var flyout = new Flyout { Content = content, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.ShowAt(sender as FrameworkElement);
    }

    private void RebuildManageList(StackPanel list)
    {
        list.Children.Clear();
        var installed = ExtensionStore.ListInstalled().ToList();
        if (installed.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = Strings.Get("Settings_NoExtensions.Text"), TextWrapping = TextWrapping.Wrap });
            return;
        }

        foreach (var manifest in installed)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var glyph = ExtensionManifest.ToGlyph(manifest.Glyph);
            if (glyph is not null)
            {
                var icon = new FontIcon { Glyph = glyph };
                Grid.SetColumn(icon, 0);
                row.Children.Add(icon);
            }
            var name = new TextBlock
            {
                Text = $"{manifest.Name} {manifest.Version}",
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var remove = new Button { Content = Strings.Get("Settings_RemoveExtension.Content"), Tag = manifest.Id };
            remove.Click += async (_, _) =>
            {
                if (await ExtensionDialogs.ConfirmRemoveAsync(XamlRoot, catalog, manifest.Id))
                {
                    RefreshExtensionList();
                    RebuildManageList(list);
                }
            };
            Grid.SetColumn(remove, 2);
            row.Children.Add(remove);
            list.Children.Add(row);
        }
    }

    private void OnLanguageMenuClick(object sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        foreach (var (tag, key) in new[]
        {
            ("en-GB", "Settings_Language_EnGB.Content"),
            ("en-US", "Settings_Language_EnUS.Content"),
            ("es-ES", "Settings_Language_EsES.Content"),
        })
        {
            var item = new ToggleMenuFlyoutItem { Text = Strings.Get(key), Tag = tag, IsChecked = tag == settings.Language };
            item.Click += (s, _) =>
            {
                if (s is ToggleMenuFlyoutItem { Tag: string selected })
                    settings.SetLanguage(selected, Strings.Get(key));
            };
            flyout.Items.Add(item);
        }
        flyout.ShowAt(sender as FrameworkElement);
    }

    private async void OnResetSettingsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            settings.ResetAppearance();

            await ViewModel.ChangeVisualisationCommand.ExecuteAsync(AudioVisualisation.AlbumArt.ToString());
            ViewModel.VisualiserMode = false;
            personalisePage.ResetFromDefaults();
            if (!ViewModel.IsPitchPreserved)
                ViewModel.TogglePreservePitchCommand.Execute(null);
            ViewModel.SelectSoundProfileCommand.Execute(SoundProfile.Flat.ToString());

            SyncAllFromState();
        }
        catch (Exception ex)
        {
            ViewModel.Error = ex.Message;
        }
    }

    internal async Task RunSettingsSelfTestAsync(Action<string> log)
    {
        void Check(string name, bool ok, string detail = "")
        {
            var suffix = string.IsNullOrEmpty(detail) ? "" : $" ({detail})";
            log($"{(ok ? "PASS" : "FAIL")}: Setting '{name}'{suffix}");
        }

        await Task.Delay(150);

        var origTheme = PlayerSettings.LoadTheme();
        var origBackdrop = PlayerSettings.LoadNowPlayingBackdrop();
        var origVis = ViewModel.Visualisation;
        var origVisMode = ViewModel.VisualiserMode;
        var origColourSource = PlayerSettings.LoadVisualiserColourSource();
        var origPitch = ViewModel.IsPitchPreserved;
        var origSound = ViewModel.SoundProfile;
        var origAdv = PlayerSettings.LoadAdvancedMode();
        var origAmm = PlayerSettings.LoadAmmContextMenu();

        var p = personalisePage;
        var pb = playbackPage;
        ShowPage(2);
        try
        {
            ComboBoxTagHelper.SelectByTag(p.ThemeCombo, "Light");
            await Task.Delay(50);
            Check("AppTheme=Light", PlayerSettings.LoadTheme() == ElementTheme.Light && RootGrid.RequestedTheme == ElementTheme.Light);

            ComboBoxTagHelper.SelectByTag(p.BackdropCombo, "Mica");
            await Task.Delay(50);
            Check("NowPlayingBackdrop=Mica", PlayerSettings.LoadNowPlayingBackdrop() == "Mica");
            ComboBoxTagHelper.SelectByTag(p.BackdropCombo, "Tabbed");
            await Task.Delay(50);
            Check("NowPlayingBackdrop=Tabbed", PlayerSettings.LoadNowPlayingBackdrop() == "Tabbed");

            ComboBoxTagHelper.SelectByTag(p.VisualisationCombo, "Bars");
            await Task.Delay(650);
            Check("AudioVisualisation=Bars", ViewModel.Visualisation == AudioVisualisation.Bars);

            p.VisualiserModeToggle.IsOn = !origVisMode;
            await Task.Delay(50);
            Check("VisualiserMode", ViewModel.VisualiserMode == !origVisMode);

            ComboBoxTagHelper.SelectByTag(p.VisualiserColourSourceCombo, "Custom");
            await Task.Delay(50);
            Check("VisualiserColourSource=Custom", PlayerSettings.LoadVisualiserColourSource() == "Custom" && p.CustomColoursCard.Visibility == Visibility.Visible);
            ComboBoxTagHelper.SelectByTag(p.VisualiserColourSourceCombo, origColourSource);
            await Task.Delay(50);
            Check("VisualiserColourSource restored", PlayerSettings.LoadVisualiserColourSource() == origColourSource);

            pb.PreservePitchToggle.IsOn = !origPitch;
            await Task.Delay(50);
            Check("PreservePitch", ViewModel.IsPitchPreserved == !origPitch);

            if (ViewModel.IsEqualiserInstalled)
            {
                ComboBoxTagHelper.SelectByTag(pb.SoundProfileCombo, "BassBoost");
                await Task.Delay(50);
                Check("SoundProfile=BassBoost", ViewModel.SoundProfile == SoundProfile.BassBoost);
            }

            p.AdvancedModeToggle.IsOn = !origAdv;
            await Task.Delay(50);
            Check("AdvancedMode", PlayerSettings.LoadAdvancedMode() == !origAdv);

            if (ShellContextMenuRegistrar.IsAmmInstalled())
            {
                p.AmmShowMenuToggle.IsOn = false;
                await Task.Delay(50);
                Check("AmmContextMenuDisabled", !PlayerSettings.LoadAmmContextMenu().ShowMenu && !p.AmmShowPropertiesToggle.IsEnabled && !p.AmmShowConvertToggle.IsEnabled);
                p.AmmShowMenuToggle.IsOn = origAmm.ShowMenu;
                p.AmmShowPropertiesToggle.IsOn = origAmm.ShowProperties;
                p.AmmShowConvertToggle.IsOn = origAmm.ShowConvert;
            }

            OnResetSettingsClick(this, new RoutedEventArgs());
            await Task.Delay(450);
            Check("ResetSettings",
                PlayerSettings.LoadTheme() == ElementTheme.Default &&
                ViewModel.Visualisation == AudioVisualisation.AlbumArt &&
                !ViewModel.VisualiserMode &&
                PlayerSettings.LoadVisualiserColourSource() == "BuiltIn" &&
                PlayerSettings.LoadNowPlayingBackdrop() == "Acrylic" &&
                !PlayerSettings.LoadAdvancedMode() &&
                ViewModel.IsPitchPreserved);
        }
        finally
        {
            settings.Theme = origTheme;
            await ViewModel.ChangeVisualisationCommand.ExecuteAsync(origVis.ToString());
            ViewModel.VisualiserMode = origVisMode;
            settings.VisualiserColourSource = origColourSource;
            settings.Backdrop = origBackdrop;
            settings.AdvancedMode = origAdv;
            if (ViewModel.IsPitchPreserved != origPitch)
                ViewModel.TogglePreservePitchCommand.Execute(null);
            ViewModel.SelectSoundProfileCommand.Execute(origSound.ToString());
        }
    }

    private void UpdateComponentStates()
    {
        var eqEnabled = PlayerSettings.IsComponentEnabled("Equaliser");
        var eqInstalled = eqEnabled && ViewModel.IsEqualiserInstalled;
        playbackPage.ApplyComponentStates(eqInstalled);
        personalisePage.ApplyComponentStates(ViewModel.VisualiserExtensionLoaded);
        FeedbackButton.Visibility = ExtensionRegistry.Handles(ExtensionRegistry.FeedbackUriRequest).ToVisibility();
    }
}