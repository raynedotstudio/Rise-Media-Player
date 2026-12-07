using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Rise.App.Player.Extensions;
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

    private readonly IntPtr owner;

    internal PlayerMenus(PlayerViewModel model, IntPtr owner)
    {
        this.model = model;
        this.owner = owner;
        flyouts.AddRange(new FlyoutBase[] { Options, Context, Aspect, Tracks, Subtitles });
        subtitleFlyout = new SubtitleFlyout(model, Subtitles);
        updates.Add(subtitleFlyout.Refresh);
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
        ComposeOpenAndPlayback(items, context);
        items.Add(new MenuFlyoutSeparator());
        ComposeShareAndFile(items);
        items.Add(new MenuFlyoutSeparator());
        ComposeShowMore(items, context);
    }

    private void ComposeOpenAndPlayback(IList<MenuFlyoutItemBase> items, bool context)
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
    }

    private void ComposeShareAndFile(IList<MenuFlyoutItemBase> items)
    {
        // Share, Cast
        Add(items, Strings.Get("Menu_Share.Text"), "\uE72D", new RelayCommand(ShareCurrentMedia), enabled: () => model.CanOpenFileLocation);
        Add(items, Strings.Get("Menu_Cast.Text"), "\uEC15", new RelayCommand(() =>
            CastFlyoutHelper.ShowCastFlyout(Options.Target ?? Context.Target, model)),
            enabled: () => model.HasMedia, shortcut: "Ctrl+K");

        items.Add(new MenuFlyoutSeparator());

        // Open file location, Properties
        Add(items, Strings.Get("Menu_Open_File_Location.Text"), "\uEC50", model.OpenFileLocationCommand, enabled: () => model.CanOpenFileLocation);
        Add(items, Strings.Get("Menu_Properties.Text"), AmmExtensionHost.PropertiesGlyph ?? "\uF0E3", model.TogglePropertiesCommand, enabled: () => model.HasMedia,
            visible: () => model.AmmExtensionLoaded, shortcutText: () => AmmExtensionHost.PropertiesShortcut);
        Add(items, Strings.Get("Feedback_Report.Text"), GitHubExtensionHost.FeedbackGlyph ?? "\uED15",
            new RelayCommand(() => _ = GitHubFeedback.OpenAsync()),
            visible: () => GitHubFeedback.Available, shortcutText: () => GitHubExtensionHost.FeedbackShortcut);
    }

    private void ComposeShowMore(IList<MenuFlyoutItemBase> items, bool context)
    {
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
            var presetVisibility = installed.ToVisibility();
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
            foreach (var item in mpvItems) item.Visibility = show.ToVisibility();
        });
    }

    private async void ShareCurrentMedia() =>
        await ShareService.ShareFileAsync(owner, model.Properties?.Path ?? "", model.Properties?.Title ?? "");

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
        VideoEnhancementsFlyout.Show(model, anchor);
    }

    private void ShowCustomAspectFlyout()
    {
        var anchor = Context.Target ?? Options.Target;
        if (anchor?.XamlRoot == null) return;
        CustomAspectFlyout.Show(model, anchor);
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

    private readonly SubtitleFlyout subtitleFlyout;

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
        foreach (var track in tracks)
            items.Add(new RadioMenuFlyoutItem
            {
                Text = track.Label, Icon = withIcons ? Icon("\uED1F") : null, IsChecked = track.IsSelected,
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
        Func<bool>? visible = null, bool allowDisabled = false, string? shortcut = null, Func<string?>? shortcutText = null)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = Icon(glyph), Command = command, CommandParameter = parameter };
        items.Add(item);
        updates.Add(() =>
        {
            var isEnabled = enabled?.Invoke() ?? true;
            var isVisible = visible?.Invoke() ?? true;
            var keys = shortcutText?.Invoke() ?? shortcut;
            if (keys != null) item.KeyboardAcceleratorTextOverride = keys;
            item.IsEnabled = isEnabled;
            item.Visibility = (isVisible && (allowDisabled || isEnabled)).ToVisibility();
            update?.Invoke(item);
        });
    }

    private void AddToggle(IList<MenuFlyoutItemBase> items, string text, string? glyph, ICommand command,
        Func<bool> isChecked, Func<bool> enabled, Func<bool> visible, bool allowDisabled = false, TransportControl? control = null, string? shortcut = null)
    {
        var toggle = new ToggleMenuFlyoutItem { Text = text, Icon = glyph != null ? Icon(glyph) : null, Command = command };
        items.Add(toggle);
        if (control is { } bar) barControls[toggle] = bar;
        updates.Add(() =>
        {
            if (shortcut != null) toggle.KeyboardAcceleratorTextOverride = shortcut;
            var isEnabled = enabled();
            toggle.IsChecked = isChecked();
            toggle.IsEnabled = isEnabled;
            toggle.Visibility = (visible() && (allowDisabled || isEnabled)).ToVisibility();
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
            item.Visibility = (isVisible && isEnabled).ToVisibility();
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
