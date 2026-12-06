using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// One composition path supplies both menu surfaces; only presentation differs.
internal sealed class PlayerMenus : IDisposable
{
    private readonly PlayerViewModel model;
    private readonly List<Action> updates = new();
    private readonly List<FlyoutBase> flyouts = new();
    private TransportControl visibleControls;
    private readonly Dictionary<MenuFlyoutItemBase, TransportControl> barControls = new();
    internal IReadOnlyList<FlyoutBase> Flyouts => flyouts;
    internal MenuFlyout Options { get; } = new();
    internal MenuFlyout Context { get; } = new();
    internal MenuFlyout Aspect { get; } = new();
    internal MenuFlyout Tracks { get; } = new();
    internal Flyout Subtitles { get; } = new();
    private StackPanel? subtitleList;

    private readonly IntPtr owner;

    internal PlayerMenus(PlayerViewModel model, IntPtr owner)
    {
        this.model = model;
        this.owner = owner;
        flyouts.AddRange(new FlyoutBase[] { Options, Context, Aspect, Tracks, Subtitles });
        BuildSubtitleFlyout();
        AddTracks(Tracks.Items);
        Compose(Options.Items, context: false);
        Compose(Context.Items, context: true);
        AddAspectItems(Aspect.Items);
        model.PropertyChanged += OnChanged;
        Options.Opening += (_, _) => { model.RefreshDiscAvailability(); _ = model.RefreshEqualiserStatusAsync(); Refresh(); };
        Context.Opening += (_, _) => { model.RefreshDiscAvailability(); _ = model.RefreshEqualiserStatusAsync(); Refresh(); };
        Refresh();
    }

    internal void SetVisibleControls(TransportControl controls)
    {
        if (visibleControls == controls) return;
        visibleControls = controls;
        Refresh();
    }

    internal void Hide()
    {
        foreach (var flyout in flyouts) flyout.Hide();
    }

