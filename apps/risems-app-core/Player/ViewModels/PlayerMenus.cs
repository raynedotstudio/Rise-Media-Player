using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;

namespace Rise.App.Player;

// One composition path supplies both menu surfaces; only presentation differs.
internal sealed class PlayerMenus : IDisposable
{
    private readonly PlayerViewModel model;
    private readonly List<Action> updates = new();
    private readonly List<FlyoutBase> flyouts = new();
    private TransportControl visibleControls;
    internal IReadOnlyList<FlyoutBase> Flyouts => flyouts;
    internal MenuFlyout Options { get; } = new();
    internal MenuFlyout Context { get; } = new();
    internal MenuFlyout Tracks { get; } = new();

    private readonly IntPtr owner;

    internal PlayerMenus(PlayerViewModel model, IntPtr owner)
    {
        this.model = model;
        this.owner = owner;
        flyouts.AddRange(new FlyoutBase[] { Options, Context, Tracks });
        AddTracks(Tracks.Items);
        Compose(Options.Items, context: false);
        Compose(Context.Items, context: true);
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

    private bool InOverflow(TransportControl control) => (visibleControls & control) == 0;

    private void Compose(IList<MenuFlyoutItemBase> items, bool context)
    {
        // Open >
        var openSub = Submenu(items, "Open", "\uE8E5", () => model.CanOpenSource);
        Add(openSub.Items, "Open file(s)...", "\uE8E5", model.OpenFilesCommand, enabled: () => model.CanOpenSource);
        Add(openSub.Items, "Open folder...", "\uE8B7", model.OpenFolderCommand, enabled: () => model.CanOpenSource);
        Add(openSub.Items, "Open URL / stream...", "\uE774", model.RequestStreamCommand, enabled: () => model.CanOpenSource);
        Add(openSub.Items, "Open Audio CD", "\uE958", model.OpenAudioCdCommand,
            enabled: () => model.CanOpenSource, visible: () => model.HasAudioCd);
        Add(openSub.Items, "Open DVD", "\uE958", model.OpenDvdCommand,
            enabled: () => model.CanOpenSource, visible: () => model.HasDvd);

        items.Add(new MenuFlyoutSeparator());

        // Queue, Lyrics, Playback speed >
        AddToggle(items, "Queue", "\uE90B", model.ToggleQueueCommand, () => model.ShowQueue,
            () => model.HasMultipleFiles, () => true);
        AddToggle(items, "Lyrics", "\uE720", model.ToggleLyricsCommand, () => model.ShowLyrics,
            () => model.IsMusic, () => true);

        var speedMenu = Submenu(items, "Playback speed", "\uEC57", () => model.CanUseAdvanced);
        foreach (var (label, value) in new[]
        {
            ("0.25x", 0.25), ("0.5x", 0.5), ("0.75x", 0.75), ("Normal (1x)", 1.0),
            ("1.25x", 1.25), ("1.5x", 1.5), ("2x", 2.0)
        })
        {
            var target = value;
            Radio(speedMenu.Items, label, null, model.SelectSpeedCommand, value.ToString("0.##", CultureInfo.InvariantCulture),
                () => Math.Abs(model.PlaybackSpeed - target) < 0.01);
        }
        speedMenu.Items.Add(new MenuFlyoutSeparator());
        AddToggle(speedMenu.Items, "Preserve audio pitch", "\uE8D6", model.TogglePreservePitchCommand,
            () => model.IsPitchPreserved, () => model.CanUseAdvanced, () => true);

        items.Add(new MenuFlyoutSeparator());

        // Share, Cast
        Add(items, "Share", "\uE72D", new RelayCommand(ShareCurrentMedia), enabled: () => model.CanOpenFileLocation);
        Add(items, "Cast", "\uEC15", new RelayCommand(() =>
            CastFlyoutHelper.ShowCastFlyout(Options.Target ?? Context.Target, model)),
            enabled: () => model.HasMedia);

        items.Add(new MenuFlyoutSeparator());

        // Open file location, Properties
        Add(items, "Open file location", "\uEC50", model.OpenFileLocationCommand, enabled: () => model.CanOpenFileLocation);
        Add(items, "Properties", "\uE8A5", model.TogglePropertiesCommand, enabled: () => model.HasMedia);

        items.Add(new MenuFlyoutSeparator());

        // Show more options >
        var moreSub = Submenu(items, "Show more options", "\uE712", () => true);

        // Visuals >
        var visuals = Submenu(moreSub.Items, "Visuals", "\uE9D9", () => model.CanVisualise,
            () => model.CanVisualise && model.Properties?.IsVideo != true);
        AddToggle(visuals.Items, "Visualiser mode", null, model.ToggleVisualiserModeCommand,
            () => model.VisualiserMode, () => model.CanVisualise, () => true);
        visuals.Items.Add(new MenuFlyoutSeparator());
        foreach (var (label, effect) in new[]
        {
            ("No visualiser", AudioVisualisation.AlbumArt),
            ("Bars", AudioVisualisation.Bars),
            ("Waves", AudioVisualisation.Ambience),
            ("Alchemy", AudioVisualisation.Alchemy),
            ("Panoptic", AudioVisualisation.Plenoptic)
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
                Text = "Add visualiser (.milk, .avs)...",
                Command = model.AddCustomVisualiserCommand
            });
        });

