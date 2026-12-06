using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Rise.Lyrics;
using Windows.System;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.App.Player;

public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private const int SeekBackSeconds = 10;
    private const int SeekForwardSeconds = 30;
    private const double ArrowSeekMilliseconds = 5000;
    private readonly IPlaybackService playback;
    private readonly IFilePicker picker;
    private readonly IClipboardImage clipboardImage;
    private readonly IFolderPicker folderPicker;
    private readonly IUiDispatcher dispatcher;
    private readonly List<string> files = new();
    public ObservableCollection<QueueItem> QueueItems { get; } = new();
    public ObservableCollection<QueueItem> QueueAlbumItems { get; } = new();
    public ObservableCollection<LyricLine> LyricsLines { get; } = new();

    // Display-only rows: a leading "..." when the first lyric starts after 0, and a credits block after the last lyric. Never saved or embedded.
    public ObservableCollection<LyricLine> DisplayLyricsLines { get; } = new();

    public string LyricsSource { get; private set; } = "";

    public string LyricsSubmitter { get; private set; } = "";
    public string LyricsSubmitterKeyId { get; private set; } = "";
    public string LyricsVideoId { get; private set; } = "";
    private readonly List<int> shuffleOrder = new();
    private int index;
    private int shufflePosition;
    private int lyricsVersion;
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
    public event EventHandler? PropertiesRequested;
    public event EventHandler? ConvertRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? BackdropChanged;
    public void NotifyBackdropChanged() => BackdropChanged?.Invoke(this, EventArgs.Empty);
    public event EventHandler? FullScreenRequested;
    public event EventHandler? AdvancedConsoleRequested;
    public event EventHandler? LyricsChanged;
    public event EventHandler<LyricLine?>? ActiveLyricLineChanged;
    public event EventHandler? VisualisationChanging;
    public event EventHandler? VisualisationChanged;
    public event EventHandler? PlaybackEnded;

    public void ApplyCrossfadeSettings()
    {
        if (playback is MpvPlaybackService mpvService)
            mpvService.CrossfadeSeconds = PlayerSettings.LoadCrossfadeEnabled() ? PlayerSettings.LoadCrossfadeSeconds() : 0;
    }

    // Starts libmpv in the background so the first open does not wait for it.
    public void WarmPlayback()
    {
        if (playback is MpvPlaybackService mpv) mpv.WarmUp();
    }

    // Loads the lyrics extension off the UI thread after startup, then refreshes bindings on the UI thread.
    public void LoadLyricsExtensionsInBackground()
    {
        _ = Task.Run(() =>
        {
            // An AMM launch may already have loaded lyrics synchronously.
            if (LyricsExtensionHost.Provider == null) ExtensionStore.LoadLyricsInstalled();
            if (VisualiserExtensionHost.Renderer == null) ExtensionStore.LoadVisualiserInstalled();
            if (GitHubExtensionHost.Provider == null) ExtensionStore.LoadGitHubInstalled();
            dispatcher.Enqueue(() =>
            {
                ApplyVisualiserState();
                RaiseExtensionState();
            });
        });
    }

    public PlayerViewModel(IPlaybackService playback, IFilePicker picker, IFolderPicker folderPicker, IUiDispatcher dispatcher, IClipboardImage clipboardImage)
    {
        this.playback = playback;
        this.picker = picker;
        this.folderPicker = folderPicker;
        this.dispatcher = dispatcher;
        this.clipboardImage = clipboardImage;
        playback.Failed += OnPlaybackFailed;
        if (playback is IPlaybackCompletionSource completion) completion.Completed += OnPlaybackCompleted;
        if (playback is MpvPlaybackService mpvOverlap) mpvOverlap.TrackAdvanced += OnOverlapTrackAdvanced;
        var (savedVis, savedVisMode) = PlayerSettings.Load();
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
        RefreshDiscAvailability();
    }

    private bool restoringSettings;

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
    public string NoMediaVisibility => HasMedia ? "Collapsed" : "Visible";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyDisc))]
    public partial bool HasAudioCd { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyDisc))]
    public partial bool HasDvd { get; set; }
    public bool HasAnyDisc => HasAudioCd || HasDvd;
    private bool scanningDiscs;

    public async void RefreshDiscAvailability()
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
        catch { }
        finally { scanningDiscs = false; }
    }
    public string BusyVisibility => IsBusy ? "Visible" : "Collapsed";

    [ObservableProperty] public partial string Error { get; set; } = "";
    [ObservableProperty] public partial string StatusMessage { get; set; } = "";

    [ObservableProperty] public partial bool RestartPending { get; set; }

    public void RequestRestart(string message)
    {
        StatusMessage = message;
        RestartPending = true;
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

    public string FullTrackInfoSummary => Properties == null ? "" : string.IsNullOrWhiteSpace(TrackArtistAlbum)
        ? Properties.Title
        : $"{Properties.Title} — {TrackArtistAlbum}";
    private int volume = PlayerSettings.LoadVolume();
    public int Volume
    {
        get => volume;
        set
        {
            if (!SetProperty(ref volume, value)) return;
            PlayerSettings.SaveVolume(value);
            OnPropertyChanged(nameof(MuteGlyph));
            try { if (CanSetVolume) playback.Volume = Math.Clamp(value, 0, 100); }
            catch (Exception ex) { Report(ex); }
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
    // The Settings advanced-mode preference, read live so the menus reflect changes made in Settings.
    public bool AdvancedModeEnabled => PlayerSettings.LoadAdvancedMode();
    public bool ShowMpvTools => CanUseAdvanced && AdvancedModeEnabled;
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

    // Pushes the background and palette options to the visualiser renderer, if one is loaded.
    private void ApplyVisualiserState()
    {
        var renderer = VisualiserExtensionHost.Renderer;
        if (renderer == null) return;
        renderer.SetTransparentBackground(!VisualiserMode);
        renderer.SetUseAlbumArtColors(PlayerSettings.LoadUseAlbumArtVisualiserColors());
        ApplyVisualiserPalette(Properties?.AlbumArt);
        ApplyCustomPreset();
    }

    private void ApplyVisualiserPalette(byte[]? albumArt)
    {
        var renderer = VisualiserExtensionHost.Renderer;
        if (renderer == null) return;
        var source = PlayerSettings.LoadVisualiserColourSource();
        if (source != "AlbumArt")
        {
            renderer.SetPaletteFromSource(source, PlayerSettings.LoadCustomVisualiserColours());
            return;
        }
        _ = renderer.SetPaletteFromAlbumArtAsync(albumArt);
    }

    public void RefreshVisualiserPalette()
    {
        VisualiserExtensionHost.Renderer?.SetUseAlbumArtColors(PlayerSettings.LoadUseAlbumArtVisualiserColors());
        ApplyVisualiserPalette(Properties?.AlbumArt);
    }

    [ObservableProperty] public partial bool ShowLyrics { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLyrics))]
    [NotifyPropertyChangedFor(nameof(NoLyricsVisibility))]
    public partial LyricLine? ActiveLyricLine { get; set; }
    public bool HasLyrics => LyricsLines.Count > 0;
    public bool IsLoadingLyrics { get; private set; }
    public string NoLyricsVisibility => LyricsLines.Count == 0 ? "Visible" : "Collapsed";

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
        try
        {
            var address = MediaSource.ValidateStream(StreamAddress);
            await OpenAsync(new[] { address });
            StreamError = Error;
        }
        catch (Exception ex) { StreamError = ex.Message; Report(ex); }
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
            RepeatMode.Off => files.Count > 1 ? RepeatMode.All : RepeatMode.One,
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
        if (IsShuffling) RebuildShuffleOrder(index);
        QueueShuffleChanging?.Invoke(this, EventArgs.Empty);
        RebuildQueueItems();
        NotifyNavigation();
    }

    [RelayCommand]
    private void SelectAudioTrack(string option) => SelectTrack(option, AudioTracks, "aid", CanSelectAudioTracks);

    [RelayCommand]
    private void SelectSubtitleTrack(string option) => SelectTrack(option, SubtitleTracks, "sid", CanSelectSubtitleTracks);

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
        try { action((IAdvancedPlaybackService)playback); }
        catch (Exception ex) { Report(ex); }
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
        try { action((IAdvancedPlaybackService)playback); }
        catch (Exception ex) { AdvancedOutput = ex.Message; Report(ex); }
    }

    public void ApplySubtitleStyle()
    {
        if (!CanUseAdvanced) return;
        var style = PlayerSettings.LoadSubtitleStyle();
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
        get => currentSubtitleStyle ??= PlayerSettings.LoadSubtitleStyle();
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

    public Visibility SubtitleVisibility => (SubtitleText.Length > 0).ToVisibility();

    public string VideoVisibility => HasMedia && (Properties?.IsVideo == true || UsesVisualisation) ? "Visible" : "Collapsed";
    public string ArtworkVisibility => HasMedia && Properties?.IsVideo != true && (!UsesVisualisation || !VisualiserMode) ? "Visible" : "Collapsed";
    public string VisualiserBackdropVisibility => HasMedia && Properties?.IsVideo != true && UsesVisualisation && !VisualiserMode ? "Visible" : "Collapsed";
    public string PlayPauseGlyph => IsPlaying ? "\uE62E" : "\uF5B0";
    public bool CanControl => HasMedia && !IsBusy;
    public bool HasMultipleFiles => HasMedia && files.Count > 1;
    public bool CanShuffle => CanControl && files.Count > 1;
    public bool HasPrevious => CanControl && files.Count > 1 && (RepeatMode == RepeatMode.All || (IsShuffling ? shufflePosition > 0 : index > 0));
    public bool HasNext => CanControl && files.Count > 1 && (RepeatMode == RepeatMode.All || (IsShuffling ? shufflePosition + 1 < shuffleOrder.Count : index + 1 < files.Count));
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
    public bool CanOpenFileLocation => HasMedia && index >= 0 && index < files.Count
        && !MediaSource.IsStream(files[index]) && !MediaSource.IsDisc(files[index]) && File.Exists(files[index]);

    [RelayCommand]
    private void OpenFileLocation()
    {
        if (!CanOpenFileLocation) return;
        try
        {
            ShellLauncher.RevealInExplorer(files[index]);
        }
        catch (Exception ex) { Report(ex); }
    }

    public string VideoControlsVisibility => HasMedia && Properties?.IsVideo == true ? "Visible" : "Collapsed";
    public bool VisualiserExtensionLoaded => VisualiserExtensionHost.Renderer != null;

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
        VisualiserExtensionHost.Renderer?.SetTransparentBackground(!value);
        PlayerSettings.Save(Visualisation, value);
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
        if (!restoringSettings) PlayerSettings.Save(value, VisualiserMode);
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

    public CustomVisualiserPreset? CachedCustomVisualiser => CustomVisualiserStore.GetCachedPreset();

    [RelayCommand]
    private async Task AddCustomVisualiser()
    {
        try
        {
            var imported = await CustomVisualiserStore.PickAndCacheAsync(picker);
            OnPropertyChanged(nameof(CachedCustomVisualiser));
            ApplyCustomPreset();
            if (imported != null && CanVisualise)
            {
                if (Visualisation != AudioVisualisation.Custom)
                    await SelectVisualisationAsync(AudioVisualisation.Custom);
                else
                    Refresh();
            }
        }
        catch (Exception ex) { Report(ex); }
    }

    // Passes the cached custom preset path to the renderer, if one is loaded.
    private void ApplyCustomPreset() =>
        VisualiserExtensionHost.Renderer?.SetCustomPreset(CustomVisualiserStore.ActivePresetPath);

    [RelayCommand]
    private async Task SelectCustomVisualiserAsync()
    {
        if (CachedCustomVisualiser == null) return;
        ApplyCustomPreset();
        if (Visualisation != AudioVisualisation.Custom)
            await SelectVisualisationAsync(AudioVisualisation.Custom);
        else
            Refresh();
    }

    public event EventHandler<bool>? WaitForDiscRequested;

    internal Task PlayDiscDriveAsync(bool dvd, string driveName) =>
        OpenAsync(new[] { DiscHelper.BuildDiscUri(dvd, driveName) });

    private Task OpenDiscAsync(bool dvd)
    {
        if (IsBusy) return Task.CompletedTask;
        Error = "";
        var drive = DiscHelper.FindReadyDrive(dvd);
        if (drive != null) return PlayDiscDriveAsync(dvd, drive.Name);

        if (DiscHelper.GetOpticalDrives().Count > 0)
            WaitForDiscRequested?.Invoke(this, dvd);
        else
            Error = Strings.Get("Vm_No_Optical_Drive.Text");
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenAudioCdAsync() => OpenDiscAsync(dvd: false);

    [RelayCommand]
    private Task OpenDvdAsync() => OpenDiscAsync(dvd: true);

    [RelayCommand]
    private async Task OpenFilesAsync()
    {
        if (IsBusy) return;
        try
        {
            var selected = await picker.PickAsync();
            if (selected.Count > 0) await OpenAsync(selected);
        }
        catch (Exception ex) { Report(ex); }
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
        files.Clear();
        files.AddRange(selected);
        index = 0;
        if (files.Count <= 1) { IsShuffling = false; shuffleOrder.Clear(); shufflePosition = 0; }
        else if (IsShuffling) { RebuildShuffleOrder(0); }
        RebuildQueueItems();
        await OpenCurrentAsync();
        if (scanFolderTarget != null && !disposed)
            _ = ScanFolderInBackgroundAsync(scanFolderTarget, scanToken);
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
        if (files.Count != 1 || !string.Equals(files[0], targetFile, StringComparison.OrdinalIgnoreCase)) return;

        var foundIndex = Array.FindIndex(folderFiles, p => string.Equals(p, targetFile, StringComparison.OrdinalIgnoreCase));
        if (foundIndex < 0) return;

        files.Clear();
        files.AddRange(folderFiles);
        index = foundIndex;
        if (IsShuffling) RebuildShuffleOrder(foundIndex);
        RebuildQueueItems();
        NotifyNavigation();
    }

    private async Task OpenCurrentAsync()
    {
        IsBusy = true;
        Error = "";
        ShowProperties = false;
        try
        {
            Properties = playback is IVisualisationPlaybackService visualPlayback
                ? await visualPlayback.OpenAsync(files[index], EffectiveVisualisation)
                : await playback.OpenAsync(files[index]);
            if (disposed) return;
            HasMedia = true;
            RecentlyPlayedStore.Record(Properties);
            RefreshRecentlyPlayed();
            if (!string.IsNullOrEmpty(Properties.ArtworkError)) Error = Properties.ArtworkError;
            CanSetVolume = playback.CanSetVolume;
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
            if (Properties?.IsVideo != true)
                _ = LoadLyricsForPathAsync(files[index]);
            else
                SetLyrics(Array.Empty<LyricLine>());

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
        try { await playback.TogglePauseAsync(); Refresh(); }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        if (!CanControl) return;
        try { await playback.StopAsync(); Refresh(); }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private async Task PreviousAsync()
    {
        if (!HasPrevious) return;
        LastNavigationDirection = -1;
        if (IsShuffling && files.Count > 1)
        {
            shufflePosition = shufflePosition > 0 ? shufflePosition - 1 : shuffleOrder.Count - 1;
            index = shuffleOrder[shufflePosition];
        }
        else
        {
            index = index > 0 ? index - 1 : files.Count - 1;
        }
        await OpenCurrentAsync();
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        if (!HasNext) return;
        LastNavigationDirection = 1;
        if (IsShuffling && files.Count > 1)
        {
            if (shufflePosition + 1 < shuffleOrder.Count)
            {
                shufflePosition++;
                index = shuffleOrder[shufflePosition];
            }
            else if (RepeatMode == RepeatMode.All)
            {
                RebuildShuffleOrder(Random.Shared.Next(files.Count));
                index = shuffleOrder[0];
                shufflePosition = 0;
            }
        }
        else
        {
            index = index + 1 < files.Count ? index + 1 : 0;
        }
        await OpenCurrentAsync();
    }

    [RelayCommand]
    private void ToggleProperties()
    {
        if (AmmExtensionLoaded && HasMedia && Properties != null)
            PropertiesRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void OpenConvert()
    {
        if (CanOpenFileLocation && Properties != null)
            ConvertRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void OpenSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    public IReadOnlyList<string> QueuePaths => files;
    public int QueueIndex => index;
    public event EventHandler? QueueChanged;
    public event EventHandler? QueueShuffleChanging;

    public async Task SetQueuePathsAsync(IReadOnlyList<string> paths, int startIndex)
    {
        if (disposed || paths.Count == 0) return;
        folderScanVersion++;
        files.Clear();
        files.AddRange(paths);
        index = Math.Clamp(startIndex, 0, files.Count - 1);
        if (files.Count <= 1) { IsShuffling = false; shuffleOrder.Clear(); shufflePosition = 0; }
        else if (IsShuffling) { RebuildShuffleOrder(index); }
        RebuildQueueItems();
        await OpenCurrentAsync();
    }

    public void UpdateQueuePaths(IReadOnlyList<string> paths, int currentIndex)
    {
        if (disposed || paths.Count == 0) return;
        folderScanVersion++;
        files.Clear();
        files.AddRange(paths);
        index = Math.Clamp(currentIndex, 0, files.Count - 1);
        if (files.Count <= 1) { IsShuffling = false; shuffleOrder.Clear(); shufflePosition = 0; }
        else if (IsShuffling) { RebuildShuffleOrder(index); }
        RebuildQueueItems();
        NotifyNavigation();
    }

    public void EnqueuePaths(IReadOnlyList<string> paths, bool playNext)
    {
        if (disposed || paths.Count == 0) return;
        if (!HasMedia)
        {
            _ = SetQueuePathsAsync(paths, 0);
            return;
        }
        var insertAt = playNext ? Math.Min(index + 1, files.Count) : files.Count;
        files.InsertRange(insertAt, paths);
        if (IsShuffling && files.Count > 1) RebuildShuffleOrder(index);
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

    public Rise.Amm.MediaTagData? CreatePropertiesDataForPath(string path)
    {
        var amm = Rise.App.Player.Extensions.AmmExtensionHost.Provider;
        if (amm == null || string.IsNullOrWhiteSpace(path)) return null;
        if (Properties != null && string.Equals(Properties.Path, path, StringComparison.OrdinalIgnoreCase))
            return CreatePropertiesData();
        if (!File.Exists(path)) return null;
        var fi = new FileInfo(path);
        var artwork = EmbeddedArtwork.Read(path);
        var isVideo = artwork.IsVideo ?? false;
        var input = new Rise.Amm.MediaTagInput(path, Path.GetFileNameWithoutExtension(path), "", "", fi.Length, isVideo, false, artwork.Data, "", "", Array.Empty<Rise.Amm.MediaTrackSummary>());
        return amm.Read(input);
    }

    public Rise.Amm.MediaTagData? CreatePropertiesData()
    {
        var amm = Rise.App.Player.Extensions.AmmExtensionHost.Provider;
        if (amm == null || Properties == null) return null;
        var tracks = AudioTracks.Concat(SubtitleTracks).Concat(VideoTracks)
            .Select(t => new Rise.Amm.MediaTrackSummary(t.Type.ToString(), t.Label, t.Width, t.Height))
            .ToArray();
        var lyricsText = LyricsLines.Count > 0
            ? string.Join(Environment.NewLine, LyricsLines.Select(l => l.Text))
            : "";
        var input = new Rise.Amm.MediaTagInput(
            Properties.Path, Properties.Title, Properties.Artist, Properties.Album,
            Properties.Size, Properties.IsVideo, Properties.IsStream,
            Properties.AlbumArt, Properties.SizeText, lyricsText, tracks);
        return amm.Read(input);
    }

    public async Task<(bool Success, string? Error)> SaveMediaTagsAsync(Rise.Amm.MediaTagUpdate update)
    {
        var amm = Rise.App.Player.Extensions.AmmExtensionHost.Provider;
        if (amm == null) return (false, Strings.Get("Vm_Amm_Not_Installed.Text"));
        var isCurrent = Properties != null && string.Equals(Properties.Path, update.Path, StringComparison.OrdinalIgnoreCase);
        if (!isCurrent)
        {
            try
            {
                await amm.SaveAsync(update);
                return (true, null);
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        var state = playback.GetState();
        try
        {
            await playback.StopAsync();
            await amm.SaveAsync(update);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            try
            {
                MediaProperties reloaded;
                if (playback is IVisualisationPlaybackService vis)
                    reloaded = await vis.OpenAsync(update.Path, EffectiveVisualisation, state.Position, !state.IsPlaying);
                else
                {
                    reloaded = await playback.OpenAsync(update.Path);
                    if (state.Position > 0) playback.Seek(state.Position);
                    if (!state.IsPlaying) await playback.TogglePauseAsync();
                }
                Properties = reloaded;
                IsPlaying = state.IsPlaying;
                    PlayPauseText = state.IsPlaying ? Strings.Get("Vm_Pause.Text") : Strings.Get("Vm_Play.Text");
                }
            catch (Exception ex) { Report(ex); }
        }
    }

    [RelayCommand]
    private void ToggleQueue()
    {
        ShowQueue = !ShowQueue;
        if (ShowQueue) ShowLyrics = false;
    }

    [RelayCommand]
    private void ToggleLyrics()
    {
        if (!CanShowLyrics) return;
        ShowLyrics = !ShowLyrics;
        if (ShowLyrics) ShowQueue = false;
    }

    [RelayCommand]
    private async Task LoadLrcAsync()
    {
        try
        {
            var selected = await picker.PickFilesAsync(LyricExtensions);
            if (selected.Count == 0) return;
            var content = await File.ReadAllTextAsync(selected[0]);
            SetLyrics(LyricFileLoader.ParseSynced(content));
        }
        catch (Exception ex) { Report(ex); }
    }

    public void SetLyrics(IReadOnlyList<LyricLine> lines)
    {
        ++lyricsVersion;
        LyricsLines.Clear();
        foreach (var line in lines) LyricsLines.Add(line);
        RebuildDisplayLyrics();
        ActiveLyricLine = null;
        NotifyLyricsGates();
        LyricsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadLyricsForPathAsync(string path)
    {
        var token = ++lyricsVersion;
        LyricsLines.Clear();
        DisplayLyricsLines.Clear();
        LyricsSource = "";
        LyricsSubmitter = "";
        LyricsSubmitterKeyId = "";
        LyricsVideoId = "";
        ActiveLyricLine = null;
        SetLoadingLyrics(true);
        NotifyLyricsGates();
        LyricsChanged?.Invoke(this, EventArgs.Empty);

        var lines = await Task.Run(() => LyricFileLoader.LoadForMedia(path));
        if (disposed || token != lyricsVersion) return;

        var current = Properties;
        var provider = LyricsExtensionHost.Provider;
        if (provider != null && lines.Count == 0 && current?.Path == path && PlayerSettings.LoadLyricsInternetFallback())
        {
            var duration = await Task.Run(() => LyricFileLoader.GetDurationSeconds(path));
            if (PlayerSettings.LoadLyricsUnison())
            {
                var plain = await provider.FetchPlainAsync(current.Title, current.Artist, current.Album, duration);
                if (disposed || token != lyricsVersion) return;
                var referenceLines = plain?.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
                var unison = await provider.FetchUnisonAsync(current.Title, current.Artist, current.Album, referenceLines);
                if (disposed || token != lyricsVersion) return;
                if (unison != null)
                {
                    lines = unison.Lines;
                    LyricsSource = Strings.Get("Vm_Lyrics_Unison.Text");
                    LyricsSubmitter = unison.Submitter;
                    LyricsSubmitterKeyId = unison.SubmitterKeyId;
                    LyricsVideoId = unison.VideoId;
                }
            }

            if (lines.Count == 0 && PlayerSettings.LoadLyricsLrclib())
            {
                var online = await provider.FetchLrclibAsync(current.Title, current.Artist, current.Album, duration);
                if (disposed || token != lyricsVersion) return;
                if (online != null)
                {
                    lines = online.Lines;
                    LyricsSource = Strings.Get("Vm_Lyrics_Lrclib.Text");
                    LyricsSubmitter = "";
                    if (PlayerSettings.LoadLyricsEmbed())
                    {
                        var syncedText = online.SyncedText;
                        _ = Task.Run(() => LyricFileLoader.TryEmbed(path, syncedText));
                    }
                }
            }
        }

        foreach (var line in lines) LyricsLines.Add(line);
        RebuildDisplayLyrics();
        SetLoadingLyrics(false);
        NotifyLyricsGates();
        if (!HasLyrics && ShowLyrics) ShowLyrics = false;
        LyricsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetLoadingLyrics(bool loading)
    {
        if (IsLoadingLyrics == loading) return;
        IsLoadingLyrics = loading;
        OnPropertyChanged(nameof(IsLoadingLyrics));
        OnPropertyChanged(nameof(CanShowLyrics));
    }

    private void NotifyLyricsGates()
    {
        OnPropertyChanged(nameof(HasLyrics));
        OnPropertyChanged(nameof(NoLyricsVisibility));
        OnPropertyChanged(nameof(CanShowLyrics));
    }

    public long CurrentPositionMs => HasMedia && !IsBusy && !disposed ? playback.GetState().Position : 0;

    public void SyncLyrics()
    {
        if (HasMedia && !IsBusy && !disposed) UpdateActiveLyric(playback.GetState().Position);
    }

    private void RebuildDisplayLyrics()
    {
        DisplayLyricsLines.Clear();
        if (LyricsLines.Count == 0) return;

        var first = LyricsLines.FirstOrDefault(l => l.HasTimestamp);
        if (first != null && first.TimeMs > 0)
            DisplayLyricsLines.Add(new LyricLine(0, "..."));

        foreach (var line in LyricsLines) DisplayLyricsLines.Add(line);

        var credits = BuildCreditsText();
        if (!string.IsNullOrEmpty(credits))
        {
            var last = LyricsLines.LastOrDefault(l => l.HasTimestamp);
            var creditsMs = (last?.TimeMs ?? 0) + 1;
            DisplayLyricsLines.Add(new LyricLine(creditsMs, credits, hasTimestamp: last != null));
        }
    }

    private string BuildCreditsText()
    {
        if (Properties == null) return "";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Properties.Title)) parts.Add(Properties.Title);
        if (!string.IsNullOrWhiteSpace(Properties.Album)) parts.Add(Properties.Album);
        if (!string.IsNullOrWhiteSpace(Properties.Artist)) parts.Add(Properties.Artist);
        try
        {
            using var tagFile = TagLib.File.Create(Properties.Path);
            var writers = tagFile.Tag.Composers?.Where(w => !string.IsNullOrWhiteSpace(w)).ToArray() ?? Array.Empty<string>();
            if (writers.Length > 0) parts.Add(Strings.Format("Vm_Written_By.Text", string.Join(", ", writers)));
        }
        catch { }
        return string.Join(Environment.NewLine, parts);
    }

    private void UpdateActiveLyric(long positionMs)
    {
        if (DisplayLyricsLines.Count == 0) return;
        LyricLine? current = null;
        for (var i = 0; i < DisplayLyricsLines.Count; i++)
        {
            var line = DisplayLyricsLines[i];
            if (!line.HasTimestamp) continue;
            if (line.TimeMs <= positionMs + 150) current = line;
            else break;
        }
        if (ReferenceEquals(current, ActiveLyricLine)) return;
        ActiveLyricLine = current;
        ActiveLyricLineChanged?.Invoke(this, ActiveLyricLine);
    }

    [RelayCommand]
    private async Task PlayQueueItemAsync(QueueItem? item)
    {
        if (item == null || IsBusy || item.Index < 0 || item.Index >= files.Count) return;
        if (item.Index == index)
        {
            await TogglePauseAsync();
            return;
        }
        index = item.Index;
        if (IsShuffling && files.Count > 1) RebuildShuffleOrder(index);
        await OpenCurrentAsync();
    }

    [RelayCommand]
    private async Task RemoveQueueItemAsync(QueueItem? item)
    {
        if (item == null || IsBusy || item.Index < 0 || item.Index >= files.Count) return;
        if (files.Count == 1)
        {
            await CloseMediaAsync();
            return;
        }
        var removed = item.Index;
        files.RemoveAt(removed);
        if (removed < index) index--;
        else if (removed == index)
        {
            if (index >= files.Count) index = files.Count - 1;
            if (IsShuffling && files.Count > 1) RebuildShuffleOrder(index);
            await OpenCurrentAsync();
            return;
        }
        if (files.Count <= 1)
        {
            IsShuffling = false;
            shuffleOrder.Clear();
            shufflePosition = 0;
        }
        else if (IsShuffling) RebuildShuffleOrder(index);
        RebuildQueueItems();
        NotifyNavigation();
    }

    private void MoveQueueItem(QueueItem? item, int offset)
    {
        if (item == null || IsBusy || item.Index < 0 || item.Index >= files.Count) return;
        var from = item.Index;
        var to = from + offset;
        if (to < 0 || to >= files.Count) return;
        (files[from], files[to]) = (files[to], files[from]);
        if (index == from) index = to;
        else if (index == to) index = from;
        if (IsShuffling && files.Count > 1) RebuildShuffleOrder(index);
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
        if (item == null || item.Index < 0 || item.Index >= files.Count) return;
        var path = files[item.Index];
        if (MediaSource.IsStream(path) || MediaSource.IsDisc(path) || !File.Exists(path)) return;
        try
        {
            ShellLauncher.RevealInExplorer(path);
        }
        catch (Exception ex) { Report(ex); }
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
            files.AddRange(valid);
            if (IsShuffling && files.Count > 1) RebuildShuffleOrder(index);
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
        try
        {
            var temp = Path.Combine(Path.GetTempPath(), $"rise_snap_{Guid.NewGuid():N}.png");
            if (!CaptureSnapshotToFile(temp, "png")) return;
            await clipboardImage.SetImageFromFileAsync(temp);
            StatusMessage = Strings.Get("Ui_Snapshot_Copied.Text");
        }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private async Task SaveSnapshotAs()
    {
        if (!CanSetVideoFit || !CanUseAdvanced) return;
        try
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
            if (CaptureSnapshotToFile(path, fmt))
                StatusMessage = Strings.Format("Ui_Snapshot_Saved.Text", path);
        }
        catch (Exception ex) { Report(ex); }
    }

    public bool CaptureSnapshotToFile(string path, string format = "png")
    {
        if (!CanSetVideoFit || !CanUseAdvanced) return false;
        var ok = false;
        UseAdvanced(service =>
        {
            service.WriteProperty("screenshot-format", format);
            service.WriteProperty("screenshot-png-compression", "0");
            var escaped = path.Replace("\\", "\\\\").Replace("\"", "\\\"");
            service.ExecuteCommand($"screenshot-to-file \"{escaped}\" video");
            ok = File.Exists(path);
        });
        return ok;
    }

    [RelayCommand]
    private void OpenMpvPluginsFolder() => MpvPluginStore.OpenFolder();

    [RelayCommand]
    private async Task AddMpvPlugin()
    {
        try
        {
            var imported = await MpvPluginStore.PickAndImportAsync(picker);
            if (imported.Count == 0) return;
            if (CanUseAdvanced)
            {
                UseAdvanced(service =>
                {
                    foreach (var script in imported)
                    {
                        var escaped = script.Replace("\\", "\\\\").Replace("\"", "\\\"");
                        service.ExecuteCommand($"load-script \"{escaped}\"");
                    }
                });
            }
            StatusMessage = Strings.Format("Vm_Loaded_Plugins.Text", imported.Count);
        }
        catch (Exception ex) { Report(ex); }
    }

    public bool LyricsExtensionLoaded => LyricsExtensionHost.Provider != null;
    public bool AmmExtensionLoaded => AmmExtensionHost.Provider != null;
    public bool CanShowLyrics => LyricsExtensionLoaded && IsMusic && (HasLyrics || IsLoadingLyrics);

    // Installs a local package that the caller has already confirmed with the user.
    public bool InstallLocalExtension(string path)
    {
        try
        {
            var manifest = ExtensionStore.InstallLocalPackage(path);
            RaiseExtensionState();
            RefreshShellMenu();
            StatusMessage = Strings.Format("Vm_Installed_Extension.Text", manifest.Name, manifest.Version);
            return true;
        }
        catch (Exception ex) { Report(ex); return false; }
    }

    internal async Task<bool> InstallFromCatalogAsync(CatalogEntry entry)
    {
        try
        {
            var manifest = await ExtensionStore.InstallFromCatalogAsync(entry);
            RaiseExtensionState();
            RefreshShellMenu();
            StatusMessage = Strings.Format("Vm_Installed_Extension.Text", manifest.Name, manifest.Version);
            return true;
        }
        catch (Exception ex) { Report(ex); return false; }
    }

    public bool RemoveExtension(string id, string displayName)
    {
        try
        {
            var result = ExtensionStore.Uninstall(id);
            if (result == ExtensionStore.RemoveResult.NotFound) return false;
            if (id == ExtensionStore.LyricsExtensionId)
            {
                LyricsExtensionHost.Provider = null;
                LyricsExtensionHost.View = null;
            }
            if (id == ExtensionStore.AmmExtensionId)
            {
                AmmExtensionHost.Provider = null;
            }
            if (id == ExtensionStore.VisualiserExtensionId)
            {
                VisualiserExtensionHost.Renderer = null;
            }
            if (id == ExtensionStore.GitHubExtensionId)
            {
                GitHubExtensionHost.Provider = null;
            }
            RaiseExtensionState();
            RefreshShellMenu();
            StatusMessage = result == ExtensionStore.RemoveResult.PendingRestart
                ? Strings.Format("Vm_Removed_Pending_Restart.Text", displayName)
                : Strings.Format("Vm_Removed.Text", displayName);
            return true;
        }
        catch (Exception ex) { Report(ex); return false; }
    }

    // Extension providers are swapped at runtime, so every value derived from them must notify its bindings.
    private void RaiseExtensionState()
    {
        OnPropertyChanged(nameof(LyricsExtensionLoaded));
        OnPropertyChanged(nameof(AmmExtensionLoaded));
        OnPropertyChanged(nameof(CanShowLyrics));
        OnPropertyChanged(nameof(VisualiserExtensionLoaded));
        OnPropertyChanged(nameof(CanVisualise));
        LyricsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void RefreshShellMenu()
    {
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { ShellContextMenuRegistrar.Register(); }
            catch { }
        });
    }

    [RelayCommand]
    private Task LoadExternalSubtitleAsync() =>
        LoadExternalTrackAsync(MediaFormats.SubtitleExtensions, "sub-add", "Vm_Loaded_Subtitle.Text");

    private static readonly string[] LyricExtensions = [".lrc", ".elrc"];

    [RelayCommand]
    private Task LoadExternalAudioAsync() =>
        LoadExternalTrackAsync(MediaFormats.AudioExtensions, "audio-add", "Vm_Loaded_Audio.Text");

    private async Task LoadExternalTrackAsync(IReadOnlyList<string> extensions, string mpvCommand, string loadedStatusKey)
    {
        if (!CanUseAdvanced || IsBusy) return;
        try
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
        }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private async Task CloseMediaAsync()
    {
        if (IsBusy || disposed) return;
        IsBusy = true;
        try
        {
            await playback.StopAsync();
            files.Clear();
            shuffleOrder.Clear();
            index = 0;
            shufflePosition = 0;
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

    private void OnPlaybackCompleted(object? sender, EventArgs args) => dispatcher.Enqueue(AdvanceQueue);

    private void OnOverlapTrackAdvanced(object? sender, string path) => dispatcher.Enqueue(() =>
    {
        if (disposed || files.Count == 0) return;
        var next = FindNextIndex();
        if (next < 0 || files[next] != path) return;
        if (IsShuffling && files.Count > 1)
        {
            shufflePosition++;
            index = shuffleOrder[shufflePosition];
        }
        else
        {
            index = next;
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
            if (disposed || !HasMedia || index < 0 || index >= files.Count || files[index] != path) return;
            Properties = props;
            RecentlyPlayedStore.Record(props);
            RefreshRecentlyPlayed();
        });
    }

    // The index the queue would move to next, or -1 when there is no next track.
    private int FindNextIndex()
    {
        if (IsShuffling && files.Count > 1)
        {
            if (shufflePosition + 1 < shuffleOrder.Count) return shuffleOrder[shufflePosition + 1];
            return -1;
        }
        if (index + 1 < files.Count) return index + 1;
        return RepeatMode == RepeatMode.All && files.Count > 0 ? 0 : -1;
    }

    private void UpdateNextPath()
    {
        if (playback is not MpvPlaybackService mpv) return;
        var next = RepeatMode == RepeatMode.One ? -1 : FindNextIndex();
        mpv.SetNextPath(next >= 0 ? files[next] : null);
    }

    private async void AdvanceQueue()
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

    public string QueuePosition => HasMedia ? $"{index + 1} of {files.Count}" : "";

    public void Seek(double milliseconds)
    {
        if (!CanControl || !CanSeek) return;
        try { playback.Seek((long)Math.Clamp(milliseconds, 0, Duration)); Refresh(); }
        catch (Exception ex) { Report(ex); }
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
            case VirtualKey.I when AmmExtensionLoaded && HasMedia:
                TogglePropertiesCommand.Execute(null);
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
            UpdateActiveLyric(state.Position);
            IsPlaying = state.IsPlaying;
            PlayPauseText = state.IsPlaying ? Strings.Get("Vm_Pause.Text") : Strings.Get("Vm_Play.Text");
            TransportStateChanged?.Invoke(this, EventArgs.Empty);
            CanSeek = state.IsSeekable;
            Duration = Math.Max(1, state.Duration);
            Position = Math.Clamp(state.Position, 0, Duration);
            CurrentTimeText = FormatTime(state.Position);
            TotalTimeText = state.Duration > 0 && (state.IsSeekable || Properties?.IsStream != true)
                ? FormatTime(state.Duration)
                : Strings.Get("Vm_Live.Text");
            var remainingTime = showRemainingTime && state.Duration > 0 ? "-" + FormatTime(Math.Max(0, state.Duration - state.Position)) : CurrentTimeText;
            Elapsed = state.Duration > 0 && (state.IsSeekable || Properties?.IsStream != true)
                ? $"{remainingTime} / {TotalTimeText}"
                : $"{CurrentTimeText} / {Strings.Get("Vm_Streaming.Text")}";
            if (playback is IAdvancedPlaybackService advanced)
            {
                AvailableFeatures = advanced.GetAvailableFeatures();
                if (CanUseAdvanced)
                {
                    SubtitleText = ReadOptionalProperty(advanced, "sub-text").Trim();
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
        VideoTracks = Array.Empty<PlaybackTrack>();
        IsMuted = false;
        AspectOverride = "-1";
        chaptersLoaded = false;
        ChapterPositions = Array.Empty<double>();
        Chapters = Array.Empty<ChapterItem>();
        CurrentChapter = null;
        AvailableFeatures = PlaybackRequirement.None;
        ApplyVisualiserPalette(value?.AlbumArt);
    }

    public IReadOnlyList<RecentlyPlayedItem> RecentlyPlayed { get; private set; } = Array.Empty<RecentlyPlayedItem>();

    public bool HasRecentlyPlayed => RecentlyPlayed.Count > 0;

    internal void RefreshRecentlyPlayed()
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
            Error = $"'{item.Title}' is no longer at its saved location.";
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
        if (QueueItems.Count != files.Count)
        {
            RebuildQueueItems();
            return;
        }
        for (var i = 0; i < QueueItems.Count; i++)
            QueueItems[i].IsCurrent = i == index;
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
        var order = IsShuffling && shuffleOrder.Count == files.Count
            ? shuffleOrder
            : Enumerable.Range(0, files.Count);
        foreach (var i in order)
        {
            var tags = ReadQueueTags(files[i]);
            var title = i == index && HasMedia && Properties != null && !string.IsNullOrWhiteSpace(Properties.Title)
                ? Properties.Title
                : tags.Title;
            QueueItems.Add(new QueueItem(i, files[i], title, tags.Artist, tags.Album, tags.Artwork, i == index));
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

    private void RebuildShuffleOrder(int current)
    {
        shuffleOrder.Clear();
        if (files.Count == 0) return;
        shuffleOrder.Add(current);
        var remaining = Enumerable.Range(0, files.Count).Where(i => i != current).ToList();
        for (var i = remaining.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (remaining[i], remaining[j]) = (remaining[j], remaining[i]);
        }
        shuffleOrder.AddRange(remaining);
        shufflePosition = 0;
        OnPropertyChanged(nameof(CanUseAdvanced));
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


    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        playback.Failed -= OnPlaybackFailed;
        if (playback is IPlaybackCompletionSource completion) completion.Completed -= OnPlaybackCompleted;
        playback.Dispose();
    }
}
