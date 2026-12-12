using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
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
    private readonly IPlayerSettings preferences = PlayerSettingsStore.Instance;
    private readonly SettingsViewModel settings;
    private readonly ExtensionCatalogViewModel catalog;
    private readonly SettingsPlaybackPage playbackPage;
    private readonly SettingsPersonalisePage personalisePage;
    private readonly SettingsLibraryPage libraryPage;
    private readonly SettingsAboutPage aboutPage;

    public PlayerViewModel ViewModel { get; }

    public SettingsView(PlayerViewModel viewModel, Action<ElementTheme> onThemeChanged, bool compactSidebar = false)
    {
        ViewModel = viewModel;
        this.onThemeChanged = onThemeChanged;
        InitializeComponent();

        settings = new SettingsViewModel(viewModel, preferences);
        catalog = new ExtensionCatalogViewModel(viewModel);
        settings.ThemeChanged += theme =>
        {
            RootGrid.RequestedTheme = theme;
            onThemeChanged(theme);
        };
        playbackPage = new SettingsPlaybackPage { ViewModel = viewModel, Settings = settings, Preferences = preferences };
        personalisePage = new SettingsPersonalisePage { ViewModel = viewModel, Settings = settings, Preferences = preferences };
        personalisePage.ThemeChanged += theme =>
        {
            RootGrid.RequestedTheme = theme;
            onThemeChanged(theme);
        };
        personalisePage.SubtitleOptionsRequested += () => ShowSubtitleOptions(1, () => playbackPage.ScrollToSubtitles());
        playbackPage.SubtitleOptionsRequested += () => ShowSubtitleOptions(2, () => personalisePage.ScrollToSubtitles());
        libraryPage = new SettingsLibraryPage { ViewModel = viewModel, Settings = settings, Preferences = preferences };
        aboutPage = new SettingsAboutPage();

        var segmentLabels = new (NavigationViewItem Segment, string Label)[]
        {
            (LibrarySegment, Strings.Get("Settings_Segment_Library.Content")),
            (PlaybackSegment, Strings.Get("Settings_Segment_Playback.Content")),
            (PersonaliseSegment, Strings.Get("Settings_Segment_Personalise.Content")),
        };
        foreach (var (segment, label) in segmentLabels)
        {
            segment.Content = label;
            ToolTipService.SetToolTip(segment, label);
            AutomationProperties.SetName(segment, label);
        }

        ViewModel.ExtensionsReloaded += OnExtensionsReloaded;
        Unloaded += (_, _) => ViewModel.ExtensionsReloaded -= OnExtensionsReloaded;

        RootGrid.RequestedTheme = settings.Theme;
        playbackPage.SetInitializing(true);
        personalisePage.SetInitializing(true);
        libraryPage.SetInitializing(true);
        try
        {
            SyncAllFromState();
        }
        finally
        {
            playbackPage.SetInitializing(false);
            personalisePage.SetInitializing(false);
            libraryPage.SetInitializing(false);
        }
        ToolTipService.SetToolTip(AboutSegment, Strings.Get("Settings_AboutCommand.Label"));
        AutomationProperties.SetName(AboutSegment, Strings.Get("Settings_AboutCommand.Label"));
        UpdateComponentStates();
        SettingsNavView.SelectedItem = PlaybackSegment;
        ShowPage(1);
    }

    private void SyncAllFromState()
    {
        playbackPage.SyncFromState();
        personalisePage.SyncFromState();
        libraryPage.SyncFromState();
    }

    private void RefreshExtensionList()
    {
        UpdateComponentStates();
        playbackPage.RefreshLyricsExtensionState();
    }

    private void OnExtensionsReloaded()
    {
        RefreshExtensionList();
        libraryPage.SyncFromState();
    }

    private void OnSettingsNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem { Tag: string tag } && int.TryParse(tag, out var index))
            ShowPage(index);
    }


    // Index order matches the menu items: 0 Library, 1 Playback, 2 Personalise.
    private void SelectSegment(int index)
    {
        var item = index switch
        {
            0 => LibrarySegment,
            1 => PlaybackSegment,
            _ => PersonaliseSegment,
        };
        if (!ReferenceEquals(SettingsNavView.SelectedItem, item))
            SettingsNavView.SelectedItem = item;
    }

    // Index order matches the menu items: 0 Library, 1 Playback, 2 Personalise.
    private void ShowPage(int index)
    {
        // SelectionChanged can fire during InitializeComponent, before the page fields are assigned.
        if (SettingsFrame is null || libraryPage is null || playbackPage is null || personalisePage is null || aboutPage is null) return;

        SettingsFrame.Content = index switch
        {
            0 => libraryPage,
            1 => playbackPage,
            2 => personalisePage,
            3 => aboutPage,
            _ => null,
        };
    }

    // Switches to the target segment and scrolls its subtitle section into view.
    private void ShowSubtitleOptions(int segment, Action scroll)
    {
        SelectSegment(segment);
        scroll();
    }

    // A searchable setting: its localised label, the segment it lives on, and how to scroll to it.
    private sealed record SettingTarget(string LabelKey, int Segment, Func<SettingsView, FrameworkElement> Element)
    {
        public string Label => Strings.Get(LabelKey);
    }

    private static readonly SettingTarget[] searchTargets =
    {
        new("Settings_Theme.Header", 2, v => v.personalisePage.ThemeCombo),
        new("Settings_NoticePosition.Header", 2, v => v.personalisePage.NoticePositionCombo),
        new("Settings_Backdrop.Header", 2, v => v.personalisePage.BackdropCombo),
        new("Settings_SectionVisualiser.Header", 2, v => v.personalisePage.VisualiserSection),
        new("Settings_Subtitles.Text", 2, v => v.personalisePage.SubtitlesHeader),
        new("Settings_SubtitleFont.Header", 2, v => v.personalisePage.SubtitleFontCombo),
        new("Settings_Crossfade.Header", 1, v => v.playbackPage.CrossfadeToggle),
        new("Settings_AlwaysResume.Header", 0, v => v.libraryPage.AutoResumeToggle),
        new("Settings_ShowRecentMedia.Header", 0, v => v.libraryPage.ShowRecentToggle),
        new("Settings_PlaybackPositionHistory.Header", 0, v => v.libraryPage.PositionHistoryToggle),
        new("Settings_VolumeBoost.Header", 1, v => v.playbackPage.VolumeBoostSlider),
        new("Settings_AutoResize.Header", 1, v => v.playbackPage.AutoResizeCombo),
        new("Settings_AudioDevice.Header", 1, v => v.playbackPage.AudioDeviceCombo),
        new("Settings_EmbedExternalSubtitles.Header", 1, v => v.playbackPage.EmbedExternalSubtitlesToggle),
        new("Settings_LyricsInternet.Header", 1, v => v.playbackPage.LyricsInternetToggle),
        new("Settings_StreamQuality.Header", 1, v => v.playbackPage.StreamQualityCombo),
        new("Settings_SoundProfile.Header", 1, v => v.playbackPage.SoundProfileCombo),
    };

    private void OnSettingsSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var query = sender.Text?.Trim() ?? string.Empty;
        sender.ItemsSource = query.Length == 0
            ? null
            : searchTargets.Where(t => t.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void OnSettingsSearchSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is not SettingTarget target) return;
        sender.Text = string.Empty;
        GoToSetting(target);
    }

    private void OnSettingsSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var query = args.QueryText?.Trim() ?? string.Empty;
        var match = searchTargets.FirstOrDefault(t => t.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        if (match is null) return;
        sender.Text = string.Empty;
        GoToSetting(match);
    }

    // Switches to the setting's segment, then brings its element into view.
    private void GoToSetting(SettingTarget target)
    {
        // Keep the segment and the shown page in step; ShowPage is the single source of truth for which page is visible.
        SelectSegment(target.Segment);
        ShowPage(target.Segment);
        var element = target.Element(this);
        DispatcherQueue.TryEnqueue(() => element.StartBringIntoView());
    }
    // About is reached only from the overflow menu, so it is not a segment.
    private void OnAboutClick(object sender, RoutedEventArgs e)
    {
        if (SettingsFrame is null || aboutPage is null) return;
        SettingsFrame.Content = aboutPage;
    }

    private void OnFeedbackClick(object sender, RoutedEventArgs e)
        => _ = ExtensionRegistry.OpenLinkAsync(ExtensionRegistry.FeedbackUriRequest);

    // Builds the install menu anchored to the Manage Extensions dialog button.
    private void OnInstallExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;
        catalog.Run(async () =>
        {
            var flyout = await ExtensionDialogs.BuildInstallFlyoutAsync(catalog, OnCatalogItemClick, OnImportLocalClick);
            flyout.ShowAt(anchor);
        });
    }

    private void OnCatalogItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: CatalogEntry entry }) return;
        catalog.Run(async () =>
        {
            if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, entry.Name, entry.Version)) return;
            await catalog.InstallFromCatalogAsync(entry);
            RefreshExtensionList();
        });
    }

    private void OnImportLocalClick(object sender, RoutedEventArgs e)
    {
        catalog.Run(async () =>
        {
            var path = await ExtensionStore.PickPackageAsync(App.CurrentWindowHandle);
            if (path == null) return;
            var manifest = catalog.ReadLocalPackage(path);
            if (manifest == null) return;
            if (!await ExtensionDialogs.ConfirmInstallAsync(XamlRoot, manifest.Name, manifest.Version)) return;

            catalog.InstallLocalExtension(path);
            RefreshExtensionList();
        });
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
            remove.Click += (_, _) => catalog.Run(async () =>
            {
                if (await ExtensionDialogs.ConfirmRemoveAsync(XamlRoot, catalog, manifest.Id))
                {
                    RefreshExtensionList();
                    RebuildManageList(list);
                }
            });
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

    private void OnResetSettingsClick(object sender, RoutedEventArgs e) =>
        _ = ErrorDialog.Guard(XamlRoot, ConfirmResetAsync);

    private async Task ConfirmResetAsync()
    {
        var confirm = new ContentDialog
        {
            Title = Strings.Get("Settings_ResetConfirm.Title"),
            Content = Strings.Get("Settings_ResetConfirm.Content"),
            PrimaryButtonText = Strings.Get("Settings_ResetConfirm.PrimaryButtonText"),
            CloseButtonText = Strings.Get("Settings_ResetConfirm.CloseButtonText"),
            DefaultButton = ContentDialogButton.Close,
            Background = (Brush)Application.Current.Resources["AcrylicBackgroundFillColorDefaultBrush"],
            XamlRoot = XamlRoot
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
            return;

        ViewModel.Run(ResetAsync);
    }

    private async Task ResetAsync()
    {
        settings.ResetAppearance();

        await ViewModel.ChangeVisualisationCommand.ExecuteAsync(AudioVisualisation.AlbumArt.ToString());
        ViewModel.VisualiserMode = false;
        playbackPage.ResetFromDefaults();
        if (!ViewModel.IsPitchPreserved)
            ViewModel.TogglePreservePitchCommand.Execute(null);
        ViewModel.SelectSoundProfileCommand.Execute(SoundProfile.Flat.ToString());

        SyncAllFromState();
    }

    internal async Task RunSettingsSelfTestAsync(Action<string> log)
    {
        void Check(string name, bool ok, string detail = "")
        {
            var suffix = string.IsNullOrEmpty(detail) ? "" : $" ({detail})";
            log($"{(ok ? "PASS" : "FAIL")}: Setting '{name}'{suffix}");
        }

        await Task.Delay(150);

        var origTheme = preferences.Theme;
        var origBackdrop = preferences.NowPlayingBackdrop;
        var origVis = ViewModel.Visualisation;
        var origVisMode = ViewModel.VisualiserMode;
        var origColourSource = preferences.VisualiserColourSource;
        var origPitch = ViewModel.IsPitchPreserved;
        var origSound = ViewModel.SoundProfile;
        var origAmm = preferences.AmmContextMenu;

        var p = personalisePage;
        var pb = playbackPage;
        ShowPage(2);
        try
        {
            ComboBoxTagHelper.SelectByTag(p.ThemeCombo, "Light");
            await Task.Delay(50);
            Check("AppTheme=Light", preferences.Theme == ElementTheme.Light && RootGrid.RequestedTheme == ElementTheme.Light);

            ComboBoxTagHelper.SelectByTag(p.BackdropCombo, "Mica");
            await Task.Delay(50);
            Check("NowPlayingBackdrop=Mica", preferences.NowPlayingBackdrop == "Mica");
            ComboBoxTagHelper.SelectByTag(p.BackdropCombo, "Tabbed");
            await Task.Delay(50);
            Check("NowPlayingBackdrop=Tabbed", preferences.NowPlayingBackdrop == "Tabbed");

            ComboBoxTagHelper.SelectByTag(p.VisualisationCombo, "Bars");
            await Task.Delay(650);
            Check("AudioVisualisation=Bars", ViewModel.Visualisation == AudioVisualisation.Bars);

            p.VisualiserModeToggle.IsOn = !origVisMode;
            await Task.Delay(50);
            Check("VisualiserMode", ViewModel.VisualiserMode == !origVisMode);

            ComboBoxTagHelper.SelectByTag(p.VisualiserColourSourceCombo, "Custom");
            await Task.Delay(50);
            Check("VisualiserColourSource=Custom", preferences.VisualiserColourSource == "Custom" && p.CustomColoursCard.Visibility == Visibility.Visible);
            ComboBoxTagHelper.SelectByTag(p.VisualiserColourSourceCombo, origColourSource);
            await Task.Delay(50);
            Check("VisualiserColourSource restored", preferences.VisualiserColourSource == origColourSource);

            if (ViewModel.IsEqualiserInstalled)
            {
                ComboBoxTagHelper.SelectByTag(pb.SoundProfileCombo, "BassBoost");
                await Task.Delay(50);
                Check("SoundProfile=BassBoost", ViewModel.SoundProfile == SoundProfile.BassBoost);
            }

            if (ShellContextMenuRegistrar.IsAmmInstalled())
            {
                ShowPage(0);
                var lib = libraryPage;
                lib.AmmShowMenuToggle.IsOn = false;
                await Task.Delay(50);
                Check("AmmContextMenuDisabled", !preferences.AmmContextMenu.ShowMenu && !lib.AmmShowPropertiesToggle.IsEnabled && !lib.AmmShowConvertToggle.IsEnabled);
                lib.AmmShowMenuToggle.IsOn = origAmm.ShowMenu;
                lib.AmmShowPropertiesToggle.IsOn = origAmm.ShowProperties;
                lib.AmmShowConvertToggle.IsOn = origAmm.ShowConvert;
            }

            OnResetSettingsClick(this, new RoutedEventArgs());
            await Task.Delay(450);
            Check("ResetSettings",
                preferences.Theme == ElementTheme.Default &&
                ViewModel.Visualisation == AudioVisualisation.AlbumArt &&
                !ViewModel.VisualiserMode &&
                preferences.VisualiserColourSource == "BuiltIn" &&
                preferences.NowPlayingBackdrop == "Acrylic" &&
                ViewModel.IsPitchPreserved);
        }
        finally
        {
            settings.Theme = origTheme;
            await ViewModel.ChangeVisualisationCommand.ExecuteAsync(origVis.ToString());
            ViewModel.VisualiserMode = origVisMode;
            settings.VisualiserColourSource = origColourSource;
            settings.Backdrop = origBackdrop;
            if (ViewModel.IsPitchPreserved != origPitch)
                ViewModel.TogglePreservePitchCommand.Execute(null);
            ViewModel.SelectSoundProfileCommand.Execute(origSound.ToString());
        }
    }

    private void UpdateComponentStates()
    {
        var eqEnabled = PlayerSettingsStore.Instance.IsComponentEnabled("Equaliser");
        var eqInstalled = eqEnabled && ViewModel.IsEqualiserInstalled;
        playbackPage.ApplyComponentStates(eqInstalled);
        personalisePage.ApplyComponentStates(ViewModel.VisualiserExtensionLoaded);
    }
}