        // Player layout >
        var layoutMenu = Submenu(moreSub.Items, "Player layout", "\uE74C", () => model.HasMedia);
        Radio(layoutMenu.Items, "Default", null, model.SelectPlayerLayoutCommand, PlayerLayoutMode.Default.ToString(),
            () => model.LayoutMode == PlayerLayoutMode.Default);
        Radio(layoutMenu.Items, "Windows Media Player", null, model.SelectPlayerLayoutCommand, PlayerLayoutMode.WindowsMediaPlayer.ToString(),
            () => model.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer);

        // Subtitles > & Audio tracks >
        var subtitles = Submenu(moreSub.Items, "Subtitles", "\uE7F0", () => model.CanShowTracks, () => model.CanSetVideoFit);
        AddSubtitleMenu(subtitles.Items);

        var audioTracks = Submenu(moreSub.Items, "Audio tracks", "\uE8D6", () => model.CanShowTracks, () => model.CanSetVideoFit);
        AddAudioTrackMenu(audioTracks.Items);

        // Sound profile >
        var soundProfile = Submenu(moreSub.Items, "Sound profile", "\uE9E9", () => model.CanUseAdvanced);
        foreach (var (label, profile) in new[]
        {
            ("Off", SoundProfile.Off), ("Flat (Default)", SoundProfile.Flat), ("Bass boost", SoundProfile.BassBoost),
            ("Vocal clarity", SoundProfile.Vocal), ("Treble boost", SoundProfile.TrebleBoost),
            ("Night mode", SoundProfile.NightMode), ("Cinema", SoundProfile.Cinema)
        })
            Radio(soundProfile.Items, label, null, model.SelectSoundProfileCommand, profile.ToString(),
                () => model.SoundProfile == profile);
        var eqSep = new MenuFlyoutSeparator();
        soundProfile.Items.Add(eqSep);
        updates.Add(() => eqSep.Visibility = model.IsEqualiserInstalled ? Visibility.Visible : Visibility.Collapsed);
        Add(soundProfile.Items, "Equaliser...", "\uE9E9", model.OpenEqualiserCommand,
            enabled: () => model.IsEqualiserInstalled, visible: () => model.IsEqualiserInstalled);

        // Take snapshot > & Convert...
        var snapshotSub = Submenu(moreSub.Items, "Take snapshot", "\uE722", () => model.CanSetVideoFit && model.CanUseAdvanced);
        Add(snapshotSub.Items, "Copy to clipboard", "\uE8C8", model.CopySnapshotCommand,
            enabled: () => model.CanSetVideoFit && model.CanUseAdvanced);
        Add(snapshotSub.Items, "Save as...", "\uE74E", model.SaveSnapshotAsCommand,
            enabled: () => model.CanSetVideoFit && model.CanUseAdvanced);
        Add(moreSub.Items, "Convert...", "\uE8AB", model.OpenConvertCommand, enabled: () => model.CanOpenFileLocation);

        // MPV tools > (includes mpv plugins >)
        var mpvTools = Submenu(moreSub.Items, "MPV tools", "\uE90F", () => model.CanUseAdvanced, () => PlayerSettings.LoadAdvancedMode());
        var pluginsMenu = Submenu(mpvTools.Items, "mpv plugins", "\uE74C", () => true);
        Add(pluginsMenu.Items, "Add mpv plugin (.lua, .js, .dll)...", "\uE710", model.AddMpvPluginCommand);
        Add(pluginsMenu.Items, "Open plugins folder", "\uE838", model.OpenMpvPluginsFolderCommand);
        var videoSettings = Submenu(mpvTools.Items, "Video settings", "\uE714", () => model.CanSetVideoFit);
        var qualitySub = Submenu(videoSettings.Items, "Quality", "\uE714", () => model.CanSelectVideoTracks);
        AddVideoTrackMenu(qualitySub.Items);
        var fitSub = Submenu(videoSettings.Items, "Video fit", "\uE799", () => model.CanSetVideoFit);
        AddFit(fitSub.Items);
        foreach (var action in AdvancedPlaybackActions.All.Where(a => a.Group == "Video adjustments"))
            Add(videoSettings.Items, action.Label, action.Glyph, model.RunAdvancedActionCommand, action,
                () => model.CanRunAdvancedAction(action));
        Add(videoSettings.Items, "Fullscreen", "\uE740", model.ToggleFullScreenCommand,
            enabled: () => model.CanFullScreen,
            update: item => { item.Text = model.FullScreenText; ((FontIcon)item.Icon).Glyph = model.FullScreenGlyph; });
        foreach (var group in AdvancedPlaybackActions.All.Where(IsMpvToolAction).GroupBy(action => action.Group))
        {
            var submenu = Submenu(mpvTools.Items, group.Key, group.First().Glyph,
                () => group.Any(a => model.CanRunAdvancedAction(a)));
            foreach (var action in group)
                Add(submenu.Items, action.Label, action.Glyph, model.RunAdvancedActionCommand, action,
                    () => model.CanRunAdvancedAction(action));
            if (group.Key == "Frames and repeat")
                Add(submenu.Items, "Clear A / B loop", "\uE8EE", model.ClearAbLoopCommand,
                    enabled: () => model.CanUseAdvanced);
        }
        Add(mpvTools.Items, "Command and property console...", "\uE756", model.RequestAdvancedConsoleCommand,
            enabled: () => model.CanUseAdvanced);