    private void Compose(IList<MenuFlyoutItemBase> items, bool context)
    {
        // Open >
        var openSub = Submenu(items, Strings.Get("Menu_Open.Text"), "\uE8E5", () => model.CanOpenSource);
        Add(openSub.Items, Strings.Get("Menu_Open_Files.Text"), "\uE8E5", model.OpenFilesCommand, enabled: () => model.CanOpenSource, shortcut: "Ctrl+O");
        Add(openSub.Items, Strings.Get("Menu_Open_Folder.Text"), "\uE8B7", model.OpenFolderCommand, enabled: () => model.CanOpenSource);
        Add(openSub.Items, Strings.Get("Menu_Open_Url.Text"), "\uE774", model.RequestStreamCommand, enabled: () => model.CanOpenSource);
        Add(openSub.Items, Strings.Get("Menu_Open_Audio_Cd.Text"), "\uE958", model.OpenAudioCdCommand,
            enabled: () => model.CanOpenSource, visible: () => model.HasAudioCd);
        Add(openSub.Items, Strings.Get("Menu_Open_Dvd.Text"), "\uE958", model.OpenDvdCommand,
            enabled: () => model.CanOpenSource, visible: () => model.HasDvd);

        items.Add(new MenuFlyoutSeparator());

        // Queue, Lyrics, Playback speed >
        AddToggle(items, Strings.Get("Menu_Queue.Text"), "\uE90B", model.ToggleQueueCommand, () => model.ShowQueue,
            () => model.HasMultipleFiles, () => true, control: TransportControl.Queue, shortcut: "Ctrl+Q");
        AddToggle(items, Strings.Get("Menu_Lyrics.Text"), "\uF12E", model.ToggleLyricsCommand, () => model.ShowLyrics,
            () => model.CanShowLyrics, () => model.LyricsExtensionLoaded, control: TransportControl.Lyrics);

        var speedMenu = Submenu(items, Strings.Get("Menu_Playback_Speed.Text"), "\uEC57", () => model.CanUseAdvanced);
        foreach (var (label, value) in new[]
        {
            ("0.25x", 0.25), ("0.5x", 0.5), ("0.75x", 0.75), (Strings.Get("Menu_Speed_Normal.Text"), 1.0),
            ("1.25x", 1.25), ("1.5x", 1.5), ("2x", 2.0)
        })
        {
            var target = value;
            Radio(speedMenu.Items, label, null, model.SelectSpeedCommand, value.ToString("0.##", CultureInfo.InvariantCulture),
                () => Math.Abs(model.PlaybackSpeed - target) < 0.01);
        }
        speedMenu.Items.Add(new MenuFlyoutSeparator());
        AddToggle(speedMenu.Items, Strings.Get("Menu_Preserve_Pitch.Text"), null, model.TogglePreservePitchCommand,
            () => model.IsPitchPreserved, () => model.CanUseAdvanced, () => true);

        // Subtitles > (video only; the right-click menu surfaces it directly)
        if (context)
        {
            var subtitlesTop = Submenu(items, Strings.Get("Menu_Subtitles.Text"), "\uED1E", () => model.CanShowTracks, () => model.CanShowTracks);
            barControls[subtitlesTop] = TransportControl.Tracks;
            AddSubtitleMenu(subtitlesTop.Items);

            var aspectRatio = Submenu(items, Strings.Get("Menu_Aspect_Ratio.Text"), "\uE799", () => model.CanSetVideoFit);
            updates.Add(() => ((FontIcon)aspectRatio.Icon).Glyph = model.VideoFitGlyph);
            AddAspectItems(aspectRatio.Items);

            }

        items.Add(new MenuFlyoutSeparator());

        // Share, Cast
        Add(items, Strings.Get("Menu_Share.Text"), "\uE72D", new RelayCommand(ShareCurrentMedia), enabled: () => model.CanOpenFileLocation);
        Add(items, Strings.Get("Menu_Cast.Text"), "\uEC15", new RelayCommand(() =>
            CastFlyoutHelper.ShowCastFlyout(Options.Target ?? Context.Target, model)),
            enabled: () => model.HasMedia, shortcut: "Ctrl+K");

        items.Add(new MenuFlyoutSeparator());

        // Open file location, Properties
        Add(items, Strings.Get("Menu_Open_File_Location.Text"), "\uEC50", model.OpenFileLocationCommand, enabled: () => model.CanOpenFileLocation);
        Add(items, Strings.Get("Menu_Properties.Text"), "\uF0E3", model.TogglePropertiesCommand, enabled: () => model.HasMedia,
            visible: () => model.AmmExtensionLoaded, shortcut: "Ctrl+I");
        Add(items, Strings.Get("Feedback_Report.Text"), "\uED15", new RelayCommand(() => _ = GitHubFeedback.OpenAsync()),
            visible: () => GitHubFeedback.Available, shortcut: "Ctrl+G");

        items.Add(new MenuFlyoutSeparator());

        // Show more options >
        var moreSub = Submenu(items, Strings.Get("Menu_Show_More.Text"), "\uE712", () => true);
        Add(moreSub.Items, Strings.Get("Menu_Video_Settings.Text"), "\uE714", new RelayCommand(ShowVideoSettingsFlyout),
            enabled: () => model.CanUseAdvanced);
        moreSub.Items.Add(new MenuFlyoutSeparator());

        // Visuals >
        var visuals = Submenu(moreSub.Items, Strings.Get("Menu_Visuals.Text"), "\uEDA8", () => model.CanVisualise,
            () => model.CanVisualise && model.Properties?.IsVideo != true);
        AddToggle(visuals.Items, Strings.Get("Menu_Visualiser_Mode.Text"), null, model.ToggleVisualiserModeCommand,
            () => model.VisualiserMode, () => model.CanVisualise, () => true);
        visuals.Items.Add(new MenuFlyoutSeparator());
        foreach (var (label, effect) in new[]
        {
            (Strings.Get("Menu_No_Visualiser.Text"), AudioVisualisation.AlbumArt),
            (Strings.Get("Menu_Bars.Text"), AudioVisualisation.Bars),
            (Strings.Get("Menu_Waves.Text"), AudioVisualisation.Ambience),
            (Strings.Get("Menu_Alchemy.Text"), AudioVisualisation.Alchemy),
            (Strings.Get("Menu_Panoptic.Text"), AudioVisualisation.Plenoptic)
        })
            Radio(visuals.Items, label, null, model.ChangeVisualisationCommand, effect.ToString(),
                () => model.Visualisation == effect);

        var customStartIndex = visuals.Items.Count;
        updates.Add(() =>
        {
            while (visuals.Items.Count > customStartIndex)
                visuals.Items.RemoveAt(visuals.Items.Count - 1);

            visuals.Items.Add(new MenuFlyoutSeparator());
            if (model.CachedCustomVisualiser is CustomVisualiserPreset cached)
            {
                visuals.Items.Add(new RadioMenuFlyoutItem
                {
                    Text = $"{cached.Name} ({cached.Extension})",
                    GroupName = "CustomVisualisers",
                    IsChecked = model.Visualisation == AudioVisualisation.Custom,
                    Command = model.SelectCustomVisualiserCommand
                });
            }

            visuals.Items.Add(new MenuFlyoutItem
            {
                Text = Strings.Get("Menu_Add_Visualiser.Text"),
                Command = model.AddCustomVisualiserCommand
            });
        });

        // Subtitles > (also in the options menu; the right-click menu has its own copy)
        if (!context)
        {
            var subtitles = Submenu(moreSub.Items, Strings.Get("Menu_Subtitles.Text"), "\uED1E", () => model.CanShowTracks, () => model.CanShowTracks);
            AddSubtitleMenu(subtitles.Items);
        }

        // Sound profile >
        var soundProfile = Submenu(moreSub.Items, Strings.Get("Menu_Sound_Profile.Text"), "\uE9E9", () => model.CanUseAdvanced);
        var presetItems = new List<MenuFlyoutItemBase>();
        foreach (var (label, profile) in new[]
        {
            (Strings.Get("Menu_Profile_Off.Text"), SoundProfile.Off), (Strings.Get("Menu_Profile_Flat.Text"), SoundProfile.Flat), (Strings.Get("Menu_Profile_Bass.Text"), SoundProfile.BassBoost),
            (Strings.Get("Menu_Profile_Vocal.Text"), SoundProfile.Vocal), (Strings.Get("Menu_Profile_Treble.Text"), SoundProfile.TrebleBoost),
            (Strings.Get("Menu_Profile_Night.Text"), SoundProfile.NightMode), (Strings.Get("Menu_Profile_Cinema.Text"), SoundProfile.Cinema)
        })
        {
            var before = soundProfile.Items.Count;
            Radio(soundProfile.Items, label, null, model.SelectSoundProfileCommand, profile.ToString(),
                () => model.SoundProfile == profile);
            presetItems.AddRange(soundProfile.Items.Skip(before));
        }
        var eqSep = new MenuFlyoutSeparator();
        soundProfile.Items.Add(eqSep);
        updates.Add(() =>
        {
            var installed = model.IsEqualiserInstalled;
            var presetVisibility = installed ? Visibility.Visible : Visibility.Collapsed;
            foreach (var item in presetItems) item.Visibility = presetVisibility;
            eqSep.Visibility = presetVisibility;
        });
        Add(soundProfile.Items, Strings.Get("Menu_Equaliser.Text"), "\uE9E9", model.OpenEqualiserCommand,
            enabled: () => model.IsEqualiserInstalled, visible: () => model.IsEqualiserInstalled, shortcut: "Ctrl+Shift+E");
        Add(soundProfile.Items, Strings.Get("Menu_Install_Equaliser.Text"), "\uE896", model.InstallEqualiserCommand,
            enabled: () => true, visible: () => !model.IsEqualiserInstalled);

        // Take snapshot > & Convert...
        var snapshotSub = Submenu(moreSub.Items, Strings.Get("Menu_Take_Snapshot.Text"), "\uE722", () => model.CanSetVideoFit && model.CanUseAdvanced);
        Add(snapshotSub.Items, Strings.Get("Menu_Copy_Clipboard.Text"), "\uE8C8", model.CopySnapshotCommand,
            enabled: () => model.CanSetVideoFit && model.CanUseAdvanced);
        Add(snapshotSub.Items, Strings.Get("Menu_Save_As.Text"), "\uE74E", model.SaveSnapshotAsCommand,
            enabled: () => model.CanSetVideoFit && model.CanUseAdvanced, shortcut: "Shift+S");
        Add(moreSub.Items, Strings.Get("Menu_Convert.Text"), "\uE8AB", model.OpenConvertCommand, enabled: () => model.CanOpenFileLocation);

        // MPV tools items, moved directly into Show more options. Hidden unless advanced mode is available.
        var mpvItems = new List<MenuFlyoutItemBase>();
        var mpvSeparator = new MenuFlyoutSeparator();
        moreSub.Items.Add(mpvSeparator);
        mpvItems.Add(mpvSeparator);
        var pluginsMenu = Submenu(moreSub.Items, Strings.Get("Menu_Mpv_Plugins.Text"), "\uE74C", () => model.ShowMpvTools, () => model.ShowMpvTools);
        mpvItems.Add(pluginsMenu);
        Add(pluginsMenu.Items, Strings.Get("Menu_Add_Mpv_Plugin.Text"), "\uE710", model.AddMpvPluginCommand);
        Add(pluginsMenu.Items, Strings.Get("Menu_Open_Plugins_Folder.Text"), "\uE838", model.OpenMpvPluginsFolderCommand);
        foreach (var group in AdvancedPlaybackActions.All.Where(IsMpvToolAction).GroupBy(action => action.Group))
        {
            var submenu = Submenu(moreSub.Items, GroupTitle(group.Key), group.First().Glyph,
                () => model.ShowMpvTools && group.Any(a => model.CanRunAdvancedAction(a)), () => model.ShowMpvTools);
            mpvItems.Add(submenu);
            foreach (var action in group)
                Add(submenu.Items, Strings.Get(action.Label + ".Text"), action.Glyph, model.RunAdvancedActionCommand, action,
                    () => model.CanRunAdvancedAction(action));
            if (group.Key == "Frames and repeat")
                Add(submenu.Items, Strings.Get("Menu_Clear_Ab_Loop.Text"), "\uE8EE", model.ClearAbLoopCommand,
                    enabled: () => model.CanUseAdvanced);
        }
        Add(moreSub.Items, Strings.Get("Menu_Console.Text"), "\uE756", model.RequestAdvancedConsoleCommand,
            enabled: () => model.ShowMpvTools);
        mpvItems.Add(moreSub.Items[^1]);
        updates.Add(() =>
        {
            var show = model.ShowMpvTools;
            foreach (var item in mpvItems) item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        });

        }

