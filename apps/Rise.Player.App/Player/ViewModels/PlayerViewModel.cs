using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;
using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.System;
using Rise.App.Player.Extensions;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;
using Rise.Library;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;

using System.Threading.Tasks;

namespace Rise.App.Player;

public sealed record VideoSize(int Width, int Height);

public sealed partial class PlayerViewModel : ObservableObject, IDisposable, IContentHubHost
{
    private const int SeekBackSeconds = 10;
    private const int SeekForwardSeconds = 30;
    private const double ArrowSeekMilliseconds = 5000;
    private readonly IPlaybackService playback;
    private readonly IFilePicker picker;
    private readonly IClipboardImage clipboardImage;
    private readonly IFolderPicker folderPicker;
    private readonly IUiDispatcher dispatcher;
    private readonly PlaybackQueue queue = new();
    private readonly SnapshotService snapshots;
    public ObservableCollection<QueueItem> QueueItems { get; } = new();
    public ObservableCollection<QueueItem> QueueAlbumItems { get; } = new();
    private int folderScanVersion;
    public int LastNavigationDirection { get; private set; } = 1;
    private bool disposed;
    private bool isPickingFolder;
    private long lastEqualiserRevision;
    private bool chaptersLoaded;
    [ObservableProperty] public partial double[] ChapterPositions { get; set; } = Array.Empty<double>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChapters))]
    public partial IReadOnlyList<ChapterItem> Chapters { get; set; } = Array.Empty<ChapterItem>();

    public bool HasChapters => Chapters.Count > 0;

    public event EventHandler? StreamRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? BackdropChanged;
    public void NotifyBackdropChanged() => BackdropChanged?.Invoke(this, EventArgs.Empty);
    public event EventHandler? ControlsVisibilityChanged;
    public void NotifyControlsVisibilityChanged() => ControlsVisibilityChanged?.Invoke(this, EventArgs.Empty);

    // Raised once per opened video with its native (rotation-corrected) pixel size, for auto resize.
    public event EventHandler<VideoSize>? VideoSizeReady;
    public event EventHandler? FullScreenRequested;
    // Raised before playback starts so a player window is visible even when the content hub started it.
    public event EventHandler? PlayerWindowRequested;
    public event EventHandler? AdvancedConsoleRequested;
    public event EventHandler? VisualisationChanging;
    public event EventHandler? VisualisationChanged;
    public event EventHandler? PlaybackEnded;

    public void ApplyCrossfadeSettings()
    {
        if (playback is MpvPlaybackService mpvService)
            mpvService.CrossfadeSeconds = PlayerSettingsStore.Instance.LoadCrossfadeEnabled() ? PlayerSettingsStore.Instance.LoadCrossfadeSeconds() : 0;
    }

    // Starts libmpv in the background so the first open does not wait for it.
    public void WarmPlayback()
    {
        if (playback is MpvPlaybackService mpv) mpv.WarmUp();
    }

    // Loads every installed extension off the UI thread after startup, then refreshes bindings on the UI thread.
    public void LoadExtensionsInBackground()
    {
        ExtensionRegistry.EventRaised += OnExtensionEventRaised;
        _ = Task.Run(() =>
        {
            ExtensionStore.LoadInstalled();
            dispatcher.Enqueue(() =>
            {
                ApplyVisualiserState();
                RaiseExtensionState();
                ExtensionsReloaded?.Invoke();
            });
        });
    }

    // Events raised by extensions that the player acts on.
    private void OnExtensionEventRaised(string eventName, System.Text.Json.JsonElement? payload)
    {
        if (eventName == PlayerEvents.Seek && payload is { ValueKind: System.Text.Json.JsonValueKind.Object } seek
            && seek.TryGetProperty("positionMs", out var positionMs) && positionMs.TryGetDouble(out var ms))
            dispatcher.Enqueue(() => Seek(ms));
            else if (eventName == PlayerEvents.ShowVisualisation)
                dispatcher.Enqueue(OnShowVisualisationRequested);
            else if (eventName == PlayerEvents.ReopenAsAlbumArt)
                dispatcher.Enqueue(() => Run(OnReopenAsAlbumArtRequestedAsync));
    }

    // Raised on the UI thread once extensions have reloaded after an install or removal.
    public event Action? ExtensionsReloaded;

    // The element an extension attached to the sidebar slot. Null until one attaches.
    [ObservableProperty]
    public partial Microsoft.UI.Xaml.UIElement? SidebarElement { get; set; }

    // The element an extension attached to the homepage action slot. Null until one attaches.
    [ObservableProperty]
    public partial Microsoft.UI.Xaml.UIElement? HomeActionElement { get; set; }

    // Extensions load in the background, so they can be missing at construction. Subscribe to each one once it exists.
    private readonly HashSet<ExtensionHost> subscribedHosts = new();

    public void SubscribeExtensionViews()
    {
        foreach (var host in ExtensionRegistry.Hosts)
        {
            if (!subscribedHosts.Add(host)) continue;
            host.ViewAttached += OnViewAttached;
        }
    }

    private void OnViewAttached(string slot, Microsoft.UI.Xaml.UIElement element)
    {
        if (slot == PlayerEvents.SidebarSlotName) dispatcher.Enqueue(() => SidebarElement = element);
        else if (slot == PlayerEvents.HomeActionSlotName) dispatcher.Enqueue(() => HomeActionElement = element);
    }

    // Reloads every extension after an install or removal, so new extensions work without a restart.
    private void ReloadExtensionsAfterChangeInBackground() =>
        ExtensionLifecycle.ReloadProvidersInBackground(dispatcher, () =>
        {
            ApplyVisualiserState();
            RaiseExtensionState();
            ExtensionLifecycle.RefreshShellMenuInBackground();
            ExtensionsReloaded?.Invoke();
        });

    public PlayerViewModel(IPlaybackService playback, IFilePicker picker, IFolderPicker folderPicker, IUiDispatcher dispatcher, IClipboardImage clipboardImage)
    {
        this.playback = playback;
        this.picker = picker;
        this.folderPicker = folderPicker;
        this.dispatcher = dispatcher;
        this.clipboardImage = clipboardImage;
        snapshots = new SnapshotService(() => playback as IAdvancedPlaybackService, clipboardImage);
        playback.Failed += OnPlaybackFailed;
        if (playback is IPlaybackCompletionSource completion) completion.Completed += OnPlaybackCompleted;
        if (playback is MpvPlaybackService mpvOverlap)
        {
            mpvOverlap.TrackAdvanced += OnOverlapTrackAdvanced;
            mpvOverlap.VideoSizeChanged += OnVideoSizeChanged;
        }
        ExtensionHost.Services["player.writeWithPlaybackPaused"] = payload =>
            WriteWithPlaybackPausedAsync(PathOf(payload), () => ExtensionRegistry.InvokeFirst(ExtensionRegistry.SaveRequest, payload));
        ExtensionHost.Services[PlayerEvents.OpenMediaService] = _ => InvokeOnUiAsync(() => OpenFilesCommand.Execute(null));
        ExtensionHost.Services[PlayerEvents.AddMediaFoldersService] = _ => InvokeOnUiAsync(() => OpenFolderCommand.Execute(null));
        ExtensionHost.Services[PlayerEvents.OpenSettingsService] = _ => InvokeOnUiAsync(OpenSettings);
        var (savedVis, savedVisMode) = PlayerSettingsStore.Instance.LoadVisualisation();
        restoringSettings = true;
        try
        {
            Visualisation = savedVis;
            VisualiserMode = savedVisMode;
        }
        finally { restoringSettings = false; }
        ApplyVisualiserState();
        ApplyCrossfadeSettings();
        _ = RefreshEqualiserStatusAsync();
        _ = RefreshDiscAvailabilityAsync();
    }

    private bool restoringSettings;

    // Runs a UI command requested by an extension on the UI thread and returns straight away.
    private Task<System.Text.Json.JsonElement?> InvokeOnUiAsync(Action action)
    {
        dispatcher.Enqueue(action);
        return Task.FromResult<System.Text.Json.JsonElement?>(null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoVisibility))]
    [NotifyPropertyChangedFor(nameof(ArtworkVisibility))]
    [NotifyPropertyChangedFor(nameof(VisualiserBackdropVisibility))]
    [NotifyPropertyChangedFor(nameof(IsVisualising))]
    [NotifyPropertyChangedFor(nameof(IsVisualisationActive))]
    [NotifyPropertyChangedFor(nameof(IsImmersive))]
    [NotifyPropertyChangedFor(nameof(VideoControlsVisibility))]
    [NotifyPropertyChangedFor(nameof(NoMediaVisibility))]
    [NotifyPropertyChangedFor(nameof(CanVisualise))]
    [NotifyPropertyChangedFor(nameof(CanControl))]
    [NotifyPropertyChangedFor(nameof(CanSetVideoFit))]
    [NotifyPropertyChangedFor(nameof(CanFullScreen))]
    [NotifyPropertyChangedFor(nameof(CanOpenFileLocation))]
    [NotifyPropertyChangedFor(nameof(IsMusic))]
    [NotifyPropertyChangedFor(nameof(ShowQueueTabs))]
    [NotifyPropertyChangedFor(nameof(CanShowTracks))]
    [NotifyPropertyChangedFor(nameof(HasPrevious))]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    [NotifyPropertyChangedFor(nameof(CanShuffle))]
    [NotifyPropertyChangedFor(nameof(CanUseAdvanced))]
    [NotifyPropertyChangedFor(nameof(CanMute))]
    [NotifyPropertyChangedFor(nameof(CanRepeat))]
    [NotifyPropertyChangedFor(nameof(CanSelectAudioTracks))]
    [NotifyPropertyChangedFor(nameof(CanSelectSubtitleTracks))]
    public partial bool HasMedia { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanControl))]
    [NotifyPropertyChangedFor(nameof(CanVisualise))]
    [NotifyPropertyChangedFor(nameof(CanSetVideoFit))]
    [NotifyPropertyChangedFor(nameof(CanFullScreen))]
    [NotifyPropertyChangedFor(nameof(CanOpenFileLocation))]
    [NotifyPropertyChangedFor(nameof(IsMusic))]
    [NotifyPropertyChangedFor(nameof(CanShowTracks))]
    [NotifyPropertyChangedFor(nameof(HasPrevious))]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    [NotifyPropertyChangedFor(nameof(CanShuffle))]
    [NotifyPropertyChangedFor(nameof(CanUseAdvanced))]
    [NotifyPropertyChangedFor(nameof(CanMute))]
    [NotifyPropertyChangedFor(nameof(CanRepeat))]
    [NotifyPropertyChangedFor(nameof(CanSelectAudioTracks))]
    [NotifyPropertyChangedFor(nameof(CanSelectSubtitleTracks))]
    [NotifyPropertyChangedFor(nameof(CanOpenSource))]
    [NotifyPropertyChangedFor(nameof(BusyVisibility))]
    public partial bool IsBusy { get; set; }

    public bool CanOpenSource => !IsBusy;
    public Visibility NoMediaVisibility => (!HasMedia).ToVisibility();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyDisc))]
    public partial bool HasAudioCd { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyDisc))]
    public partial bool HasDvd { get; set; }
    public bool HasAnyDisc => HasAudioCd || HasDvd;
    private bool scanningDiscs;

    public async Task RefreshDiscAvailabilityAsync()
    {
        if (scanningDiscs || disposed) return;
        scanningDiscs = true;
        try
        {
            var hasOptical = await Task.Run(() => DiscHelper.GetOpticalDrives().Count > 0);
            dispatcher.Enqueue(() =>
            {
                if (disposed) return;
                HasAudioCd = hasOptical;
                HasDvd = hasOptical;
            });
        }
        // A failed optical drive probe means no disc is shown as available, which is the safe default.
        catch { }
        finally { scanningDiscs = false; }
    }
    public Visibility BusyVisibility => IsBusy.ToVisibility();

    [ObservableProperty] public partial string Error { get; set; } = "";
    [ObservableProperty] public partial string StatusMessage { get; set; } = "";

    [ObservableProperty] public partial bool RestartPending { get; set; }

    // Saved position offered to the user for the file that was just opened, in milliseconds. Zero when there is no offer.
    [ObservableProperty] public partial long ResumeOfferMs { get; set; }

    public void RequestRestart(string message)
    {
        StatusMessage = message;
        RestartPending = true;
    }

    public void AcceptResumeOffer()
    {
        var target = ResumeOfferMs;
        ResumeOfferMs = 0;
        if (target > 0) Seek(target);
    }

    public void DismissResumeOffer() => ResumeOfferMs = 0;

    // Streams have no stable position to return to, so they never resume.
    private void OfferOrResume(string path)
    {
        ResumeOfferMs = 0;
        pendingAutoResumeMs = 0;
        if (Properties?.IsStream == true) return;
        var saved = ResumeStore.Get(path);
        if (saved is not { } ms) return;
        if (ResumeStore.AutoResume)
            pendingAutoResumeMs = ms;
        else
            ResumeOfferMs = ms;
    }

    // Auto-resume waits until the file reports itself as seekable, which only happens after the first refresh.
    private long pendingAutoResumeMs;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoVisibility))]
    [NotifyPropertyChangedFor(nameof(ArtworkVisibility))]
    [NotifyPropertyChangedFor(nameof(VisualiserBackdropVisibility))]
    [NotifyPropertyChangedFor(nameof(IsVisualising))]
    [NotifyPropertyChangedFor(nameof(IsVisualisationActive))]
    [NotifyPropertyChangedFor(nameof(IsImmersive))]
    [NotifyPropertyChangedFor(nameof(VideoControlsVisibility))]
    [NotifyPropertyChangedFor(nameof(NoMediaVisibility))]
    [NotifyPropertyChangedFor(nameof(CanVisualise))]
    [NotifyPropertyChangedFor(nameof(CanSetVideoFit))]
    [NotifyPropertyChangedFor(nameof(CanFullScreen))]
    [NotifyPropertyChangedFor(nameof(CanOpenFileLocation))]
    [NotifyPropertyChangedFor(nameof(IsMusic))]
    [NotifyPropertyChangedFor(nameof(CanShowTracks))]
    [NotifyPropertyChangedFor(nameof(TrackArtistAlbum))]
    [NotifyPropertyChangedFor(nameof(FullTrackInfoSummary))]
    [NotifyPropertyChangedFor(nameof(CanUseAdvanced))]
    [NotifyPropertyChangedFor(nameof(CanMute))]
    [NotifyPropertyChangedFor(nameof(CanRepeat))]
    [NotifyPropertyChangedFor(nameof(CanSelectAudioTracks))]
    [NotifyPropertyChangedFor(nameof(CanSelectSubtitleTracks))]
    [NotifyPropertyChangedFor(nameof(ShowQueueTabs))]
    public partial MediaProperties? Properties { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    public partial string PlayPauseText { get; set; } = Strings.Get("Vm_Play.Text");
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    public partial bool IsPlaying { get; set; }
    [ObservableProperty] public partial bool CanSeek { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMute))]
    public partial bool CanSetVolume { get; set; }
    [ObservableProperty] public partial double Position { get; set; }
    [ObservableProperty] public partial double Duration { get; set; } = 1;

    // Overall playback progress 0..1, used by the chapter progress row under the seek slider.
    public double SeekProgress => Duration > 0 ? Math.Clamp(Position / Duration, 0, 1) : 0;

    partial void OnPositionChanged(double value)
    {
        OnPropertyChanged(nameof(SeekProgress));
        UpdateCurrentChapter(value);
    }

    // The chapter the playhead is currently inside: the last chapter starting at or before Position.
    [ObservableProperty] public partial ChapterItem? CurrentChapter { get; set; }

    private void UpdateCurrentChapter(double positionMs)
    {
        ChapterItem? current = null;
        foreach (var chapter in Chapters)
        {
            if (chapter.TimeMs > positionMs) break;
            current = chapter;
        }
        if (!Equals(CurrentChapter, current)) CurrentChapter = current;
        var intro = current is { EndMs: > 0 } c && IsIntroTitle(c.Title) && positionMs < c.EndMs ? c : null;
        if (!Equals(IntroChapter, intro))
        {
            IntroChapter = intro;
            OnPropertyChanged(nameof(SkipIntroVisibility));
        }
    }

    // Set only while playback is inside a chapter whose title marks it as an intro.
    public ChapterItem? IntroChapter { get; private set; }
    public Visibility SkipIntroVisibility => (IntroChapter != null).ToVisibility();

    private static bool IsIntroTitle(string title) =>
        title.Contains("intro", StringComparison.OrdinalIgnoreCase) || title.Contains("opening", StringComparison.OrdinalIgnoreCase);

    public void SkipIntro()
    {
        if (IntroChapter is { } intro) SeekToChapterAt(intro.EndMs);
    }
    partial void OnDurationChanged(double value) => OnPropertyChanged(nameof(SeekProgress));
    [ObservableProperty] public partial string Elapsed { get; set; } = "0:00 / 0:00";
    [ObservableProperty] public partial string CurrentTimeText { get; set; } = "0:00";
    [ObservableProperty] public partial string TotalTimeText { get; set; } = "0:00";
    [ObservableProperty] public partial string RemainingTimeText { get; set; } = "0:00";
    [ObservableProperty] public partial string LeftTimeText { get; set; } = "0:00";

    public string FullTrackInfoSummary => Properties == null ? "" : string.IsNullOrWhiteSpace(TrackArtistAlbum)
        ? Properties.Title
        : $"{Properties.Title} — {TrackArtistAlbum}";
    private int volume = PlayerSettingsStore.Instance.LoadVolume();
    // Upper slider bound: 100 plus the user's volume boost setting.
    public int MaxVolume => 100 + PlayerSettingsStore.Instance.LoadVolumeBoostPercent();
    public void ApplyVolumeBoost()
    {
        if (playback is MpvPlaybackService mpv) mpv.VolumeBoostPercent = PlayerSettingsStore.Instance.LoadVolumeBoostPercent();
        OnPropertyChanged(nameof(MaxVolume));
    }
    public int Volume
    {
        get => volume;
        set
        {
            if (!SetProperty(ref volume, value)) return;
            PlayerSettingsStore.Instance.SaveVolume(Math.Min(value, 100));
            OnPropertyChanged(nameof(MuteGlyph));
            Guard(() => { if (CanSetVolume) playback.Volume = Math.Clamp(value, 0, MaxVolume); });
            // Moving above zero while muted unmutes; dropping to zero mutes.
            if (value > 0 && IsMuted) SetMuted(false);
            else if (value <= 0 && !IsMuted) SetMuted(true);
        }
    }
    [ObservableProperty] public partial bool ShowProperties { get; set; }
    [ObservableProperty] public partial bool ShowQueue { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullScreenText))]
    [NotifyPropertyChangedFor(nameof(FullScreenGlyph))]
    public partial bool IsFullScreen { get; set; }
    [ObservableProperty] public partial string StreamAddress { get; set; } = "";
    [ObservableProperty] public partial string StreamError { get; set; } = "";
    [ObservableProperty] public partial string AdvancedCommand { get; set; } = "";
    [ObservableProperty] public partial string AdvancedProperty { get; set; } = "";
    [ObservableProperty] public partial string AdvancedValue { get; set; } = "";
    [ObservableProperty] public partial PlaybackRequirement AvailableFeatures { get; set; }
    public string FullScreenText => IsFullScreen ? Strings.Get("Vm_Exit_Fullscreen.Text") : Strings.Get("Vm_Fullscreen.Text");
    public string FullScreenGlyph => IsFullScreen ? "\uE73F" : "\uE740";
    [ObservableProperty] public partial string AdvancedOutput { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomedToFill))]
    [NotifyPropertyChangedFor(nameof(VideoFitText))]
    [NotifyPropertyChangedFor(nameof(VideoFitGlyph))]
    public partial VideoFitMode FitMode { get; set; }
    public bool IsZoomedToFill => FitMode == VideoFitMode.Fill;
    // Last aspect override chosen from the menu; "-1" means automatic.
    [ObservableProperty]
    public partial string AspectOverride { get; set; } = "-1";
    [ObservableProperty]
    public partial double VideoAspect { get; set; }
    public string VideoFitText => IsZoomedToFill ? Strings.Get("Vm_Original_Fit.Text") : Strings.Get("Vm_Zoom_To_Fill.Text");
    public string VideoFitGlyph => IsZoomedToFill ? "\uE9A6" : "\uE799";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MuteGlyph))]
    [NotifyPropertyChangedFor(nameof(MuteText))]
    public partial bool IsMuted { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRepeating))]
    [NotifyPropertyChangedFor(nameof(ShowRepeatOffSlash))]
    [NotifyPropertyChangedFor(nameof(RepeatGlyph))]
    [NotifyPropertyChangedFor(nameof(RepeatText))]
    [NotifyPropertyChangedFor(nameof(HasPrevious))]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    public partial RepeatMode RepeatMode { get; set; }
    [ObservableProperty] public partial double PlaybackSpeed { get; set; } = 1.0;
    [ObservableProperty] public partial bool IsPitchPreserved { get; set; } = true;
    [ObservableProperty] public partial SoundProfile SoundProfile { get; set; }
    [ObservableProperty] public partial bool IsEqualiserInstalled { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowShuffleOffSlash))]
    [NotifyPropertyChangedFor(nameof(HasPrevious))]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    public partial bool IsShuffling { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectAudioTracks))]
    public partial IReadOnlyList<PlaybackTrack> AudioTracks { get; set; } = Array.Empty<PlaybackTrack>();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectSubtitleTracks))]
    public partial IReadOnlyList<PlaybackTrack> SubtitleTracks { get; set; } = Array.Empty<PlaybackTrack>();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectVideoTracks))]
    public partial IReadOnlyList<PlaybackTrack> VideoTracks { get; set; } = Array.Empty<PlaybackTrack>();

    public string MuteGlyph => IsMuted ? "\uE74F" : Volume switch
    {
        <= 0 => "\uE992",
        <= 33 => "\uE993",
        <= 66 => "\uE994",
        _ => "\uE995"
    };
    public string MuteText => IsMuted ? Strings.Get("Vm_Unmute.Text") : Strings.Get("Vm_Mute.Text");
    public bool CanUseAdvanced => CanControl && playback is IAdvancedPlaybackService
        && Properties != null && !MediaSource.IsMidi(Properties.Path);
    public bool CanMute => CanUseAdvanced && CanSetVolume;
    public bool CanRepeat => CanControl;
    public bool IsRepeating => RepeatMode != RepeatMode.Off;
    public bool ShowRepeatOffSlash => !CanRepeat || !IsRepeating;
    public bool ShowShuffleOffSlash => !CanShuffle || !IsShuffling;
    public string RepeatGlyph => RepeatMode == RepeatMode.One ? "\uE8ED" : "\uE8EE";
    public string RepeatText => RepeatMode switch
    {
        RepeatMode.All => Strings.Get("Vm_Repeat_All.Text"),
        RepeatMode.One => Strings.Get("Vm_Repeat_One.Text"),
        _ => Strings.Get("Vm_Repeat_Off.Text")
    };
    public bool CanSelectAudioTracks => CanUseAdvanced && !IsVisualising && AudioTracks.Count > 0;
    public bool CanSelectSubtitleTracks => CanUseAdvanced && SubtitleTracks.Count > 0;
    public bool CanSelectVideoTracks => CanUseAdvanced && VideoTracks.Count > 1;
    public bool CanSetVideoFit => CanControl && Properties?.IsVideo == true;
    public bool CanFullScreen => CanControl;
    public bool CanShowTracks => CanUseAdvanced && Properties?.IsVideo == true;
    public bool IsMusic => HasMedia && Properties?.IsVideo != true;
    public string TrackArtistAlbum => Properties == null ? "" : string.Join(" • ", new[] { Properties.Artist, Properties.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

    // 360° view: only files whose metadata marks them as spherical enter this mode.
    public bool IsSphericalVideo => Properties?.IsSpherical == true;
    [ObservableProperty] internal partial SphericalView SphericalViewState { get; set; } = SphericalView.Default;

    public void LookAround(double yawDegrees, double pitchDegrees)
    {
        if (!IsSphericalVideo) return;
        SphericalViewState = SphericalViewState.Look(yawDegrees, pitchDegrees);
        ApplySphericalView();
    }

    public void ZoomSphericalView(double fovDegrees)
    {
        if (!IsSphericalVideo) return;
        SphericalViewState = SphericalViewState.Zoom(fovDegrees);
        ApplySphericalView();
    }

    public void ResetSphericalView()
    {
        if (!IsSphericalVideo) return;
        SphericalViewState = SphericalView.Default;
        ApplySphericalView();
    }

    private void ApplySphericalView()
    {
        if (playback is MpvPlaybackService mpv) mpv.SetSphericalView(IsSphericalVideo, SphericalViewState);
    }

    // The now-playing bar layout. "Default" is the built-in layout; "Custom" is the user's own, saved after every change.
    internal TransportLayoutPreset TransportPreset { get; private set; } = PlayerSettingsStore.Instance.LoadTransportPreset();
    internal TransportLayoutModel TransportLayout { get; private set; } = LoadTransportLayout(PlayerSettingsStore.Instance.LoadTransportPreset());
    internal bool TimeOnSeekBar { get; private set; } = PlayerSettingsStore.Instance.LoadTimeOnSeekBar();
    internal Visibility SeekTimeVisibility => TimeOnSeekBar.ToVisibility();
    internal event EventHandler? TransportLayoutChanged;

    private static TransportLayoutModel LoadTransportLayout(TransportLayoutPreset preset) =>
        preset == TransportLayoutPreset.Custom
            ? TransportLayoutModel.Parse(PlayerSettingsStore.Instance.LoadTransportLayout())
            : TransportLayoutModel.Default();

    // Moving any control makes the layout Custom, so the change is kept without a separate save step.
    internal void MoveTransportItem(TransportControl control, TransportSection section, int index)
    {
        TransportLayout.Move(control, section, index);
        TransportPreset = TransportLayoutPreset.Custom;
        PlayerSettingsStore.Instance.SaveTransportPreset(TransportPreset);
        PlayerSettingsStore.Instance.SaveTransportLayout(TransportLayout.Serialize());
        TransportLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SelectTransportPreset(TransportLayoutPreset preset)
    {
        if (preset == TransportPreset) return;
        TransportPreset = preset;
        TransportLayout = LoadTransportLayout(preset);
        PlayerSettingsStore.Instance.SaveTransportPreset(preset);
        TransportLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetTimeOnSeekBar(bool enabled)
    {
        if (enabled == TimeOnSeekBar) return;
        TimeOnSeekBar = enabled;
        OnPropertyChanged(nameof(SeekTimeVisibility));
        PlayerSettingsStore.Instance.SaveTimeOnSeekBar(enabled);
        TransportLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool ShuffleRepeatInQueue { get; private set; } = PlayerSettingsStore.Instance.LoadShuffleRepeatInQueue();

    internal void SetShuffleRepeatInQueue(bool enabled)
    {
        if (enabled == ShuffleRepeatInQueue) return;
        ShuffleRepeatInQueue = enabled;
        PlayerSettingsStore.Instance.SaveShuffleRepeatInQueue(enabled);
        TransportLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    // Pushes the background and palette options to the visualiser renderer, if one is loaded.
    private void ApplyVisualiserState()
    {
        if (!VisualiserExtensionLoaded) return;
        FrameRendererFacade.SetTransparentBackground(!VisualiserMode);
        FrameRendererFacade.SetUseAlbumArtColours(PlayerSettingsStore.Instance.LoadUseAlbumArtVisualiserColors());
        VisualiserPalette.Apply(Properties?.AlbumArt);
        FrameRendererFacade.SelectPreset();
    }

    public void RefreshVisualiserPalette()
    {
        if (!VisualiserExtensionLoaded) return;
        FrameRendererFacade.SetUseAlbumArtColours(PlayerSettingsStore.Instance.LoadUseAlbumArtVisualiserColors());
        VisualiserPalette.Apply(Properties?.AlbumArt);
    }

    [ObservableProperty] public partial bool ShowLyrics { get; set; }

    // Reported by the lyrics extension. The player only needs to know whether any lyric lines exist, to gate its controls.
    public bool HasLyrics { get; private set; }
    public bool IsLoadingLyrics { get; private set; }

    [RelayCommand]
    private void ToggleFullScreen()
    {
        if (CanFullScreen) FullScreenRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RequestStream()
    {
        if (IsBusy) return;
        StreamError = "";
        StreamRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task OpenStreamAsync()
    {
        StreamError = "";
        await GuardAsync(async () =>
        {
            var address = MediaSource.ValidateStream(StreamAddress);
            await OpenAsync(new[] { address });
            StreamError = Error;
        }, ex => StreamError = ex.Message);
    }

    [RelayCommand]
    private void RequestAdvancedConsole()
    {
        if (CanUseAdvanced) AdvancedConsoleRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ExecuteAdvancedInput() => RunAdvancedCommand(AdvancedCommand);
    [RelayCommand]
    private void ReadAdvancedInput() => QueryAdvancedProperty(AdvancedProperty.Trim());
    [RelayCommand]
    private void WriteAdvancedInput() => SetAdvancedProperty(AdvancedProperty.Trim(), AdvancedValue);
    [RelayCommand]
    private void QueryAdvancedCatalog(string name)
    {
        AdvancedProperty = name;
        QueryAdvancedProperty(name);
    }

    public bool CanRunAdvancedAction(AdvancedPlaybackAction action) => CanUseAdvanced
        && (AvailableFeatures & action.Requires) == action.Requires
        && !(IsVisualising && (action.Requires & PlaybackRequirement.MultipleAudio) != 0);

    [RelayCommand]
    private void RunAdvancedAction(AdvancedPlaybackAction action)
    {
        if (!CanRunAdvancedAction(action))
        {
            Error = Strings.Get("Vm_Action_Unavailable.Text");
            return;
        }
        if (action.Label.StartsWith("Action_Aspect_", StringComparison.Ordinal))
            AspectOverride = action.Command["set video-aspect-override ".Length..];
        RunAdvancedCommand(action.Command);
    }

    [RelayCommand]
    private void ToggleVideoFit()
    {
        if (!CanSetVideoFit) return;
        FitMode = FitMode == VideoFitMode.Fill ? VideoFitMode.Fit : VideoFitMode.Fill;
    }

    [RelayCommand]
    private void SelectVideoFit(string option)
    {
        if (!CanSetVideoFit) return;
        if (Enum.TryParse<VideoFitMode>(option, out var selected) && Enum.IsDefined(selected)) FitMode = selected;
        else Error = Strings.Format("Vm_Unknown_Video_Fit.Text", option);
    }

    [RelayCommand]
    private void ToggleMute()
    {
        if (!CanMute) return;
        UseAdvanced(service =>
        {
            var muted = IsMpvEnabled(service.ReadProperty("mute"));
            service.WriteProperty("mute", muted ? "no" : "yes");
            Refresh();
        });
    }

    private void SetMuted(bool muted)
    {
        if (!CanMute || IsMuted == muted) return;
        UseAdvanced(service =>
        {
            service.WriteProperty("mute", muted ? "yes" : "no");
            IsMuted = muted;
        });
    }

    [RelayCommand]
    private void SelectSpeed(string option)
    {
        if (!CanUseAdvanced) return;
        if (!double.TryParse(option, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) || speed <= 0) return;
        UseAdvanced(service =>
        {
            service.WriteProperty("speed", speed.ToString("0.##", CultureInfo.InvariantCulture));
            PlaybackSpeed = speed;
        });
    }

    [RelayCommand]
    private void TogglePreservePitch()
    {
        var next = !IsPitchPreserved;
        if (CanUseAdvanced)
        {
            UseAdvanced(service =>
            {
                var preserved = IsMpvEnabled(service.ReadProperty("audio-pitch-correction"));
                next = !preserved;
                service.WriteProperty("audio-pitch-correction", next ? "yes" : "no");
            });
        }
        IsPitchPreserved = next;
    }

    public async Task RefreshEqualiserStatusAsync()
    {
        try
        {
            var installed = await EqualiserBridge.IsInstalledAsync();
            dispatcher.Enqueue(() =>
            {
                if (!disposed) IsEqualiserInstalled = installed;
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Equaliser status check failed: {ex}");
        }
    }

    [RelayCommand]
    private async Task OpenEqualiserAsync()
    {
        if (!IsEqualiserInstalled) return;
        await EqualiserBridge.LaunchAsync();
    }

    [RelayCommand]
    private static async Task InstallEqualiserAsync()
    {
        await Windows.System.Launcher.LaunchUriAsync(new Uri(EqualiserBridge.ReleasesUrl));
    }

    [RelayCommand]
    private void SelectSoundProfile(string option)
    {
        if (!Enum.TryParse<SoundProfile>(option, out var profile) || !Enum.IsDefined(profile)) return;
        var state = new EqualiserState
        {
            Enabled = profile != SoundProfile.Off,
            Profile = profile.ToString(),
            Bands = EqualiserBridge.GetPresetBands(profile)
        };
        EqualiserBridge.WriteState(state);
        lastEqualiserRevision = state.Revision;
        SoundProfile = profile;
        if (CanUseAdvanced)
        {
            var filter = EqualiserBridge.BuildMpvFilter(state);
            UseAdvanced(service => service.WriteProperty("af", filter));
        }
    }

    [RelayCommand]
    private void ToggleRepeat()
    {
        if (!CanRepeat) return;
        RepeatMode = RepeatMode switch
        {
            RepeatMode.Off => queue.HasMultiple ? RepeatMode.All : RepeatMode.One,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
        if (CanUseAdvanced)
        {
            UseAdvanced(service =>
            {
                service.WriteProperty("loop-file", RepeatMode == RepeatMode.One ? "inf" : "no");
                Refresh();
            });
        }
        NotifyNavigation();
    }

    [RelayCommand]
    private void ToggleShuffle()
    {
        if (!CanShuffle) return;
        IsShuffling = !IsShuffling;
        if (IsShuffling) queue.RebuildShuffle(queue.Index);
        QueueShuffleChanging?.Invoke(this, EventArgs.Empty);
        RebuildQueueItems();
        NotifyNavigation();
    }

    [RelayCommand]
    private void SelectAudioTrack(string option) => SelectTrack(option, AudioTracks, "aid", CanSelectAudioTracks);

    [RelayCommand]
    private void SelectSubtitleTrack(string option) => SelectTrack(option, SubtitleTracks, "sid", CanSelectSubtitleTracks);

    [RelayCommand]
    private void SelectSecondarySubtitleTrack(string option) =>
        SelectTrack(option, SubtitleTracks, "secondary-sid", CanSelectSubtitleTracks);

    [RelayCommand]
    private void SelectVideoTrack(string option) => SelectTrack(option, VideoTracks, "vid", CanSelectVideoTracks);

    private void SelectTrack(string option, IReadOnlyList<PlaybackTrack> tracks, string property, bool available)
    {
        if (!available) return;
        if (option != "no" && (!int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !tracks.Any(track => track.Id == id)))
        {
            Error = Strings.Get("Vm_Track_No_Longer_Available.Text");
            return;
        }
        UseAdvanced(service =>
        {
            service.WriteProperty(property, option);
            // Keep mpv's own subtitle drawing off, so the overlay is the only renderer.
            service.WriteProperty("sub-visibility", PlayerSettings.SubtitleStyle.MpvVisibility);
            Refresh();
        });
    }

    private static bool IsMpvEnabled(string value) => value != "no" && value != "0" && value.Length != 0;

    // sub-text is unavailable whenever no cue is showing, so a failed read means no text.
    private static string ReadOptionalProperty(IAdvancedPlaybackService service, string name)
    {
        try { return service.ReadProperty(name); }
        catch (InvalidOperationException) { return string.Empty; }
    }

    public void RunAdvancedCommand(string command) => UseAdvanced(service =>
    {
        service.ExecuteCommand(command);
        AdvancedOutput = Strings.Get("Vm_Command_Sent.Text");
        Refresh();
    });

    public void QueryAdvancedProperty(string name) => UseAdvanced(service => AdvancedOutput = service.ReadProperty(name));

    // Subtitle and audio timing offsets, in seconds, as mpv's sub-delay and audio-delay.
    public double ReadTrackDelay(string property)
    {
        double value = 0;
        UseAdvanced(service =>
        {
            if (double.TryParse(service.ReadProperty(property), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
                value = parsed;
        });
        return value;
    }

    public void WriteTrackDelay(string property, double seconds) => UseAdvanced(service =>
        service.WriteProperty(property, seconds.ToString("0.###", CultureInfo.InvariantCulture)));
    public void SetAdvancedProperty(string name, string value) => UseAdvanced(service =>
    {
        service.WriteProperty(name, value);
        AdvancedOutput = $"{name} = {service.ReadProperty(name)}";
        Refresh();
    });

    // Video colour adjustments are mpv integers in the range -100..100.
    // Video enhancements are applied as a vf chain (eq, yadif) plus the deband option.
    // They don't depend on the advanced-mode gate.
    private bool CanUseVideoEnhancements => CanControl && playback is IAdvancedPlaybackService;

    private readonly Dictionary<string, double> videoAdjustments = new()
    {
        ["brightness"] = 0, ["contrast"] = 0, ["saturation"] = 0, ["gamma"] = 0, ["hue"] = 0
    };
    private bool videoDeinterlace;
    private bool videoDeband;
    private string appliedVideoChain = string.Empty;
    private bool appliedVideoDeband;

    public double ReadVideoAdjustment(string name) => videoAdjustments.GetValueOrDefault(name);

    public void WriteVideoAdjustment(string name, double value)
    {
        videoAdjustments[name] = value;
        ApplyVideoEnhancements();
    }

    public void SetVideoAdjustmentValue(string name, double value) => videoAdjustments[name] = value;

    public void ApplyVideoEnhancementsNow() => ApplyVideoEnhancements();

    public void SetVideoFlag(string name, bool enabled)
    {
        if (name == "deinterlace") videoDeinterlace = enabled;
        else if (name == "deband") videoDeband = enabled;
        ApplyVideoEnhancements();
    }

    public bool ReadVideoFlag(string name) => name switch
    {
        "deinterlace" => videoDeinterlace,
        "deband" => videoDeband,
        _ => false
    };

    private void ApplyVideoEnhancements()
    {
        if (!CanUseVideoEnhancements) return;
        var filters = new List<string>();
        var eq = string.Join(":", videoAdjustments.Where(pair => pair.Value != 0)
            .Select(pair => $"{pair.Key}={pair.Value.ToString("0.00", CultureInfo.InvariantCulture)}"));
        if (eq.Length > 0) filters.Add($"eq={eq}");
        if (videoDeinterlace) filters.Add("yadif");
        var chain = string.Join(",", filters);
        if (chain == appliedVideoChain && videoDeband == appliedVideoDeband) return;
        // Nothing enabled and nothing applied yet: leave mpv's filter chain untouched.
        if (chain.Length == 0 && !videoDeband && appliedVideoChain.Length == 0) return;
        UseVideoEnhancements(service =>
        {
            service.WriteProperty("vf", chain);
            service.WriteProperty("deband", videoDeband ? "yes" : "no");
            appliedVideoChain = chain;
            appliedVideoDeband = videoDeband;
        });
    }

    private void UseVideoEnhancements(Action<IAdvancedPlaybackService> action)
    {
        Guard(() => action((IAdvancedPlaybackService)playback));
    }

    [RelayCommand]
    private void ClearAbLoop() => UseAdvanced(service =>
    {
        service.WriteProperty("ab-loop-a", "no");
        service.WriteProperty("ab-loop-b", "no");
        AdvancedOutput = Strings.Get("Vm_AB_Loop_Cleared.Text");
    });

    private void UseAdvanced(Action<IAdvancedPlaybackService> action)
    {
        if (!CanUseAdvanced)
        {
            Error = Strings.Get("Vm_Open_Non_Midi.Text");
            return;
        }
        Error = "";
        Guard(() => action((IAdvancedPlaybackService)playback), ex => AdvancedOutput = ex.Message);
    }

    public IReadOnlyList<AudioDeviceInfo> GetAudioDevices()
    {
        if (playback is not IAdvancedPlaybackService service) return [];
        try { return service.GetAudioDevices(); }
        catch (Exception) { return []; }
    }

    public void SetAudioDevice(string device)
    {
        if (playback is not IAdvancedPlaybackService service || device.Length == 0) return;
        Guard(() => service.WriteProperty("audio-device", device), ex => Error = ex.Message);
    }

    public void ApplySubtitleStyle()
    {
        if (!CanUseAdvanced) return;
        var style = PlayerSettingsStore.Instance.LoadSubtitleStyle();
        CurrentSubtitleStyle = style;
        UseAdvanced(service =>
        {
            foreach (var (name, value) in style.ToMpvProperties())
                service.WriteProperty(name, value);
            service.WriteProperty("sub-visibility", PlayerSettings.SubtitleStyle.MpvVisibility);
        });
    }

    private PlayerSettings.SubtitleStyle? currentSubtitleStyle;

    internal PlayerSettings.SubtitleStyle CurrentSubtitleStyle
    {
        get => currentSubtitleStyle ??= PlayerSettingsStore.Instance.LoadSubtitleStyle();
        private set { currentSubtitleStyle = value; OnPropertyChanged(); }
    }

    private string subtitleText = "";

    // Current subtitle cue, read from mpv each refresh and drawn by the WinUI overlay.
    public string SubtitleText
    {
        get => subtitleText;
        private set
        {
            if (subtitleText == value) return;
            subtitleText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SubtitleVisibility));
        }
    }

    private string secondarySubtitleText = "";

    // Secondary cue, drawn above the primary one in the same overlay.
    public string SecondarySubtitleText
    {
        get => secondarySubtitleText;
        private set
        {
            if (secondarySubtitleText == value) return;
            secondarySubtitleText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SubtitleVisibility));
            OnPropertyChanged(nameof(SecondarySubtitleVisibility));
        }
    }

    public Visibility SubtitleVisibility => (SubtitleText.Length > 0 || SecondarySubtitleText.Length > 0).ToVisibility();
    public Visibility SecondarySubtitleVisibility => (SecondarySubtitleText.Length > 0).ToVisibility();

    public Visibility VideoVisibility => (HasMedia && (Properties?.IsVideo == true || UsesVisualisation)).ToVisibility();
    public Visibility ArtworkVisibility => (HasMedia && Properties?.IsVideo != true && (!UsesVisualisation || !VisualiserMode)).ToVisibility();
    public Visibility VisualiserBackdropVisibility => (HasMedia && Properties?.IsVideo != true && UsesVisualisation && !VisualiserMode).ToVisibility();
    public string PlayPauseGlyph => IsPlaying ? "\uE62E" : "\uF5B0";
    public bool CanControl => HasMedia && !IsBusy;
    public bool HasMultipleFiles => HasMedia && queue.HasMultiple;

    // Up Next / Album tabs only apply to music; video queues show a single list.
    public bool ShowQueueTabs => IsMusic;

    private bool queueAlbumTabSelected;
    public bool QueueAlbumTabSelected
    {
        get => queueAlbumTabSelected && ShowQueueTabs;
        set
        {
            if (queueAlbumTabSelected == value) return;
            queueAlbumTabSelected = value;
            OnPropertyChanged(nameof(QueueAlbumTabSelected));
            OnPropertyChanged(nameof(QueueItemsSource));
            OnPropertyChanged(nameof(QueueEmptyVisible));
        }
    }

    public System.Collections.IEnumerable QueueItemsSource => QueueAlbumTabSelected ? QueueAlbumItems : QueueItems;
    public bool QueueEmptyVisible => QueueAlbumTabSelected && QueueAlbumItems.Count == 0;

    public bool CanShuffle => CanControl && queue.HasMultiple;
    public bool HasPrevious => CanControl && queue.HasMultiple && (RepeatMode == RepeatMode.All || (IsShuffling ? queue.ShufflePosition > 0 : queue.Index > 0));
    public bool HasNext => CanControl && queue.HasMultiple && (RepeatMode == RepeatMode.All || (IsShuffling ? queue.ShufflePosition + 1 < queue.ShuffleCount : queue.Index + 1 < queue.Count));
    private bool SupportsVisualisation => playback is IVisualisationPlaybackService && Properties is { IsVideo: false }
        && !MediaSource.IsMidi(Properties.Path);
    private bool UsesVisualisation => SupportsVisualisation && EffectiveVisualisation != AudioVisualisation.AlbumArt;

    // Without the visualiser extension, every visualisation falls back to album art.
    public AudioVisualisation EffectiveVisualisation =>
        VisualiserExtensionLoaded ? Visualisation : AudioVisualisation.AlbumArt;
    public bool IsVisualisationActive => HasMedia && UsesVisualisation;
    public bool IsVisualising => HasMedia && UsesVisualisation && VisualiserMode;
    public bool IsImmersive => HasMedia && (Properties?.IsVideo == true || UsesVisualisation);
    public bool EffectiveTransparentVisualiserBackground => !VisualiserMode;
    public bool UsesDarkVisualiserOverlay => HasMedia && UsesVisualisation && VisualiserMode;
    public bool CanOpenFileLocation => HasMedia && queue.Count > 0
        && !MediaSource.IsStream(queue.Current) && !MediaSource.IsDisc(queue.Current) && File.Exists(queue.Current);

    // Local file path for shell actions such as Open with; only meaningful when CanOpenFileLocation is true.
    public string CurrentFilePath => queue.Current;

    [RelayCommand]
    private void OpenFileLocation()
    {
        if (!CanOpenFileLocation) return;
        Guard(() => ShellLauncher.RevealInExplorer(queue.Current));
    }

    public Visibility VideoControlsVisibility => (HasMedia && Properties?.IsVideo == true).ToVisibility();
    public bool VisualiserExtensionLoaded => ExtensionRegistry.Handles(VisualiserRequests.Draw);

    public bool CanVisualise => CanControl && SupportsVisualisation && VisualiserExtensionLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoVisibility))]
    [NotifyPropertyChangedFor(nameof(ArtworkVisibility))]
    [NotifyPropertyChangedFor(nameof(VisualiserBackdropVisibility))]
    [NotifyPropertyChangedFor(nameof(IsVisualising))]
    [NotifyPropertyChangedFor(nameof(IsVisualisationActive))]
    [NotifyPropertyChangedFor(nameof(IsImmersive))]
    [NotifyPropertyChangedFor(nameof(EffectiveTransparentVisualiserBackground))]
    [NotifyPropertyChangedFor(nameof(UsesDarkVisualiserOverlay))]
    public partial bool VisualiserMode { get; set; }

    partial void OnVisualiserModeChanged(bool value)
    {
        if (restoringSettings) return;
        FrameRendererFacade.SetTransparentBackground(!value);
        PlayerSettingsStore.Instance.SaveVisualisation(Visualisation, value);
    }

    [RelayCommand]
    private void ToggleVisualiserMode() => VisualiserMode = !VisualiserMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoVisibility))]
    [NotifyPropertyChangedFor(nameof(ArtworkVisibility))]
    [NotifyPropertyChangedFor(nameof(VisualiserBackdropVisibility))]
    [NotifyPropertyChangedFor(nameof(IsVisualising))]
    [NotifyPropertyChangedFor(nameof(IsVisualisationActive))]
    [NotifyPropertyChangedFor(nameof(IsImmersive))]
    [NotifyPropertyChangedFor(nameof(UsesDarkVisualiserOverlay))]
    [NotifyPropertyChangedFor(nameof(CanSelectAudioTracks))]
    public partial AudioVisualisation Visualisation { get; set; }

    partial void OnVisualisationChanged(AudioVisualisation value)
    {
        if (!restoringSettings) PlayerSettingsStore.Instance.SaveVisualisation(value, VisualiserMode);
    }

    [RelayCommand]
    private Task ChangeVisualisationAsync(string option)
    {
        if (Enum.TryParse<AudioVisualisation>(option, out var selected) && Enum.IsDefined(selected))
            return SelectVisualisationAsync(selected);
        Error = Strings.Format("Vm_Unknown_Audio_Display.Text", option);
        return Task.CompletedTask;
    }

    public async Task SelectVisualisationAsync(AudioVisualisation selected)
    {
        if (selected == Visualisation) return;
        if (!Enum.IsDefined(selected)) throw new ArgumentOutOfRangeException(nameof(selected));
        if (!CanVisualise)
        {
            Visualisation = selected;
            return;
        }
        IsBusy = true;
        Error = "";
        VisualisationChanging?.Invoke(this, EventArgs.Empty);
        await Task.Delay(160);
        try
        {
            var state = playback.GetState();
            Properties = await ((IVisualisationPlaybackService)playback).OpenAsync(Properties!.Path, selected,
                state.IsSeekable ? state.Position : 0, !state.IsPlaying);
            Visualisation = selected;
            if (!string.IsNullOrEmpty(Properties.ArtworkError)) Error = Properties.ArtworkError;
        }
        catch (Exception ex)
        {
            HasMedia = false;
            Properties = null;
            Report(ex);
        }
        finally
        {
            IsBusy = false;
            Refresh();
            VisualisationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // The imported external preset (.milk / .avs), or null when none is stored.
    public (string Name, string Extension)? CustomVisualiser { get; private set; }

    public bool HasCustomVisualiser => CustomVisualiser is not null;

    private void RefreshCustomVisualiser()
    {
        CustomVisualiser = FrameRendererFacade.PresetInfo();
        OnPropertyChanged(nameof(CustomVisualiser));
        OnPropertyChanged(nameof(HasCustomVisualiser));
    }

    [RelayCommand]
    private async Task AddCustomVisualiserAsync()
    {
        Debug.WriteLine("AddCustomVisualiserAsync: requesting visualiser.addPreset");
        bool added;
        try
        {
            added = await FrameRendererFacade.AddPresetAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"AddCustomVisualiserAsync: failed {ex}");
            throw;
        }
        Debug.WriteLine($"AddCustomVisualiserAsync: added={added}");
        if (!added) return;
        RefreshCustomVisualiser();
        await SelectVisualisationAsync(AudioVisualisation.Custom);
    }

    [RelayCommand]
    private async Task SelectCustomVisualiserAsync()
    {
        if (!FrameRendererFacade.SelectPreset()) return;
        await SelectVisualisationAsync(AudioVisualisation.Custom);
    }

    // The visualiser extension raises this after choosing a preset, so the player switches to the custom view.
    private void OnShowVisualisationRequested() => Run(async () =>
    {
        if (Visualisation != AudioVisualisation.Custom)
            await SelectVisualisationAsync(AudioVisualisation.Custom);
        else
            Refresh();
    });

    public event EventHandler<bool>? WaitForDiscRequested;

    internal Task PlayDiscDriveAsync(bool dvd, string driveName) =>
        OpenAsync(new[] { DiscHelper.BuildDiscUri(dvd ? DiscHelper.DiscKind.Dvd : DiscHelper.DiscKind.AudioCd, driveName) });

    internal Task PlayDiscDriveAsync(DiscHelper.DiscKind kind, string driveName) =>
        OpenAsync(new[] { DiscHelper.BuildDiscUri(kind, driveName) });

    private Task OpenDiscAsync(bool dvd)
    {
        if (IsBusy) return Task.CompletedTask;
        Error = "";
        var drive = DiscHelper.FindReadyDrive(dvd);
        if (drive != null)
        {
            var kind = !dvd ? DiscHelper.DiscKind.AudioCd
                : DiscHelper.IsBluRay(drive) ? DiscHelper.DiscKind.BluRay : DiscHelper.DiscKind.Dvd;
            return PlayDiscDriveAsync(kind, drive.Name);
        }

        if (DiscHelper.GetOpticalDrives().Count > 0)
            WaitForDiscRequested?.Invoke(this, dvd);
        else
            Error = Strings.Get("Vm_No_Optical_Drive.Text");
        return Task.CompletedTask;
    }

    // Polls for a ready drive without blocking the UI thread. Returns the drive name, or null if none appeared.
    internal static Task<string?> FindReadyDriveNameAsync(bool dvd) =>
        Task.Run(() => DiscHelper.FindReadyDrive(dvd)?.Name);

    [RelayCommand]
    private Task OpenAudioCdAsync() => OpenDiscAsync(dvd: false);

    [RelayCommand]
    private Task OpenDvdAsync() => OpenDiscAsync(dvd: true);

    [RelayCommand]
    private async Task OpenFilesAsync()
    {
        if (IsBusy) return;
        await GuardAsync(async () =>
        {
            var selected = await picker.PickAsync();
            if (selected.Count > 0) await OpenAsync(selected);
        });
    }

    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        if (disposed || IsBusy || isPickingFolder) return;
        isPickingFolder = true;
        Error = "";
        try
        {
            var selected = await folderPicker.PickAsync();
            if (!disposed && selected.Count > 0) await OpenAsync(selected);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            Error = Strings.Format("Vm_Unable_Open_Folder.Text", ex.Message);
        }
        finally { isPickingFolder = false; }
    }

    public ObservableCollection<string> MusicLibraryFolders { get; } = new(PlayerSettingsStore.Instance.LoadMusicLibraryFolders());

    public ObservableCollection<string> VideoLibraryFolders { get; } = new(PlayerSettingsStore.Instance.LoadVideoLibraryFolders());

    // Summary shown on the single library locations expander: folders, then songs and videos in the index.
    public string LibrarySummary
    {
        get
        {
            var locations = MusicLibraryFolders.Concat(VideoLibraryFolders).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var items = LibraryIndexer.Items;
            var videos = items.Count(LibraryHubRules.IsVideo);
            var songs = items.Count - videos;
            return LibraryFolderHelper.GetLocationSummary(locations, songs, videos);
        }
    }

    private LibraryIndexer? libraryIndexer;

    public LibraryIndexer LibraryIndexer => libraryIndexer ??= CreateLibraryIndexer();

    private LibraryIndexer CreateLibraryIndexer()
    {
        var indexer = new LibraryIndexer(
            Path.Combine(ApplicationData.Current.LocalFolder.Path, "library-index.json"),
            MediaFormats.Extensions);
        indexer.IndexingFailed += OnLibraryIndexingFailed;
        return indexer;
    }

    public async Task RefreshLibraryIndexAsync()
    {
        var folders = MusicLibraryFolders.Concat(VideoLibraryFolders).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        await GuardAsync(async () =>
        {
            await LibraryIndexer.RefreshAsync(folders);
            LibraryIndexer.StartWatching(folders);
        }, ex => Error = Strings.Format("Vm_Library_Index_Failed.Text", ex.Message));
    }

    private void OnLibraryIndexingFailed(object? sender, Exception ex) =>
        dispatcher.Enqueue(() => { if (!disposed) Error = Strings.Format("Vm_Library_Index_Failed.Text", ex.Message); });

    // Loads the saved index and only scans when there is none yet. After that, the folder watchers trigger rescans.
    public async Task EnsureLibraryIndexAsync()
    {
        var folders = MusicLibraryFolders.Concat(VideoLibraryFolders).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        await GuardAsync(async () =>
        {
            await LibraryIndexer.LoadAsync();
            if (LibraryIndexer.LastIndexed is null) await LibraryIndexer.RefreshAsync(folders);
            LibraryIndexer.StartWatching(folders);
        }, ex => Error = Strings.Format("Vm_Library_Index_Failed.Text", ex.Message));
    }

    [RelayCommand]
    private async Task AddMusicFolderAsync() => await AddLibraryFolderAsync(MusicLibraryFolders, PlayerSettingsStore.Instance.SaveMusicLibraryFolders);

    [RelayCommand]
    private async Task AddVideoFolderAsync() => await AddLibraryFolderAsync(VideoLibraryFolders, PlayerSettingsStore.Instance.SaveVideoLibraryFolders);

    // One add button for all media. The indexer treats each file by extension, so a single list is enough.
    [RelayCommand]
    private async Task AddFolderAsync() => await AddLibraryFolderAsync(MusicLibraryFolders, PlayerSettingsStore.Instance.SaveMusicLibraryFolders, VideoLibraryFolders);

    [RelayCommand]
    private async Task RemoveMusicFolder(string? path) => await RemoveLibraryFolderAsync(MusicLibraryFolders, path, PlayerSettingsStore.Instance.SaveMusicLibraryFolders);

    [RelayCommand]
    private async Task RemoveVideoFolder(string? path) => await RemoveLibraryFolderAsync(VideoLibraryFolders, path, PlayerSettingsStore.Instance.SaveVideoLibraryFolders);

    private async Task AddLibraryFolderAsync(ObservableCollection<string> folders, Action<List<string>> save, ObservableCollection<string>? otherFolders = null)
    {
        if (disposed || isPickingFolder) return;
        isPickingFolder = true;
        Error = "";
        try
        {
            var selected = await folderPicker.PickFolderPathAsync();
            if (disposed) return;
            if (selected is not null
                && !folders.Contains(selected, StringComparer.OrdinalIgnoreCase)
                && (otherFolders is null || !otherFolders.Contains(selected, StringComparer.OrdinalIgnoreCase)))
            {
                folders.Add(selected);
                save(folders.ToList());
                await RefreshLibraryIndexAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            Error = Strings.Format("Vm_Unable_Open_Folder.Text", ex.Message);
        }
        finally { isPickingFolder = false; }
    }

    private async Task RemoveLibraryFolderAsync(ObservableCollection<string> folders, string? path, Action<List<string>> save)
    {
        if (string.IsNullOrEmpty(path)) return;
        folders.Remove(path);
        save(folders.ToList());
        await RefreshLibraryIndexAsync();
    }

    public async Task OpenAsync(IEnumerable<string> paths, bool scanFolder = true)
    {
        if (disposed) return;
        if (IsBusy)
        {
            Error = Strings.Get("Vm_Another_File_Opening.Text");
            return;
        }
        var selected = paths.ToArray();
        if (selected.Length == 0)
        {
            Error = Strings.Get("Vm_No_Media_Supplied.Text");
            return;
        }
        var unsupported = selected.FirstOrDefault(path => !MediaSource.IsSupported(path));
        if (unsupported != null)
        {
            Error = Strings.Get("Vm_Unsupported_Source.Text");
            return;
        }
        try
        {
            selected = selected.Select(path => MediaSource.IsStream(path) ? MediaSource.ValidateStream(path) : path).ToArray();
        }
        catch (ArgumentException ex) { Report(ex); return; }
        var scanFolderTarget = scanFolder
            && selected.Length == 1 && !MediaSource.IsStream(selected[0]) && !MediaSource.IsDisc(selected[0])
            ? selected[0]
            : null;
        var scanToken = ++folderScanVersion;
        queue.Replace(selected, 0);
        ApplyQueueReplacement();
        RebuildQueueItems();
        PlayerWindowRequested?.Invoke(this, EventArgs.Empty);
        await OpenCurrentAsync();
        if (scanFolderTarget != null && !disposed)
            _ = ScanFolderInBackgroundAsync(scanFolderTarget, scanToken);
    }

    public Task OpenShuffledAsync(IEnumerable<string> paths)
    {
        if (disposed) return Task.CompletedTask;
        IsShuffling = true;
        return OpenAsync(paths, scanFolder: false);
    }

    private async Task ScanFolderInBackgroundAsync(string targetFile, int scanToken)
    {
        var dir = Path.GetDirectoryName(targetFile);
        if (string.IsNullOrWhiteSpace(dir)) return;

        var folderFiles = await Task.Run(() =>
        {
            try
            {
                return Directory.EnumerateFiles(dir)
                    .Where(MediaFormats.IsSupported)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch { return Array.Empty<string>(); }
        });

        if (disposed || scanToken != folderScanVersion || folderFiles.Length <= 1) return;
        if (queue.Count != 1 || !string.Equals(queue.Files[0], targetFile, StringComparison.OrdinalIgnoreCase)) return;

        var foundIndex = Array.FindIndex(folderFiles, p => string.Equals(p, targetFile, StringComparison.OrdinalIgnoreCase));
        if (foundIndex < 0) return;

        queue.Replace(folderFiles, foundIndex);
        if (IsShuffling) queue.RebuildShuffle(foundIndex);
        RebuildQueueItems();
        NotifyNavigation();
    }

    private async Task OpenCurrentAsync()
    {
        IsBusy = true;
        Error = "";
        ShowProperties = false;
        if (MediaSource.IsYouTube(queue.Current) && !YtDlp.IsInstalled())
        {
            HasMedia = false;
            Properties = null;
            Error = Strings.Get("Vm_YtDlp_Missing.Text");
            SyncCurrentQueueItem();
            NotifyNavigation();
            IsBusy = false;
            return;
        }
        try
        {
            Properties = playback is IVisualisationPlaybackService visualPlayback
                ? await visualPlayback.OpenAsync(queue.Current, EffectiveVisualisation)
                : await playback.OpenAsync(queue.Current);
            if (disposed) return;
            HasMedia = true;
            RecentlyPlayedStore.Record(Properties);
            RefreshRecentlyPlayed();
            if (!string.IsNullOrEmpty(Properties.ArtworkError)) Error = Properties.ArtworkError;
            OfferOrResume(queue.Current);
            CanSetVolume = playback.CanSetVolume;
            if (CanSetVolume) ApplyVolumeBoost();
            if (CanSetVolume) playback.Volume = Volume;
            ApplySubtitleStyle();
            if (CanUseAdvanced)
            {
                // The equaliser state file is read off the UI thread; only the profile is applied here.
                var advanced = (IAdvancedPlaybackService)playback;
                var repeatOne = RepeatMode == RepeatMode.One;
                var eqState = await Task.Run(EqualiserBridge.ReadState);
                lastEqualiserRevision = eqState.Revision;
                if (Enum.TryParse<SoundProfile>(eqState.Profile, out var syncedProfile) && Enum.IsDefined(syncedProfile))
                    SoundProfile = syncedProfile;
                var filter = EqualiserBridge.BuildMpvFilter(eqState);
                await Task.Run(() =>
                {
                    advanced.WriteProperty("af", filter);
                    advanced.WriteProperty("loop-file", repeatOne ? "inf" : "no");
                });
            }
            var currentMedia = System.Text.Json.JsonSerializer.SerializeToElement(new
            {
                path = queue.Current,
                title = Properties?.Title ?? "",
                artist = Properties?.Artist ?? "",
                album = Properties?.Album ?? "",
                isVideo = Properties?.IsVideo == true,
            });
            ExtensionRegistry.Broadcast(PlayerEvents.CurrentMedia, currentMedia);
        }
        catch (Exception ex)
        {
            HasMedia = false;
            Properties = null;
            Report(ex);
        }
        finally
        {
            IsBusy = false;
            SyncCurrentQueueItem();
            NotifyNavigation();
            UpdateNextPath();
            Refresh();
        }
    }

    [RelayCommand]
    private async Task TogglePauseAsync()
    {
        if (!CanControl) return;
        await GuardAsync(async () => { await playback.TogglePauseAsync(); Refresh(); });
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        if (!CanControl) return;
        await GuardAsync(async () => { await playback.StopAsync(); Refresh(); });
    }

    [RelayCommand]
    private async Task PreviousAsync()
    {
        if (!HasPrevious) return;
        LastNavigationDirection = -1;
        if (IsShuffling && queue.HasMultiple)
        {
            queue.ShufflePosition = queue.ShufflePosition > 0 ? queue.ShufflePosition - 1 : queue.ShuffleCount - 1;
            queue.Index = queue.ShuffledIndexAt(queue.ShufflePosition);
        }
        else
        {
            queue.Index = queue.Index > 0 ? queue.Index - 1 : queue.Count - 1;
        }
        await OpenCurrentAsync();
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        if (!HasNext) return;
        LastNavigationDirection = 1;
        if (IsShuffling && queue.HasMultiple)
        {
            if (queue.ShufflePosition + 1 < queue.ShuffleCount)
            {
                queue.ShufflePosition++;
                queue.Index = queue.ShuffledIndexAt(queue.ShufflePosition);
            }
            else if (RepeatMode == RepeatMode.All)
            {
                queue.RebuildShuffle(Random.Shared.Next(queue.Count));
                queue.Index = queue.ShuffledIndexAt(0);
            }
        }
        else
        {
            queue.Index = queue.Index + 1 < queue.Count ? queue.Index + 1 : 0;
        }
        await OpenCurrentAsync();
    }

    [RelayCommand]
    private void OpenSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    public IReadOnlyList<string> QueuePaths => queue.Files;
    public int QueueIndex => queue.Index;
    public event EventHandler? QueueChanged;
    public event EventHandler? QueueShuffleChanging;

    public async Task SetQueuePathsAsync(IReadOnlyList<string> paths, int startIndex)
    {
        if (disposed || !queue.Replace(paths, startIndex)) return;
        folderScanVersion++;
        ApplyQueueReplacement();
        PlayerWindowRequested?.Invoke(this, EventArgs.Empty);
        await OpenCurrentAsync();
    }

    public void UpdateQueuePaths(IReadOnlyList<string> paths, int currentIndex)
    {
        if (disposed || !queue.Replace(paths, currentIndex)) return;
        folderScanVersion++;
        ApplyQueueReplacement();
        NotifyNavigation();
    }

    // Shared by both replacement paths: a single track cannot shuffle, and a shuffled list needs a new order.
    private void ApplyQueueReplacement()
    {
        if (!queue.HasMultiple) { IsShuffling = false; queue.ResetShuffle(); }
        else if (IsShuffling) queue.RebuildShuffle(queue.Index);
        RebuildQueueItems();
    }

    public void EnqueuePaths(IReadOnlyList<string> paths, bool playNext)
    {
        if (disposed || paths.Count == 0) return;
        if (!HasMedia)
        {
            _ = SetQueuePathsAsync(paths, 0);
            return;
        }
        queue.Insert(playNext ? Math.Min(queue.Index + 1, queue.Count) : queue.Count, paths);
        if (IsShuffling && queue.HasMultiple) queue.RebuildShuffle(queue.Index);
        RebuildQueueItems();
        NotifyNavigation();
    }

    public Task PlayQueueIndexAsync(int targetIndex)
    {
        if (targetIndex < 0 || targetIndex >= QueueItems.Count) return Task.CompletedTask;
        return PlayQueueItemAsync(QueueItems[targetIndex]);
    }

    public Task RemoveQueueIndexAsync(int targetIndex)
    {
        if (targetIndex < 0 || targetIndex >= QueueItems.Count) return Task.CompletedTask;
        return RemoveQueueItemAsync(QueueItems[targetIndex]);
    }

    private static string PathOf(JsonElement? payload) =>
        payload is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("path", out var path) ? path.GetString() ?? "" : "";

    private static JsonElement? Success() => JsonSerializer.SerializeToElement(new { success = true });

    private static JsonElement? Failure(string error) => JsonSerializer.SerializeToElement(new { success = false, error });

    // Lets an extension write a file that may be the one playing. Playback is stopped for the write and
    // reopened at the same position afterwards, so the file is not locked while it is saved.
    public async Task<JsonElement?> WriteWithPlaybackPausedAsync(string path, Func<Task<JsonElement?>> write)
    {
        var isPlayingFile = Properties != null && string.Equals(Properties.Path, path, StringComparison.OrdinalIgnoreCase);
        if (!isPlayingFile) return await RunWriteAsync(write);

        var state = playback.GetState();
        try
        {
            await playback.StopAsync();
            return await RunWriteAsync(write);
        }
        finally
        {
            await ReopenAfterWriteAsync(path, state);
        }
    }

    private static async Task<JsonElement?> RunWriteAsync(Func<Task<JsonElement?>> write)
    {
        try { return await write() ?? Success(); }
        catch (Exception ex) { return Failure(ex.Message); }
    }

    private async Task ReopenAfterWriteAsync(string path, PlaybackState state)
    {
        try
        {
            MediaProperties reloaded;
            if (playback is IVisualisationPlaybackService vis)
                reloaded = await vis.OpenAsync(path, EffectiveVisualisation, state.Position, !state.IsPlaying);
            else
            {
                reloaded = await playback.OpenAsync(path);
                if (state.Position > 0) playback.Seek(state.Position);
                if (!state.IsPlaying) await playback.TogglePauseAsync();
            }
            Properties = reloaded;
            IsPlaying = state.IsPlaying;
            PlayPauseText = state.IsPlaying ? Strings.Get("Vm_Pause.Text") : Strings.Get("Vm_Play.Text");
        }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private void ToggleQueue()
    {
        ShowQueue = !ShowQueue;
        if (ShowQueue) { SetLyricsOpen(false); ShowSettingsPanel = false; }
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        if (!CanShowSidebar) return;
        SetLyricsOpen(!ShowLyrics);
        if (ShowLyrics) { ShowQueue = false; ShowSettingsPanel = false; }
    }

    // Keeps the lyrics extension in step with the panel. It creates its view the first time the panel opens.
    private void SetLyricsOpen(bool open)
    {
        ShowLyrics = open;
        RaiseSidebarVisibility(open);
    }

    // Queue, lyrics, and settings share the sidebar, so opening one closes the others.
    [ObservableProperty] public partial bool ShowSettingsPanel { get; set; }

    [RelayCommand]
    private void ToggleSettingsPanel()
    {
        ShowSettingsPanel = !ShowSettingsPanel;
        if (!ShowSettingsPanel) return;
        ShowQueue = false;
        SetLyricsOpen(false);
    }

    public long CurrentPositionMs => HasMedia && !IsBusy && !disposed ? playback.GetState().Position : 0;

    // Tells every extension whether the sidebar is open. Each extension decides what to render.
    public void RaiseSidebarVisibility(bool open)
    {
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(new { open });
        ExtensionRegistry.Broadcast(PlayerEvents.SidebarVisibility, payload);
    }

    [RelayCommand]
    private async Task PlayQueueItemAsync(QueueItem? item)
    {
        if (item == null || IsBusy || item.Index < 0 || item.Index >= queue.Count) return;
        if (item.Index == queue.Index)
        {
            await TogglePauseAsync();
            return;
        }
        queue.Index = item.Index;
        if (IsShuffling && queue.HasMultiple) queue.RebuildShuffle(queue.Index);
        await OpenCurrentAsync();
    }

    [RelayCommand]
    private async Task RemoveQueueItemAsync(QueueItem? item)
    {
        if (item == null || IsBusy || item.Index < 0 || item.Index >= queue.Count) return;
        if (queue.Count == 1)
        {
            await CloseMediaAsync();
            return;
        }
        var removed = item.Index;
        queue.RemoveAt(removed);
        if (removed < queue.Index) queue.Index--;
        else if (removed == queue.Index)
        {
            if (queue.Index >= queue.Count) queue.Index = queue.Count - 1;
            if (IsShuffling && queue.HasMultiple) queue.RebuildShuffle(queue.Index);
            await OpenCurrentAsync();
            return;
        }
        if (!queue.HasMultiple)
        {
            IsShuffling = false;
            queue.ResetShuffle();
        }
        else if (IsShuffling) queue.RebuildShuffle(queue.Index);
        RebuildQueueItems();
        NotifyNavigation();
    }

    private void MoveQueueItem(QueueItem? item, int offset)
    {
        if (item == null || IsBusy || item.Index < 0 || item.Index >= queue.Count) return;
        var from = item.Index;
        var to = from + offset;
        if (to < 0 || to >= queue.Count) return;
        queue.Swap(from, to);
        if (queue.Index == from) queue.Index = to;
        else if (queue.Index == to) queue.Index = from;
        if (IsShuffling && queue.HasMultiple) queue.RebuildShuffle(queue.Index);
        RebuildQueueItems();
        NotifyNavigation();
    }

    [RelayCommand]
    private void MoveQueueItemUp(QueueItem? item) => MoveQueueItem(item, -1);

    [RelayCommand]
    private void MoveQueueItemDown(QueueItem? item) => MoveQueueItem(item, 1);

    [RelayCommand]
    private void OpenQueueItemFileLocation(QueueItem? item)
    {
        if (item == null || item.Index < 0 || item.Index >= queue.Count) return;
        var path = queue.Files[item.Index];
        if (MediaSource.IsStream(path) || MediaSource.IsDisc(path) || !File.Exists(path)) return;
        Guard(() => ShellLauncher.RevealInExplorer(path));
    }

    [RelayCommand]
    private async Task AddToQueueAsync()
    {
        if (IsBusy || disposed) return;
        try
        {
            var selected = await picker.PickAsync();
            if (selected.Count == 0) return;
            var valid = selected.Where(MediaSource.IsSupported).ToArray();
            if (valid.Length == 0) return;
            if (!HasMedia)
            {
                await OpenAsync(valid);
                return;
            }
            queue.Append(valid);
            if (IsShuffling && queue.HasMultiple) queue.RebuildShuffle(queue.Index);
            RebuildQueueItems();
            NotifyNavigation();
            StatusMessage = Strings.Format("Vm_Added_To_Queue.Text", valid.Length);
        }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private async Task CopySnapshot()
    {
        if (!CanSetVideoFit || !CanUseAdvanced) return;
        await GuardAsync(async () =>
        {
            if (!await snapshots.CopyToClipboardAsync()) return;
            StatusMessage = Strings.Get("Ui_Snapshot_Copied.Text");
        });
    }

    [RelayCommand]
    private async Task SaveSnapshotAs()
    {
        if (!CanSetVideoFit || !CanUseAdvanced) return;
        await GuardAsync(async () =>
        {
            var choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["PNG Image (Lossless)"] = new[] { ".png" },
                ["JPEG Image"] = new[] { ".jpg" },
                ["WebP Image"] = new[] { ".webp" }
            };
            var suggested = $"{Properties?.Title ?? "Snapshot"} {DateTime.Now:yyyyMMdd_HHmmss}";
            var path = await picker.PickSaveFileAsync(suggested, choices);
            if (path == null) return;
            var fmt = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (fmt is not ("png" or "jpg" or "webp")) fmt = "png";
            if (snapshots.CaptureToFile(path, fmt))
                StatusMessage = Strings.Format("Ui_Snapshot_Saved.Text", path);
        });
    }

    [RelayCommand]
    private void OpenMpvPluginsFolder() => MpvPluginStore.OpenFolder();

    [RelayCommand]
    private async Task AddMpvPlugin()
    {
        await GuardAsync(async () =>
        {
            var imported = await MpvPluginStore.PickAndImportAsync(picker);
            if (imported.Count == 0) return;
            if (CanUseAdvanced)
            {
                UseAdvanced(service =>
                {
                    foreach (var script in imported)
                        service.ExecuteCommand($"load-script \"{MpvCommandEscape.Quote(script)}\"");
                });
            }
            StatusMessage = Strings.Format("Vm_Loaded_Plugins.Text", imported.Count);
        });
    }

    public bool CanShowSidebar => ExtensionRegistry.HasSidebar && IsMusic;

    // Installs a local package that the caller has already confirmed with the user.
    public bool InstallLocalExtension(string path)
    {
        var installed = false;
        Guard(() =>
        {
            var manifest = ExtensionStore.InstallLocalPackage(path);
            OnExtensionInstalled(manifest);
            installed = true;
        });
        return installed;
    }

    internal async Task<bool> InstallFromCatalogAsync(CatalogEntry entry)
    {
        var installed = false;
        await GuardAsync(async () =>
        {
            var manifest = await ExtensionStore.InstallFromCatalogAsync(entry);
            OnExtensionInstalled(manifest);
            installed = true;
        });
        return installed;
    }

    private void OnExtensionInstalled(ExtensionManifest manifest)
    {
        RaiseExtensionState();
        ReloadExtensionsAfterChangeInBackground();
        ExtensionLifecycle.RefreshShellMenuInBackground();
        StatusMessage = Strings.Format("Vm_Installed_Extension.Text", manifest.Name, manifest.Version);
    }

    public bool RemoveExtension(string id, string displayName)
    {
        var removed = false;
        Guard(() =>
        {
            var result = ExtensionStore.Uninstall(id);
            if (result == ExtensionStore.RemoveResult.NotFound) return;
            ExtensionLifecycle.ReleaseProvider(id);
            RaiseExtensionState();
            ExtensionLifecycle.RefreshShellMenuInBackground();
            ExtensionsReloaded?.Invoke();
            StatusMessage = result == ExtensionStore.RemoveResult.PendingRestart
                ? Strings.Format("Vm_Removed_Pending_Restart.Text", displayName)
                : Strings.Format("Vm_Removed.Text", displayName);
            removed = true;
        });
        return removed;
    }

    // Extension providers are swapped at runtime, so every value derived from them must notify its bindings.
    private void RaiseExtensionState()
    {
        OnPropertyChanged(nameof(CanShowSidebar));
        OnPropertyChanged(nameof(VisualiserExtensionLoaded));
        RefreshCustomVisualiser();
        OnPropertyChanged(nameof(CanVisualise));
        OnPropertyChanged(nameof(EffectiveVisualisation));
        OnPropertyChanged(nameof(IsVisualisationActive));
        OnPropertyChanged(nameof(IsVisualising));
        OnPropertyChanged(nameof(IsImmersive));
        OnPropertyChanged(nameof(UsesDarkVisualiserOverlay));
        OnPropertyChanged(nameof(VideoVisibility));
        OnPropertyChanged(nameof(ArtworkVisibility));
        OnPropertyChanged(nameof(VisualiserBackdropVisibility));
    }

    // Reopens the current track in album-art mode. Extensions call this to clear a frame their visualiser left behind.
    private async Task OnReopenAsAlbumArtRequestedAsync()
    {
        Visualisation = AudioVisualisation.AlbumArt;
        if (Properties == null || !HasMedia) return;
        try
        {
            var state = playback.GetState();
            Properties = await ((IVisualisationPlaybackService)playback).OpenAsync(Properties.Path, AudioVisualisation.AlbumArt,
                state.IsSeekable ? state.Position : 0, !state.IsPlaying);
        }
        catch (Exception ex) { Report(ex); }
        finally { Refresh(); RaiseExtensionState(); }
    }

    [RelayCommand]
    private Task LoadExternalSubtitleAsync() =>
        LoadExternalTrackAsync(MediaFormats.SubtitleExtensions, "sub-add", "Vm_Loaded_Subtitle.Text");

    [RelayCommand]
    private Task LoadExternalAudioAsync() =>
        LoadExternalTrackAsync(MediaFormats.AudioExtensions, "audio-add", "Vm_Loaded_Audio.Text");

    private async Task LoadExternalTrackAsync(IReadOnlyList<string> extensions, string mpvCommand, string loadedStatusKey)
    {
        if (!CanUseAdvanced || IsBusy) return;
        await GuardAsync(async () =>
        {
            var selected = await picker.PickFilesAsync(extensions);
            if (selected.Count == 0) return;
            var escaped = selected[0].Replace("\\", "\\\\").Replace("\"", "\\\"");
            UseAdvanced(service =>
            {
                service.ExecuteCommand($"{mpvCommand} \"{escaped}\" select");
                Refresh();
                StatusMessage = Strings.Format(loadedStatusKey, Path.GetFileName(selected[0]));
            });
        });
    }

    [RelayCommand]
    private async Task CloseMediaAsync()
    {
        if (IsBusy || disposed) return;
        IsBusy = true;
        try
        {
            await playback.StopAsync();
            queue.Clear();
            IsShuffling = false;
            HasMedia = false;
            Properties = null;
            ShowProperties = false;
            ShowQueue = false;
            Error = "";
            StatusMessage = "";
            RebuildQueueItems();
            NotifyNavigation();
        }
        catch (Exception ex) { Report(ex); }
        finally { IsBusy = false; }
    }

    private void OnPlaybackCompleted(object? sender, EventArgs args) => dispatcher.Enqueue(() => Run(AdvanceQueueAsync));

    private void OnOverlapTrackAdvanced(object? sender, string path) => dispatcher.Enqueue(() =>
    {
        if (disposed || queue.Count == 0) return;
        var next = FindNextIndex();
        if (next < 0 || queue.Files[next] != path) return;
        if (IsShuffling && queue.HasMultiple)
        {
            queue.ShufflePosition++;
            queue.Index = queue.ShuffledIndexAt(queue.ShufflePosition);
        }
        else
        {
            queue.Index = next;
        }
        LastNavigationDirection = 1;
        SyncCurrentQueueItem();
        NotifyNavigation();
        UpdateNextPath();
        HasMedia = true;
        CanSetVolume = playback.CanSetVolume;
        if (playback is MpvPlaybackService mpvProps) _ = LoadCurrentPropertiesAsync(mpvProps, path);
    });

    // Reads artwork and tags off the UI thread so a track change does not stall the controls.
    private async Task LoadCurrentPropertiesAsync(MpvPlaybackService mpvProps, string path)
    {
        var props = await Task.Run(() => mpvProps.CurrentProperties(path));
        dispatcher.Enqueue(() =>
        {
            if (disposed || !HasMedia || queue.Index < 0 || queue.Index >= queue.Count || queue.Current != path) return;
            Properties = props;
            RecentlyPlayedStore.Record(props);
            RefreshRecentlyPlayed();
        });
    }

    // The index the queue would move to next, or -1 when there is no next track.
    private int FindNextIndex()
    {
        if (IsShuffling && queue.HasMultiple)
        {
            if (queue.ShufflePosition + 1 < queue.ShuffleCount) return queue.ShuffledIndexAt(queue.ShufflePosition + 1);
            return -1;
        }
        if (queue.Index + 1 < queue.Count) return queue.Index + 1;
        return RepeatMode == RepeatMode.All && queue.Count > 0 ? 0 : -1;
    }

    private void UpdateNextPath()
    {
        if (playback is not MpvPlaybackService mpv) return;
        var next = RepeatMode == RepeatMode.One ? -1 : FindNextIndex();
        mpv.SetNextPath(next >= 0 ? queue.Files[next] : null);
    }

    private async Task AdvanceQueueAsync()
    {
        if (disposed || IsBusy || !HasMedia) return;
        try
        {
            Refresh();
            if (RepeatMode == RepeatMode.One)
            {
                await OpenCurrentAsync();
                return;
            }
            if (HasNext)
            {
                await NextAsync();
                return;
            }
            if (RepeatMode == RepeatMode.All)
            {
                await OpenCurrentAsync();
                return;
            }
            IsPlaying = false;
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Report(ex); }
    }

    public string QueuePosition => HasMedia ? $"{queue.Index + 1} of {queue.Count}" : "";

    public void Seek(double milliseconds)
    {
        if (!CanControl || !CanSeek) return;
        Guard(() => { playback.Seek((long)Math.Clamp(milliseconds, 0, Duration)); Refresh(); });
    }

    [RelayCommand]
    private void SeekBack() => SeekRelative(-SeekBackSeconds * 1000.0);

    [RelayCommand]
    private void SeekForward() => SeekRelative(SeekForwardSeconds * 1000.0);

    // Smaller step used while the transport button is held, so scanning stays controllable.
    private const int SeekHoldSeconds = 3;

    [RelayCommand]
    private void SeekHoldBack() => SeekRelative(-SeekHoldSeconds * 1000.0);

    [RelayCommand]
    private void SeekHoldForward() => SeekRelative(SeekHoldSeconds * 1000.0);

    private bool showRemainingTime;

    [RelayCommand]
    private void ToggleTimeDisplay()
    {
        showRemainingTime = !showRemainingTime;
        Refresh();
    }

    public void SeekByArrow(bool forward) => SeekRelative(forward ? ArrowSeekMilliseconds : -ArrowSeekMilliseconds);

    /// <summary>
    /// Routes a keyboard shortcut that does not depend on page focus or overlays.
    /// Returns true when the shortcut was handled.
    /// </summary>
    public bool TryHandleShortcut(VirtualKey key, bool ctrl, bool shift)
    {
        if (!ctrl && !shift)
        {
            switch (key)
            {
                case VirtualKey.F or VirtualKey.F11 when CanFullScreen:
                    ToggleFullScreenCommand.Execute(null);
                    return true;
                case VirtualKey.P when HasMedia:
                    TogglePauseCommand.Execute(null);
                    return true;
                case VirtualKey.S when Properties?.IsVideo == true:
                    SaveSnapshotAsCommand.Execute(null);
                    return true;
                case VirtualKey.R when IsSphericalVideo:
                    ResetSphericalView();
                    return true;
            }
        }
        if (!ctrl && shift)
        {
            switch (key)
            {
                case VirtualKey.P when HasMedia:
                    PreviousCommand.Execute(null);
                    return true;
                case VirtualKey.N when HasMedia:
                    NextCommand.Execute(null);
                    return true;
                case VirtualKey.S when Properties?.IsVideo == true:
                    SaveSnapshotAsCommand.Execute(null);
                    return true;
            }
        }
        if (!ctrl) return false;
        if (shift)
        {
            switch (key)
            {
                case VirtualKey.E when IsEqualiserInstalled && HasMedia:
                    OpenEqualiserCommand.Execute(null);
                    return true;
                case VirtualKey.R when Properties?.IsVideo == true:
                    RunAdvancedActionCommand.Execute(AdvancedPlaybackActions.All.First(a => a.Label == "Action_Rotate_Clockwise"));
                    return true;
                case VirtualKey.Z when CanSetVideoFit:
                    ToggleVideoFitCommand.Execute(null);
                    return true;
            }
            return false;
        }
        switch (key)
        {
            case VirtualKey.O when CanOpenSource:
                OpenFilesCommand.Execute(null);
                return true;
            case VirtualKey.Q when HasMultipleFiles:
                ToggleQueueCommand.Execute(null);
                return true;
            case VirtualKey.P when HasMedia:
                TogglePauseCommand.Execute(null);
                return true;
            case VirtualKey.S when CanShuffle:
                ToggleShuffleCommand.Execute(null);
                return true;
            case VirtualKey.R when CanRepeat:
                ToggleRepeatCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    private void SeekRelative(double deltaMilliseconds)
    {
        if (!CanControl || !CanSeek) return;
        var state = playback.GetState();
        Seek(state.Position + deltaMilliseconds);
    }

    public void SeekToChapterAt(double timeMs)
    {
        if (!CanControl || !CanSeek) return;
        Seek(timeMs);
    }

    public void SeekToChapter(int direction)
    {
        if (!CanControl || !CanSeek || ChapterPositions.Length == 0 || Duration <= 0) return;
        var position = playback.GetState().Position;
        var times = ChapterPositions.Select(ratio => ratio * Duration).ToArray();
        var candidates = direction > 0
            ? times.Where(time => time > position + 1000)
            : times.Where(time => time < position - 1000);
        var hasTarget = candidates.Any();
        if (!hasTarget) return;
        var target = direction > 0 ? candidates.Min() : candidates.Max();
        Seek(target);
    }

    public event EventHandler? TransportStateChanged;

    public async Task HandleTransportCommandAsync(TransportCommand command)
    {
        switch (command)
        {
            case TransportCommand.Play:
                if (!IsPlaying) await TogglePauseAsync();
                break;
            case TransportCommand.Pause:
                if (IsPlaying) await TogglePauseAsync();
                break;
            case TransportCommand.Stop:
                await StopAsync();
                break;
            case TransportCommand.Next:
                await NextAsync();
                break;
            case TransportCommand.Previous:
                await PreviousAsync();
                break;
        }
    }

    public void Refresh()
    {
        if (!HasMedia || IsBusy || disposed) return;
        try
        {
            var state = playback.GetState();
            ExtensionRegistry.Broadcast(PlayerEvents.Position, System.Text.Json.JsonSerializer.SerializeToElement(new { positionMs = state.Position, playing = state.IsPlaying }));
            IsPlaying = state.IsPlaying;
            PlayPauseText = state.IsPlaying ? Strings.Get("Vm_Pause.Text") : Strings.Get("Vm_Play.Text");
            TransportStateChanged?.Invoke(this, EventArgs.Empty);
            CanSeek = state.IsSeekable;
            if (pendingAutoResumeMs > 0 && state.IsSeekable && state.Duration > 0)
            {
                var target = pendingAutoResumeMs;
                pendingAutoResumeMs = 0;
                playback.Seek(Math.Min(target, state.Duration));
                state = playback.GetState();
            }
            Duration = Math.Max(1, state.Duration);
            if (state.IsSeekable && state.Duration > 0) ResumeStore.Update(queue.Current, state.Position, state.Duration);
            Position = Math.Clamp(state.Position, 0, Duration);
            CurrentTimeText = FormatTime(state.Position);
            TotalTimeText = state.Duration > 0 && (state.IsSeekable || Properties?.IsStream != true)
                ? FormatTime(state.Duration)
                : Strings.Get("Vm_Live.Text");
            RemainingTimeText = state.Duration > 0 ? "-" + FormatTime(Math.Max(0, state.Duration - state.Position)) : CurrentTimeText;
            var remainingTime = showRemainingTime && state.Duration > 0 ? RemainingTimeText : CurrentTimeText;
            LeftTimeText = remainingTime;
            Elapsed = state.Duration > 0 && (state.IsSeekable || Properties?.IsStream != true)
                ? $"{remainingTime} / {TotalTimeText}"
                : $"{CurrentTimeText} / {Strings.Get("Vm_Streaming.Text")}";
            if (playback is IAdvancedPlaybackService advanced)
            {
                AvailableFeatures = advanced.GetAvailableFeatures();
                if (CanUseAdvanced)
                {
                    SubtitleText = ReadOptionalProperty(advanced, "sub-text").Trim();
                    SecondarySubtitleText = ReadOptionalProperty(advanced, "secondary-sub-text").Trim();
                    IsMuted = IsMpvEnabled(advanced.ReadProperty("mute"));
                    if (double.TryParse(advanced.ReadProperty("speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out var spd))
                        PlaybackSpeed = spd;
                    IsPitchPreserved = IsMpvEnabled(advanced.ReadProperty("audio-pitch-correction"));
                    var eqState = EqualiserBridge.ReadState();
                    if (eqState.Revision != 0 && eqState.Revision != lastEqualiserRevision)
                    {
                        lastEqualiserRevision = eqState.Revision;
                        if (Enum.TryParse<SoundProfile>(eqState.Profile, out var syncedProfile) && Enum.IsDefined(syncedProfile))
                            SoundProfile = syncedProfile;
                        advanced.WriteProperty("af", EqualiserBridge.BuildMpvFilter(eqState));
                    }
                    if (playback is IPlaybackTrackService trackService)
                    {
                        var tracks = trackService.GetTracks();
                        var audio = tracks.Where(track => track.Type == PlaybackTrackType.Audio).ToArray();
                        var subtitles = tracks.Where(track => track.Type == PlaybackTrackType.Subtitle).ToArray();
                        if (!AudioTracks.SequenceEqual(audio)) AudioTracks = audio;
                        var videos = tracks.Where(track => track.Type == PlaybackTrackType.Video)
                            .OrderByDescending(t => t.Height).ThenByDescending(t => t.Bitrate).ToArray();
                        if (!SubtitleTracks.SequenceEqual(subtitles)) SubtitleTracks = subtitles;
                        if (!VideoTracks.SequenceEqual(videos)) VideoTracks = videos;
                    }
                }
            }
            if (CanSetVolume) SetProperty(ref volume, playback.Volume, nameof(Volume));
            if (!chaptersLoaded && playback is IAdvancedPlaybackService chapterService && Duration > 1)
            {
                chaptersLoaded = true;
                var chapters = ReadChapters(chapterService, Duration);
                Chapters = chapters;
                UpdateCurrentChapter(Position);
                ChapterPositions = chapters.Select(c => c.TimeMs / Duration).Where(r => r > 0 && r < 1).ToArray();
            }
            if (playback is IAdvancedPlaybackService aspectService && Properties?.IsVideo == true)
                VideoAspect = ReadVideoAspect(aspectService);
            else
                VideoAspect = 0;
        }
        catch (Exception ex) { Report(ex); }
    }

    // Display aspect of the decoded video (rotation and pixel aspect applied); 0 when unknown.
    private static double ReadVideoAspect(IAdvancedPlaybackService service)
    {
        var w = ReadPositive(service, "dwidth");
        var h = ReadPositive(service, "dheight");
        var rotate = ReadPositive(service, "video-out-params/rotate");
        if (rotate is 90 or 270) (w, h) = (h, w);
        if (w > 0 && h > 0) return w / h;
        return ReadPositive(service, "video-params/aspect");
    }

    private void OnVideoSizeChanged(object? sender, (int Width, int Height) size) =>
        dispatcher.Enqueue(() =>
        {
            if (Properties?.IsVideo == true) VideoSizeReady?.Invoke(this, new VideoSize(size.Width, size.Height));
        });

    private static double ReadPositive(IAdvancedPlaybackService service, string property) =>
        double.TryParse(service.ReadProperty(property), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) && value > 0 ? value : 0;

    // True when the video's aspect matches the area, so no letterbox or pillarbox bars show.
    public bool VideoFitsArea(double areaWidth, double areaHeight)
    {
        if (VideoAspect <= 0 || areaWidth <= 0 || areaHeight <= 0) return false;
        return Math.Abs(areaWidth / areaHeight - VideoAspect) / VideoAspect < 0.01;
    }

    private static double[] ReadChapterPositions(IAdvancedPlaybackService service, double duration) =>
        ReadChapters(service, duration).Select(c => c.TimeMs / duration).Where(r => r > 0 && r < 1).ToArray();

    private static List<ChapterItem> ReadChapters(IAdvancedPlaybackService service, double duration)
    {
        var chapters = new List<ChapterItem>();
        if (!double.TryParse(service.ReadProperty("chapter-list/count"), NumberStyles.Float, CultureInfo.InvariantCulture, out var count) || count < 1)
            return chapters;
        for (var i = 0; i < count; i++)
        {
            if (!double.TryParse(service.ReadProperty($"chapter-list/{i}/time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) continue;
            var title = service.ReadProperty($"chapter-list/{i}/title");
            if (string.IsNullOrWhiteSpace(title)) title = $"Chapter {i + 1}";
            chapters.Add(new ChapterItem(title, seconds * 1000));
        }
        // Each chapter runs until the next one starts; the last runs to the end of the media.
        for (var i = 0; i < chapters.Count; i++)
        {
            var end = i + 1 < chapters.Count ? chapters[i + 1].TimeMs : duration * 1000;
            chapters[i] = chapters[i] with { EndMs = end };
        }
        return chapters;
    }

    partial void OnPropertiesChanged(MediaProperties? value)
    {
        AudioTracks = Array.Empty<PlaybackTrack>();
        SubtitleTracks = Array.Empty<PlaybackTrack>();
        SecondarySubtitleText = "";
        VideoTracks = Array.Empty<PlaybackTrack>();
        IsMuted = false;
        AspectOverride = "-1";
        chaptersLoaded = false;
        ChapterPositions = Array.Empty<double>();
        Chapters = Array.Empty<ChapterItem>();
        CurrentChapter = null;
        AvailableFeatures = PlaybackRequirement.None;
        SphericalViewState = SphericalView.Default;
        OnPropertyChanged(nameof(IsSphericalVideo));
        ApplySphericalView();
        VisualiserPalette.Apply(value?.AlbumArt);
    }

    public IReadOnlyList<RecentlyPlayedItem> RecentlyPlayed { get; private set; } = Array.Empty<RecentlyPlayedItem>();

    public bool HasRecentlyPlayed => RecentlyPlayed.Count > 0;

    ICommand IContentHubHost.OpenFilesCommand => OpenFilesCommand;
    ICommand IContentHubHost.OpenFolderCommand => OpenFolderCommand;
    ICommand IContentHubHost.RequestStreamCommand => RequestStreamCommand;
    ICommand IContentHubHost.OpenAudioCdCommand => OpenAudioCdCommand;
    ICommand IContentHubHost.OpenDvdCommand => OpenDvdCommand;
    ICommand IContentHubHost.AddMusicFolderCommand => AddMusicFolderCommand;
    ICommand IContentHubHost.AddVideoFolderCommand => AddVideoFolderCommand;

    // Share sheets must be owned by the window the user is in, which may be the hub rather than the shell.
    public IntPtr OwnerWindowHandle { get; set; } = App.CurrentWindowHandle;

    public bool CanOpenProperties => ExtensionRegistry.CanOpenProperties;

    public async Task OpenPropertiesAsync(string path) => await ExtensionRegistry.OpenPropertiesForPathAsync(path);

    public Task ShareFileAsync(string path, string title) => ShareService.ShareFileAsync(OwnerWindowHandle, path, title);

    public void RevealInExplorer(string path) => ShellLauncher.RevealInExplorer(path);

    public void RefreshRecentlyPlayed()
    {
        RecentlyPlayed = RecentlyPlayedStore.Load();
        OnPropertyChanged(nameof(RecentlyPlayed));
        OnPropertyChanged(nameof(HasRecentlyPlayed));
    }

    public void ClearRecentlyPlayed()
    {
        RecentlyPlayedStore.Clear();
        RefreshRecentlyPlayed();
    }

    public void RemoveRecentlyPlayed(RecentlyPlayedItem item)
    {
        RecentlyPlayedStore.Remove(item);
        RefreshRecentlyPlayed();
    }

    public async Task OpenRecentAsync(RecentlyPlayedItem item)
    {
        if (!System.IO.File.Exists(item.Path))
        {
            Error = Strings.Format("Vm_Recent_Missing.Text", item.Title);
            RefreshRecentlyPlayed();
            return;
        }
        await OpenAsync(new[] { item.Path }, scanFolder: true);
    }

    internal static string FormatTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    private void NotifyNavigation()
    {
        OnPropertyChanged(nameof(HasMultipleFiles));
        OnPropertyChanged(nameof(HasPrevious));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(CanShuffle));
        OnPropertyChanged(nameof(CanRepeat));
        OnPropertyChanged(nameof(QueuePosition));
    }

    private void SyncCurrentQueueItem()
    {
        if (QueueItems.Count != queue.Count)
        {
            RebuildQueueItems();
            return;
        }
        for (var i = 0; i < QueueItems.Count; i++)
            QueueItems[i].IsCurrent = i == queue.Index;
        RebuildQueueAlbumItems();
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildQueueAlbumItems()
    {
        QueueAlbumItems.Clear();
        var album = HasMedia && Properties != null ? Properties.Album : null;
        if (string.IsNullOrWhiteSpace(album)) return;
        foreach (var item in QueueItems)
            if (string.Equals(item.Album, album, StringComparison.OrdinalIgnoreCase))
                QueueAlbumItems.Add(item);
    }

    private void RebuildQueueItems()
    {
        QueueItems.Clear();
        foreach (var i in queue.PlaybackOrder(IsShuffling))
        {
            var path = queue.Files[i];
            var tags = ReadQueueTags(path);
            var isCurrent = i == queue.Index;
            var title = isCurrent && HasMedia && Properties != null && !string.IsNullOrWhiteSpace(Properties.Title)
                ? Properties.Title
                : tags.Title;
            QueueItems.Add(new QueueItem(i, path, title, tags.Artist, tags.Album, tags.Artwork, isCurrent));
        }
        RebuildQueueAlbumItems();
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private static (string Title, string Artist, string Album, byte[]? Artwork) ReadQueueTags(string path)
    {
        var title = MediaSource.DisplayName(path);
        var artist = string.Empty;
        var album = string.Empty;
        byte[]? artwork = null;
        if (MediaSource.IsStream(path) || MediaSource.IsDisc(path)) return (title, artist, album, artwork);
        try
        {
            using var file = TagLib.File.Create(path);
            var tag = file.Tag;
            if (!string.IsNullOrWhiteSpace(tag.Title)) title = tag.Title.Trim();
            artist = tag.FirstPerformer?.Trim() ?? string.Empty;
            album = tag.Album?.Trim() ?? string.Empty;
            artwork = tag.Pictures.Length > 0 ? tag.Pictures[0].Data.Data : null;
        }
        catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException or IOException or UnauthorizedAccessException)
        {
        }
        return (title, artist, album, artwork);
    }

    private void OnPlaybackFailed(object? sender, string message) => dispatcher.Enqueue(() =>
    {
        if (!disposed) { Error = message; IsPlaying = false; PlayPauseText = Strings.Get("Vm_Play.Text"); }
    });

    private void Report(Exception ex)
    {
        Debug.WriteLine(ex);
        Error = ex.Message;
    }

    // Runs an extension menu request and shows any failure in the error banner rather than crashing the app.
    internal void RunExtensionRequest(Func<Task> action) => Run(action);

    // Fire-and-forget entry point for UI handlers. Failures go to the error banner instead of an unobserved task.
    public void Run(Func<Task> action) => _ = GuardAsync(action);

    // Runs an action, routing any failure to the error banner (or the given handler) instead of throwing into the UI.
    private void Guard(Action action, Action<Exception>? onFailure = null)
    {
        try { action(); }
        catch (Exception ex) { Fail(ex, onFailure); }
    }

    private async Task GuardAsync(Func<Task> action, Action<Exception>? onFailure = null)
    {
        try { await action(); }
        catch (Exception ex) { Fail(ex, onFailure); }
    }

    private void Fail(Exception ex, Action<Exception>? onFailure)
    {
        if (onFailure != null) onFailure(ex);
        else Report(ex);
    }


    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        playback.Failed -= OnPlaybackFailed;
        if (playback is IPlaybackCompletionSource completion) completion.Completed -= OnPlaybackCompleted;
        if (libraryIndexer is not null) libraryIndexer.IndexingFailed -= OnLibraryIndexingFailed;
        playback.Dispose();
    }
}