        moreSub.Items.Add(new MenuFlyoutSeparator());
        Add(moreSub.Items, "Settings", "\uE713", model.OpenSettingsCommand);
    }

    private async void ShareCurrentMedia()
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

    private static bool IsMpvToolAction(AdvancedPlaybackAction action) =>
        action.Group != "Video adjustments" &&
        action.Command is not ("cycle mute" or "set loop-file inf" or "set loop-file no" or "cycle aid" or "cycle sid" or "set sid auto" or "set sid no");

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
                Text = "Load external subtitle...",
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

    private void AddAudioTrackMenu(IList<MenuFlyoutItemBase> items)
    {
        object? previousAudio = null;
        updates.Add(() =>
        {
            if (!ReferenceEquals(previousAudio, model.AudioTracks))
            {
                previousAudio = model.AudioTracks;
                FillTracks(items, model.AudioTracks, model.SelectAudioTrackCommand);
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
        var audio = Submenu(items, "Audio track", "\uE8D6", () => model.CanSelectAudioTracks);
        var subtitles = Submenu(items, "Subtitles", "\uE7F0", () => model.CanUseAdvanced);
        AddAudioTrackMenu(audio.Items);
        AddSubtitleMenu(subtitles.Items);
    }

    private static void FillTracks(IList<MenuFlyoutItemBase> items, IReadOnlyList<PlaybackTrack> tracks, ICommand command, bool includeOff = true)
    {
        items.Clear();
        var group = Guid.NewGuid().ToString();
        if (includeOff)
        {
            items.Add(new RadioMenuFlyoutItem
            {
                Text = "Off", Icon = Icon("\uE711"), IsChecked = !tracks.Any(track => track.IsSelected),
                Command = command, CommandParameter = "no", GroupName = group
            });
        }
        foreach (var track in tracks)
            items.Add(new RadioMenuFlyoutItem
            {
                Text = track.Label, Icon = Icon("\uE8D6"), IsChecked = track.IsSelected,
                Command = command, CommandParameter = track.Id.ToString(CultureInfo.InvariantCulture),
                GroupName = group
            });
    }

    private void AddFit(IList<MenuFlyoutItemBase> items)
    {
        foreach (var (label, glyph, mode) in new[]
        {
            ("Fit to window", "\uE799", VideoFitMode.Fit), ("Zoom to fill", "\uE740", VideoFitMode.Fill),
            ("Zoom for height", "\uE74A", VideoFitMode.Height), ("Zoom for width", "\uE746", VideoFitMode.Width),
            ("Stretch to window", "\uE9A6", VideoFitMode.Stretch), ("100% rendered size", "\uE1D9", VideoFitMode.Original)
        })
            Radio(items, label, glyph, model.SelectVideoFitCommand, mode.ToString(), () => model.FitMode == mode);
    }

    private static FontIcon Icon(string glyph) => new() { Glyph = glyph };

    private void Add(IList<MenuFlyoutItemBase> items, string text, string glyph, ICommand? command = null,
        object? parameter = null, Func<bool>? enabled = null, Action<MenuFlyoutItem>? update = null,
        Func<bool>? visible = null, bool allowDisabled = false)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = Icon(glyph), Command = command, CommandParameter = parameter };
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
        Func<bool> isChecked, Func<bool> enabled, Func<bool> visible, bool allowDisabled = false)
    {
        var toggle = new ToggleMenuFlyoutItem { Text = text, Icon = glyph != null ? Icon(glyph) : null, Command = command };
        items.Add(toggle);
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

    private void Radio(IList<MenuFlyoutItemBase> items, string text, string? glyph, ICommand command, string parameter, Func<bool> selected)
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
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!Options.IsOpen && !Context.IsOpen && !Tracks.IsOpen &&
            args.PropertyName is nameof(PlayerViewModel.Position) or nameof(PlayerViewModel.Duration) or nameof(PlayerViewModel.Elapsed))
            return;
        Refresh();
    }
    private void Refresh() { foreach (var update in updates) update(); }
    public void Dispose() => model.PropertyChanged -= OnChanged;
}
