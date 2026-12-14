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
    private readonly SettingsExtensionsPage extensionsPage;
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
        extensionsPage = new SettingsExtensionsPage { ViewModel = new ExtensionsSettingsViewModel(catalog) };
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
        var extensionsLabel = Strings.Get("Settings_Segment_Extensions.Content");
        ToolTipService.SetToolTip(ExtensionsSegment, extensionsLabel);
        AutomationProperties.SetName(ExtensionsSegment, extensionsLabel);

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
        extensionsPage.Refresh();
    }

    private void OnSettingsNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem { Tag: string tag } && int.TryParse(tag, out var index))
            ShowPage(index);
    }


    // Index order matches the menu items: 0 Library, 1 Playback, 2 Personalise, 4 Extensions.
    // Opens the Library segment with the library locations expander expanded, so folders can be added there.
    public void ShowLibraryLocations()
    {
        SelectSegment(0);
        ShowPage(0);
        libraryPage.ExpandLibraryLocations();
    }

    private void SelectSegment(int index)
    {
        var item = index switch
        {
            0 => LibrarySegment,
            1 => PlaybackSegment,
            4 => ExtensionsSegment,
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
            4 => RefreshAndReturn(extensionsPage),
            _ => null,
        };
    }

    private static SettingsExtensionsPage RefreshAndReturn(SettingsExtensionsPage page)
    {
        page.Refresh();
        return page;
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
        new("Settings_Theme.Header", 2, v => v.personalisePage.ThemeCard.ThemeCombo),
        new("Settings_NoticePosition.Header", 2, v => v.personalisePage.NoticePositionCard.PositionCombo),
        new("Settings_Backdrop.Header", 2, v => v.personalisePage.BackdropCombo),
        new("Settings_SectionVisualiser.Header", 2, v => v.personalisePage.VisualiserSection),
        new("Settings_Subtitles.Text", 2, v => v.personalisePage.SubtitlesHeader),
        new("Settings_SubtitleFont.Header", 2, v => v.personalisePage.SubtitleFontCombo),
        new("Settings_Crossfade.Header", 1, v => v.playbackPage.CrossfadeExpander.EnabledToggle),
        new("Settings_AlwaysResume.Header", 0, v => v.libraryPage.AutoResumeCard.Toggle),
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

    private void UpdateComponentStates()
    {
        var eqEnabled = PlayerSettingsStore.Instance.IsComponentEnabled("Equaliser");
        var eqInstalled = eqEnabled && ViewModel.IsEqualiserInstalled;
        playbackPage.ApplyComponentStates(eqInstalled);
        personalisePage.ApplyComponentStates(ViewModel.VisualiserExtensionLoaded);
    }
}