    internal async void ShareCurrentMedia()
    {
        if (model.Properties?.Path is not { Length: > 0 } path || !System.IO.File.Exists(path)) return;
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            DataTransferManagerInterop.ShowShareUi(owner, dtm =>
            {
                void Handler(Windows.ApplicationModel.DataTransfer.DataTransferManager s, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs e)
                {
                    s.DataRequested -= Handler;
                    e.Request.Data.Properties.Title = model.Properties?.Title ?? file.Name;
                    e.Request.Data.SetStorageItems(new[] { file });
                }
                dtm.DataRequested += Handler;
            });
        }
        catch
        {
            try
            {
                var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
                pkg.SetText(path);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
            }
            catch { }
        }
    }

    private static string GroupTitle(string group) => group switch
    {
        "Tracks and chapters" => Strings.Get("Menu_Group_Tracks.Text"),
        "Subtitles and audio" => Strings.Get("Menu_Group_Subs_Audio.Text"),
        "Video adjustments" => Strings.Get("Menu_Group_Video.Text"),
        "Frames and repeat" => Strings.Get("Menu_Group_Frames.Text"),
        _ => group
    };

    private static bool IsMpvToolAction(AdvancedPlaybackAction action) =>
        action.Group != "Video adjustments" && action.Group != "Tracks and chapters" && action.Group != "Subtitles and audio" &&
        action.Label is not ("Action_Toggle_Sub_Visibility" or "Action_Larger_Subs" or "Action_Smaller_Subs") &&
        action.Command is not ("cycle mute" or "set loop-file inf" or "set loop-file no" or "cycle aid" or "cycle sid" or "set sid auto" or "set sid no");

    private void ShowVideoSettingsFlyout()
    {
        var anchor = Context.Target ?? Options.Target;
        if (anchor?.XamlRoot == null) return;

        var panel = new StackPanel { Width = 300, Spacing = 12 };
        var flyout = new Flyout { Content = panel };

        var enabledToggle = new ToggleSwitch { OnContent = Strings.Get("Video_Enhancements_On.Text"), OffContent = Strings.Get("Video_Enhancements_Off.Text") };
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = Strings.Get("Menu_Video_Enhancements.Text"), Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(enabledToggle, 1);
        header.Children.Add(enabledToggle);
        panel.Children.Add(header);

        // Slider and checkbox values are read from mpv when the flyout opens, so the UI reflects the live state.
        var sliders = new List<(string Property, Slider Slider)>();
        var advancedRows = new List<FrameworkElement>();
        void AddSlider(string label, string property, bool advanced = false)
        {
            var slider = new Slider { Minimum = -1, Maximum = 1, StepFrequency = 0.01, TickFrequency = 0.5 };
            sliders.Add((property, slider));
            var row = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label }, slider } };
            if (advanced) advancedRows.Add(row);
            panel.Children.Add(row);
        }
        AddSlider(Strings.Get("Menu_Brightness.Text"), "brightness");
        AddSlider(Strings.Get("Menu_Contrast.Text"), "contrast");
        AddSlider(Strings.Get("Menu_Saturation.Text"), "saturation", advanced: true);
        AddSlider(Strings.Get("Menu_Gamma.Text"), "gamma", advanced: true);
        AddSlider(Strings.Get("Menu_Hue.Text"), "hue", advanced: true);

        var deinterlace = new CheckBox { Content = Strings.Get("Menu_Deinterlace.Text") };
        var deband = new CheckBox { Content = Strings.Get("Menu_Deband.Text") };
        panel.Children.Add(deinterlace);
        panel.Children.Add(deband);

        var showAdvanced = new CheckBox { Content = Strings.Get("Menu_Show_Advanced_Settings.Text"), IsChecked = false };
        foreach (var row in advancedRows) row.Visibility = Visibility.Collapsed;
        showAdvanced.Checked += (_, _) => advancedRows.ForEach(r => r.Visibility = Visibility.Visible);
        showAdvanced.Unchecked += (_, _) => advancedRows.ForEach(r => r.Visibility = Visibility.Collapsed);
        panel.Children.Add(showAdvanced);

        var reset = new Button { Content = Strings.Get("Menu_Reset.Text"), HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(reset);

        // Values are written only while enhancements are on; turning them off clears mpv but keeps slider positions.
        void ApplyAll()
        {
            foreach (var (property, slider) in sliders)
                model.WriteVideoAdjustment(property, enabledToggle.IsOn ? Math.Round(slider.Value, 2) : 0);
        }
        var loading = true;
        foreach (var (property, slider) in sliders)
        {
            slider.Value = model.ReadVideoAdjustment(property);
            slider.ValueChanged += (_, args) =>
            {
                if (!loading && enabledToggle.IsOn) model.WriteVideoAdjustment(property, Math.Round(args.NewValue, 2));
            };
        }
        enabledToggle.IsOn = true;
        loading = false;
        enabledToggle.Toggled += (_, _) => ApplyAll();

        deinterlace.IsChecked = model.ReadVideoFlag("deinterlace");
        deband.IsChecked = model.ReadVideoFlag("deband");
        deinterlace.Checked += (_, _) => model.SetVideoFlag("deinterlace", true);
        deinterlace.Unchecked += (_, _) => model.SetVideoFlag("deinterlace", false);
        deband.Checked += (_, _) => model.SetVideoFlag("deband", true);
        deband.Unchecked += (_, _) => model.SetVideoFlag("deband", false);

        reset.Click += (_, _) =>
        {
            loading = true;
            foreach (var (property, slider) in sliders)
            {
                slider.Value = 0;
                model.SetVideoAdjustmentValue(property, 0);
            }
            loading = false;
            model.ApplyVideoEnhancementsNow();
        };

        ShowAtBottomRight(flyout, anchor);
    }

    internal static void ShowAtBottomRight(FlyoutBase flyout, FrameworkElement anchor)
    {
        if (anchor.XamlRoot?.Content is not FrameworkElement root) return;
        flyout.ShowAt(root, new FlyoutShowOptions
        {
            Position = new Windows.Foundation.Point(root.ActualWidth, root.ActualHeight),
            Placement = FlyoutPlacementMode.TopEdgeAlignedRight
        });
    }

    private void ShowCustomAspectFlyout()
    {
        var anchor = Context.Target ?? Options.Target;
        if (anchor?.XamlRoot == null) return;

        var box = new TextBox
        {
            PlaceholderText = "16:9",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Width = 300,
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = Strings.Get("Menu_Aspect_Custom_Title.Text"), FontSize = 14 },
                    box
                }
            }
        };

        box.KeyDown += (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Enter) return;
            var value = box.Text.Trim();
            if (value.Length == 0) return;
            var action = new AdvancedPlaybackAction("Video adjustments", "Action_Aspect_Custom", "\uE799",
                "set video-aspect-override " + value, PlaybackRequirement.Video);
            model.RunAdvancedActionCommand.Execute(action);
            flyout.Hide();
        };

        ShowAtBottomRight(flyout, anchor);
        box.Focus(FocusState.Programmatic);
    }

    private void AddSubtitleMenu(IList<MenuFlyoutItemBase> items)
    {
        object? previousSubtitles = null;
        void Rebuild()
        {
            items.Clear();
            if (model.CanSelectSubtitleTracks)
            {
                FillTracks(items, model.SubtitleTracks, model.SelectSubtitleTrackCommand);
                items.Add(new MenuFlyoutSeparator());
            }
            var load = new MenuFlyoutItem
            {
                Text = Strings.Get("Menu_Load_Subtitle.Text"),
                Icon = Icon("\uE8B7"),
                Command = model.LoadExternalSubtitleCommand
            };
            items.Add(load);
        }
        Rebuild();
        updates.Add(() =>
        {
            if (!ReferenceEquals(previousSubtitles, model.SubtitleTracks))
            {
                previousSubtitles = model.SubtitleTracks;
                Rebuild();
            }
        });
    }

    private StackPanel? audioList;
    private object? lastAudioSource;
    private StackPanel? subtitlePage;
    private Frame? subtitleFrame;
    private StackPanel? subtitleMainPanel;
    private object? lastSubtitleSource;

    private void BuildSubtitleFlyout()
    {
        var root = new Grid { MinWidth = 260, MaxWidth = 340 };
        subtitlePage = new StackPanel { Spacing = 4 };
        audioList = new StackPanel { Spacing = 2 };
        var mainPanel = new StackPanel { Spacing = 4 };
        mainPanel.Children.Add(subtitlePage);
        mainPanel.Children.Add(audioList);
        subtitleMainPanel = mainPanel;
        subtitleFrame = new Frame { Content = mainPanel };
        root.Children.Add(subtitleFrame);
        Subtitles.Content = root;
        Subtitles.FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
        {
            Setters =
            {
                new Setter(FlyoutPresenter.PaddingProperty, new Thickness(6)),
                new Setter(FlyoutPresenter.CornerRadiusProperty, new CornerRadius(8))
            }
        };
        RebuildSubtitleFlyout();
        RebuildAudioFlyoutSection();
        updates.Add(() =>
        {
            if (!ReferenceEquals(lastSubtitleSource, model.SubtitleTracks))
                RebuildSubtitleFlyout();
            if (!ReferenceEquals(lastAudioSource, model.AudioTracks))
                RebuildAudioFlyoutSection();
        });
    }

    // Audio tracks sit below subtitles in the same flyout; there is no "Off" entry.
    private void RebuildAudioFlyoutSection()
    {
        if (audioList == null) return;
        lastAudioSource = model.AudioTracks;
        audioList.Children.Clear();
        var tracks = model.AudioTracks;
        if (tracks.Count == 0) return;

        // The only separator in the flyout: between the subtitles and audio sections.
        audioList.Children.Add(new MenuFlyoutSeparator());
        audioList.Children.Add(new TextBlock
        {
            Text = Strings.Get("Menu_Audio_Tracks.Text"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Margin = new Thickness(12, 4, 12, 4)
        });

        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var labels = TrackLabels(tracks);
        foreach (var track in tracks)
            list.Items.Add(SubtitleListItem(labels[track], track.Id.ToString(CultureInfo.InvariantCulture)));
        var selected = tracks.FirstOrDefault(t => t.IsSelected);
        if (selected != null)
            list.SelectedItem = list.Items.OfType<ListViewItem>().FirstOrDefault(i => (string)i.Tag == selected.Id.ToString(CultureInfo.InvariantCulture));
        list.SelectionChanged += (_, args) =>
        {
            if (args.AddedItems.FirstOrDefault() is not ListViewItem { Tag: string parameter }) return;
            model.SelectAudioTrackCommand.Execute(parameter);
            Subtitles.Hide();
        };
        audioList.Children.Add(list);

        audioList.Children.Add(FlyoutSubMenuRow(Strings.Get("Menu_Audio_Track_Options.Text"),
            () => ShowTrackTimingPage(Strings.Get("Menu_Audio_Track_Options.Text"), "audio-delay")));
    }

    // Flyout row that opens a sub-page: no background, text on the left, chevron on the right.
    private static Button FlyoutSubMenuRow(string text, Action onClick)
    {
        var row = new Button
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 6, 12, 6),
            Content = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto }
                },
                Children =
                {
                    new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chevron, 1);
        ((Grid)row.Content).Children.Add(chevron);
        row.Click += (_, _) => onClick();
        return row;
    }

    // Labels are unique per track: language names are not numbered, so duplicates are distinguished by title qualifiers.
    private static Dictionary<PlaybackTrack, string> TrackLabels(IReadOnlyList<PlaybackTrack> tracks)
    {
        var result = new Dictionary<PlaybackTrack, string>();
        foreach (var track in tracks) result[track] = track.Label;
        return result;
    }

    // Main subtitle page: Off and the system-language tracks, then "More languages" for the rest.
    // The last non-system language picked from "More languages" is kept on the main page.
    private PlaybackTrack? lastChosenOtherSubtitle;

    private void RebuildSubtitleFlyout()
    {
        if (subtitlePage == null || subtitleFrame == null) return;
        lastSubtitleSource = model.SubtitleTracks;
        subtitlePage.Children.Clear();
        subtitleFrame.Content = subtitleMainPanel;
        var tracks = model.SubtitleTracks;
        var labels = TrackLabels(tracks);

        var primary = PrimaryLanguageCode();
        var preferred = tracks.Where(t => IsPrimaryLanguage(t, primary)).ToList();
        var others = tracks.Where(t => !IsPrimaryLanguage(t, primary)).ToList();
        var mainShown = preferred.ToList();
        if (lastChosenOtherSubtitle is { } chosen && others.Any(t => t.Id == chosen.Id))
            mainShown.Add(others.First(t => t.Id == chosen.Id));
        var moreShown = others.Where(t => mainShown.All(m => m.Id != t.Id)).ToList();

        subtitlePage.Children.Add(new TextBlock
        {
            Text = Strings.Get("Menu_Subtitles.Text"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Margin = new Thickness(12, 4, 12, 4)
        });
        subtitlePage.Children.Add(SubtitleListView(tracks, labels, mainShown, includeOff: true));
        if (moreShown.Count > 0)
            subtitlePage.Children.Add(FlyoutSubMenuRow(Strings.Get("Menu_Other_Languages.Text"),
                () => ShowMoreLanguagesPage(tracks, labels, moreShown)));
        subtitlePage.Children.Add(FlyoutSubMenuRow(Strings.Get("Menu_Subtitle_Options.Text"),
            () => ShowTrackTimingPage(Strings.Get("Menu_Subtitle_Options.Text"), "sub-delay")));
        subtitlePage.Children.Add(FlyoutSubMenuRow(Strings.Get("Menu_Load_Subtitle.Text"), () =>
        {
            model.LoadExternalSubtitleCommand.Execute(null);
            Subtitles.Hide();
        }));
        subtitlePage.Children.Add(FlyoutSubMenuRow(Strings.Get("Menu_Load_Audio.Text"), () =>
        {
            model.LoadExternalAudioCommand.Execute(null);
            Subtitles.Hide();
        }));
    }


    // Shared header for flyout sub-pages: back arrow (no text) and the "Subtitles" heading.
    private static Grid SecondaryPageHeader(string title, Action onBack)
    {
        var back = new Button
        {
            Content = new FontIcon { Glyph = "\uE72B", FontSize = 12 },
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(back, Strings.Get("Menu_Back.Text"));
        ToolTipService.SetToolTip(back, Strings.Get("Menu_Back.Text"));
        back.Click += (_, _) => onBack();

        var heading = new TextBlock
        {
            Text = title,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            VerticalAlignment = VerticalAlignment.Center
        };
        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            }
        };
        Grid.SetColumn(heading, 1);
        grid.Children.Add(back);
        grid.Children.Add(heading);
        return grid;
    }

    // Timing offset page for subtitles or audio; the slider is in seconds and writes straight to mpv.
    private void ShowTrackTimingPage(string title, string property)
    {
        if (subtitleFrame == null) return;
        var page = new Page();
        var offset = model.ReadTrackDelay(property);
        var readout = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center };
        void UpdateReadout(double seconds) => readout.Text = Strings.Format("Menu_Timing_Ms.Text", Math.Round(seconds * 1000).ToString("0", CultureInfo.InvariantCulture));

        var slider = new Slider { Minimum = -3, Maximum = 3, StepFrequency = 0.05, Value = offset, TickFrequency = 1 };
        var minus = new Button { Content = new FontIcon { Glyph = "\uE949", FontSize = 12 }, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0) };
        var plus = new Button { Content = new FontIcon { Glyph = "\uE948", FontSize = 12 }, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0) };
        const double nudge = 0.05;
        minus.Click += (_, _) => slider.Value = Math.Max(slider.Minimum, slider.Value - nudge);
        plus.Click += (_, _) => slider.Value = Math.Min(slider.Maximum, slider.Value + nudge);
        slider.ValueChanged += (_, args) =>
        {
            var rounded = Math.Round(args.NewValue, 3);
            UpdateReadout(rounded);
            if (Math.Abs(rounded - offset) > 0.0005) model.WriteTrackDelay(property, rounded);
        };
        UpdateReadout(offset);

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(minus, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(plus, 2);
        row.Children.Add(minus);
        row.Children.Add(slider);
        row.Children.Add(plus);

        page.Content = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(4, 0, 4, 8),
            Children =
            {
                SecondaryPageHeader(title, () => NavigateSubtitlePage(subtitleMainPanel!)),
                new TextBlock { Text = Strings.Get("Menu_Timing_Offset.Text"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                row,
                readout
            }
        };
        NavigateSubtitlePage(page);
    }

    // Two-letter language of the Windows display language, e.g. "en" or "es".
    private static string PrimaryLanguageCode() =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    private static bool IsPrimaryLanguage(PlaybackTrack track, string primary)
    {
        var language = track.Language?.Trim() ?? "";
        return language.Length > 0
            && language.StartsWith(primary, StringComparison.OrdinalIgnoreCase)
            && (language.Length == primary.Length || language[primary.Length] is '-' or '_');
    }

    // Shows the non-system languages in a sub-page that slides in from the right.
    private void ShowMoreLanguagesPage(IReadOnlyList<PlaybackTrack> tracks, Dictionary<PlaybackTrack, string> labels, IReadOnlyList<PlaybackTrack> others)
    {
        if (subtitleFrame == null) return;
        var list = SubtitleListView(tracks, labels, others, includeOff: false, onPick: track => lastChosenOtherSubtitle = track);
        var page = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(4, 0, 4, 8),
            Children =
            {
                SecondaryPageHeader(Strings.Get("Menu_Other_Languages.Text"), () => NavigateSubtitlePage(subtitleMainPanel!)),
                list
            }
        };
        NavigateSubtitlePage(page);
    }

    // Slides the new content in from the right.
    private void NavigateSubtitlePage(UIElement target)
    {
        if (subtitleFrame == null) return;
        if (ReferenceEquals(subtitleFrame.Content, target)) return;
        var transform = new TranslateTransform();
        target.RenderTransform = transform;
        subtitleFrame.Content = target;
        var animation = new DoubleAnimation
        {
            From = 60,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, transform);
        Storyboard.SetTargetProperty(animation, "X");
        var slide = new Storyboard();
        slide.Children.Add(animation);
        slide.Begin();
    }

    // Single-select list; choosing an item applies it and closes the flyout.
    private ListView SubtitleListView(IReadOnlyList<PlaybackTrack> all, Dictionary<PlaybackTrack, string> labels, IReadOnlyList<PlaybackTrack> shown, bool includeOff, Action<PlaybackTrack>? onPick = null)
    {
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (includeOff) list.Items.Add(SubtitleListItem(Strings.Get("Menu_Off.Text"), "no"));
        foreach (var track in shown)
            list.Items.Add(SubtitleListItem(labels[track], track.Id.ToString(CultureInfo.InvariantCulture)));

        var selectedParameter = all.FirstOrDefault(t => t.IsSelected) is { } selected
            ? selected.Id.ToString(CultureInfo.InvariantCulture)
            : "no";
        list.SelectedItem = list.Items.OfType<ListViewItem>().FirstOrDefault(i => (string)i.Tag == selectedParameter);
        list.SelectionChanged += (_, args) =>
        {
            if (args.AddedItems.FirstOrDefault() is not ListViewItem { Tag: string parameter }) return;
            if (onPick != null && parameter != "no")
                onPick(shown.First(t => t.Id.ToString(CultureInfo.InvariantCulture) == parameter));
            model.SelectSubtitleTrackCommand.Execute(parameter);
            Subtitles.Hide();
        };
        return list;
    }

    private static ListViewItem SubtitleListItem(string label, string parameter) => new() { Content = label, Tag = parameter };

    private void AddAudioTrackMenu(IList<MenuFlyoutItemBase> items, bool withIcons = true)
    {
        object? previousAudio = null;
        updates.Add(() =>
        {
            if (!ReferenceEquals(previousAudio, model.AudioTracks))
            {
                previousAudio = model.AudioTracks;
                FillTracks(items, model.AudioTracks, model.SelectAudioTrackCommand, withIcons: withIcons);
                items.Insert(1, new MenuFlyoutSeparator());
            }
        });
    }

    private void AddVideoTrackMenu(IList<MenuFlyoutItemBase> items)
    {
        object? previousVideo = null;
        updates.Add(() =>
        {
            if (!ReferenceEquals(previousVideo, model.VideoTracks))
            {
                previousVideo = model.VideoTracks;
                FillTracks(items, model.VideoTracks, model.SelectVideoTrackCommand, includeOff: false);
            }
        });
    }

    private void AddTracks(IList<MenuFlyoutItemBase> items)
    {
        var audio = Submenu(items, Strings.Get("Menu_Audio_Track.Text"), "\uED1F", () => model.CanSelectAudioTracks);
        var subtitles = Submenu(items, Strings.Get("Menu_Subtitles.Text"), "\uED1E", () => model.CanUseAdvanced);
        AddAudioTrackMenu(audio.Items);
        AddSubtitleMenu(subtitles.Items);
    }

    private static void FillTracks(IList<MenuFlyoutItemBase> items, IReadOnlyList<PlaybackTrack> tracks, ICommand command, bool includeOff = true, bool withIcons = true)
    {
        items.Clear();
        var group = Guid.NewGuid().ToString();
        if (includeOff)
        {
            items.Add(new RadioMenuFlyoutItem
            {
                Text = Strings.Get("Menu_Off.Text"), IsChecked = !tracks.Any(track => track.IsSelected),
                Command = command, CommandParameter = "no", GroupName = group
            });
        }
        var labels = TrackLabels(tracks);
        foreach (var track in tracks)
            items.Add(new RadioMenuFlyoutItem
            {
                Text = labels[track], Icon = withIcons ? Icon("\uED1F") : null, IsChecked = track.IsSelected,
                Command = command, CommandParameter = track.Id.ToString(CultureInfo.InvariantCulture),
                GroupName = group
            });
    }

    private void AddFit(IList<MenuFlyoutItemBase> items)
    {
        foreach (var (label, glyph, mode) in new[]
        {
            (Strings.Get("Menu_Fit_Window.Text"), "\uE799", VideoFitMode.Fit), (Strings.Get("Menu_Zoom_Fill.Text"), "\uE740", VideoFitMode.Fill),
            (Strings.Get("Menu_Zoom_Height.Text"), "\uE74A", VideoFitMode.Height), (Strings.Get("Menu_Zoom_Width.Text"), "\uE746", VideoFitMode.Width),
            (Strings.Get("Menu_Stretch.Text"), "\uE9A6", VideoFitMode.Stretch), (Strings.Get("Menu_Rendered_Size.Text"), "\uE1D9", VideoFitMode.Original)
        })
        {
            var radio = Radio(items, label, glyph, model.SelectVideoFitCommand, mode.ToString(), () => model.FitMode == mode);
            if (mode == VideoFitMode.Fill) radio.KeyboardAcceleratorTextOverride = "Ctrl+Shift+Z";
        }
    }

    private static FontIcon Icon(string glyph) => new() { Glyph = glyph };

    private void Add(IList<MenuFlyoutItemBase> items, string text, string glyph, ICommand? command = null,
        object? parameter = null, Func<bool>? enabled = null, Action<MenuFlyoutItem>? update = null,
        Func<bool>? visible = null, bool allowDisabled = false, string? shortcut = null)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = Icon(glyph), Command = command, CommandParameter = parameter };
        if (shortcut != null) item.KeyboardAcceleratorTextOverride = shortcut;
        items.Add(item);
        updates.Add(() =>
        {
            var isEnabled = enabled?.Invoke() ?? true;
            var isVisible = visible?.Invoke() ?? true;
            item.IsEnabled = isEnabled;
            item.Visibility = isVisible && (allowDisabled || isEnabled) ? Visibility.Visible : Visibility.Collapsed;
            update?.Invoke(item);
        });
    }

    private void AddToggle(IList<MenuFlyoutItemBase> items, string text, string? glyph, ICommand command,
        Func<bool> isChecked, Func<bool> enabled, Func<bool> visible, bool allowDisabled = false, TransportControl? control = null, string? shortcut = null)
    {
        var toggle = new ToggleMenuFlyoutItem { Text = text, Icon = glyph != null ? Icon(glyph) : null, Command = command };
        if (shortcut != null) toggle.KeyboardAcceleratorTextOverride = shortcut;
        items.Add(toggle);
        if (control is { } bar) barControls[toggle] = bar;
        updates.Add(() =>
        {
            var isEnabled = enabled();
            toggle.IsChecked = isChecked();
            toggle.IsEnabled = isEnabled;
            toggle.Visibility = visible() && (allowDisabled || isEnabled) ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    private MenuFlyoutSubItem Submenu(IList<MenuFlyoutItemBase> items, string text, string? glyph, Func<bool>? enabled = null, Func<bool>? visible = null)
    {
        var item = new MenuFlyoutSubItem { Text = text, Icon = glyph != null ? Icon(glyph) : null };
        items.Add(item);
        updates.Add(() =>
        {
            var isEnabled = enabled?.Invoke() ?? true;
            var isVisible = visible?.Invoke() ?? true;
            item.IsEnabled = isEnabled;
            item.Visibility = isVisible && isEnabled ? Visibility.Visible : Visibility.Collapsed;
        });
        return item;
    }

    // Shared by the Aspect ratio submenu and the standalone zoom-to-fill flyout.
    private void AddAspectItems(IList<MenuFlyoutItemBase> items)
    {
        Radio(items, Strings.Get("Menu_Aspect_Fit.Text"), null, model.SelectVideoFitCommand, VideoFitMode.Fit.ToString(),
            () => model.FitMode == VideoFitMode.Fit);
        Radio(items, Strings.Get("Menu_Aspect_Fill.Text"), null, model.SelectVideoFitCommand, VideoFitMode.Fill.ToString(),
            () => model.FitMode == VideoFitMode.Fill);
        items.Add(new MenuFlyoutSeparator());
        var auto = AdvancedPlaybackActions.All.First(a => a.Label == "Action_Aspect_Auto");
        AspectRadio(items, Strings.Get("Action_Aspect_Auto.Text"), model, auto, "-1");
        foreach (var action in AdvancedPlaybackActions.All.Where(a => a.Group == "Video adjustments" && a.Label.StartsWith("Action_Aspect_", StringComparison.Ordinal) && a.Label != "Action_Aspect_Auto" && a.Label != "Action_Aspect_Custom"))
            AspectRadio(items, Strings.Get(action.Label + ".Text"), model, action, action.Command["set video-aspect-override ".Length..]);
        var custom = new MenuFlyoutItem { Text = Strings.Get("Menu_Aspect_Custom.Text"), Command = new RelayCommand(ShowCustomAspectFlyout) };
        items.Add(custom);
        updates.Add(() => custom.IsEnabled = model.CanSetVideoFit);
    }

    private void AspectRadio(IList<MenuFlyoutItemBase> items, string text, PlayerViewModel model, AdvancedPlaybackAction action, string value)
    {
        var item = new RadioMenuFlyoutItem
        {
            Text = text,
            Command = model.RunAdvancedActionCommand,
            CommandParameter = action,
            GroupName = "AspectRatio"
        };
        items.Add(item);
        updates.Add(() => item.IsChecked = model.AspectOverride == value);
    }

    private RadioMenuFlyoutItem Radio(IList<MenuFlyoutItemBase> items, string text, string? glyph, ICommand command, string parameter, Func<bool> selected)
    {
        var item = new RadioMenuFlyoutItem
        {
            Text = text,
            Icon = glyph != null ? Icon(glyph) : null,
            Command = command,
            CommandParameter = parameter,
            GroupName = items.GetHashCode().ToString(CultureInfo.InvariantCulture)
        };
        items.Add(item);
        updates.Add(() => item.IsChecked = selected());
        return item;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!Options.IsOpen && !Context.IsOpen && !Tracks.IsOpen && !Subtitles.IsOpen &&
            args.PropertyName is nameof(PlayerViewModel.Position) or nameof(PlayerViewModel.Duration) or nameof(PlayerViewModel.Elapsed))
            return;
        Refresh();
    }
    private void Refresh()
    {
        foreach (var update in updates) update();
        foreach (var (item, control) in barControls)
        {
            if (visibleControls.HasFlag(control)) item.Visibility = Visibility.Collapsed;
        }
    }
    public void Dispose() => model.PropertyChanged -= OnChanged;
}
