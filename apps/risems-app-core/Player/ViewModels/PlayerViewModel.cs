using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rise.Amm;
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
    private readonly IPlaybackService playback;
    private readonly IFilePicker picker;
    private readonly IFolderPicker folderPicker;
    private readonly IUiDispatcher dispatcher;
    private readonly List<string> files = new();
    public ObservableCollection<QueueItem> QueueItems { get; } = new();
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

    public event EventHandler? StreamRequested;
    public event EventHandler? PropertiesRequested;
    public event EventHandler? ConvertRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? BackdropChanged;
    public void NotifyBackdropChanged() => BackdropChanged?.Invoke(this, EventArgs.Empty);
    public event EventHandler? FullScreenRequested;
    public event EventHandler? AdvancedConsoleRequested;
    public event EventHandler? AddCustomVisualiserRequested;
    public event EventHandler? AddMpvPluginRequested;
    public event EventHandler? CopySnapshotRequested;
    public event EventHandler? SaveSnapshotRequested;
    public event EventHandler? LoadLrcRequested;
    public event EventHandler? LyricsChanged;
    public event EventHandler<LyricLine?>? ActiveLyricLineChanged;
    public event EventHandler? VisualisationChanging;
    public event EventHandler? VisualisationChanged;
    public event EventHandler? PlaybackEnded;

    public PlayerViewModel(IPlaybackService playback, IFilePicker picker, IFolderPicker folderPicker, IUiDispatcher dispatcher)
    {
        this.playback = playback;
        this.picker = picker;
        this.folderPicker = folderPicker;
        this.dispatcher = dispatcher;
        playback.Failed += OnPlaybackFailed;
        if (playback is IPlaybackCompletionSource completion) completion.Completed += OnPlaybackCompleted;
        var (savedVis, savedVisMode, savedLayout) = PlayerSettings.Load();
        restoringSettings = true;
        try
        {
            Visualisation = savedVis;
            VisualiserMode = savedVisMode;
            LayoutMode = savedLayout;
        }
        finally { restoringSettings = false; }
        ClassicVisualiser.TransparentBackground = !VisualiserMode;
        ClassicVisualiser.UseAlbumArtColors = PlayerSettings.LoadUseAlbumArtVisualiserColors();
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
    [NotifyPropertyChangedFor(nameof(WmpSubtitle))]
    [NotifyPropertyChangedFor(nameof(FullTrackInfoSummary))]
    [NotifyPropertyChangedFor(nameof(CanUseAdvanced))]
    [NotifyPropertyChangedFor(nameof(CanMute))]
    [NotifyPropertyChangedFor(nameof(CanRepeat))]
    [NotifyPropertyChangedFor(nameof(CanSelectAudioTracks))]
    [NotifyPropertyChangedFor(nameof(CanSelectSubtitleTracks))]
    public partial MediaProperties? Properties { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    public partial string PlayPauseText { get; set; } = "Play";
    [ObservableProperty] public partial bool IsPlaying { get; set; }
    [ObservableProperty] public partial bool CanSeek { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMute))]
    public partial bool CanSetVolume { get; set; }
    [ObservableProperty] public partial double Position { get; set; }
    [ObservableProperty] public partial double Duration { get; set; } = 1;
    [ObservableProperty] public partial string Elapsed { get; set; } = "0:00 / 0:00";
    [ObservableProperty] public partial string CurrentTimeText { get; set; } = "0:00";
    [ObservableProperty] public partial string TotalTimeText { get; set; } = "0:00";
    [ObservableProperty] public partial bool ShowTrackInfoInMenu { get; set; }

    public string FullTrackInfoSummary => Properties == null ? "" : string.IsNullOrWhiteSpace(WmpSubtitle)
        ? Properties.Title
        : $"{Properties.Title} — {WmpSubtitle}";
    private int volume = 100;
    public int Volume
    {
        get => volume;
        set
        {
            if (!SetProperty(ref volume, value)) return;
            OnPropertyChanged(nameof(MuteGlyph));
            try { if (CanSetVolume) playback.Volume = Math.Clamp(value, 0, 100); }
            catch (Exception ex) { Report(ex); }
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
    public string FullScreenText => IsFullScreen ? "Exit fullscreen (Esc or F11)" : "Fullscreen (F11)";
    public string FullScreenGlyph => IsFullScreen ? "\uE73F" : "\uE740";
    [ObservableProperty] public partial string AdvancedOutput { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomedToFill))]
    [NotifyPropertyChangedFor(nameof(VideoFitText))]
    [NotifyPropertyChangedFor(nameof(VideoFitGlyph))]
    public partial VideoFitMode FitMode { get; set; }
    public bool IsZoomedToFill => FitMode == VideoFitMode.Fill;
    public string VideoFitText => IsZoomedToFill ? "Original fit" : "Zoom to fill";
    public string VideoFitGlyph => IsZoomedToFill ? "\uE73F" : "\uE799";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MuteGlyph))]
    [NotifyPropertyChangedFor(nameof(MuteText))]
    public partial bool IsMuted { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRepeating))]
    [NotifyPropertyChangedFor(nameof(RepeatOffSlashVisibility))]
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
    [NotifyPropertyChangedFor(nameof(ShuffleOffSlashVisibility))]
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
    public string MuteText => IsMuted ? "Unmute" : "Mute";
    public bool CanUseAdvanced => CanControl && playback is IAdvancedPlaybackService
        && Properties != null && !MediaSource.IsMidi(Properties.Path);
    public bool CanMute => CanUseAdvanced && CanSetVolume;
    public bool CanRepeat => CanControl;
    public bool IsRepeating => RepeatMode != RepeatMode.Off;
    public Microsoft.UI.Xaml.Visibility RepeatOffSlashVisibility =>
        (!CanRepeat || !IsRepeating) ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public Microsoft.UI.Xaml.Visibility ShuffleOffSlashVisibility =>
        (!CanShuffle || !IsShuffling) ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public string RepeatGlyph => RepeatMode == RepeatMode.One ? "\uE8ED" : "\uE8EE";
    public string RepeatText => RepeatMode switch
    {
        RepeatMode.All => "Repeat all",
        RepeatMode.One => "Repeat one",
        _ => "Repeat off"
    };
    public bool CanSelectAudioTracks => CanUseAdvanced && !IsVisualising && AudioTracks.Count > 0;
    public bool CanSelectSubtitleTracks => CanUseAdvanced && SubtitleTracks.Count > 0;
    public bool CanSelectVideoTracks => CanUseAdvanced && VideoTracks.Count > 1;
    public bool CanSetVideoFit => CanControl && Properties?.IsVideo == true;
    public bool CanFullScreen => CanControl;
    public bool CanShowTracks => CanUseAdvanced && Properties?.IsVideo == true;
    public bool IsMusic => HasMedia && Properties?.IsVideo != true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WmpLayoutVisibility))]
    public partial PlayerLayoutMode LayoutMode { get; set; }

    partial void OnLayoutModeChanged(PlayerLayoutMode value)
    {
        if (!restoringSettings) PlayerSettings.Save(Visualisation, VisualiserMode, value);
    }

    public string WmpLayoutVisibility => LayoutMode == PlayerLayoutMode.WindowsMediaPlayer ? "Visible" : "Collapsed";
    public string WmpSubtitle => Properties == null ? "" : string.Join(" • ", new[] { Properties.Artist, Properties.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private static async Task UpdateVisualiserAccentAsync(byte[]? albumArt)
    {
        if (albumArt == null || albumArt.Length == 0)
        {
            ClassicVisualiser.AlbumArtAccentColor = null;
            return;
        }
        try
        {
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(albumArt);
                await writer.StoreAsync();
            }
            stream.Seek(0);
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            var transform = new Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = 16, ScaledHeight = 16 };
            var pixelProvider = await decoder.GetPixelDataAsync(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                transform,
                Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation,
                Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
            var bytes = pixelProvider.DetachPixelData();
            long rSum = 0, gSum = 0, bSum = 0, count = 0;
            for (int i = 0; i + 3 < bytes.Length; i += 4)
            {
                byte b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
                int max = Math.Max(r, Math.Max(g, b));
                int min = Math.Min(r, Math.Min(g, b));
                if (max > 35 && max - min > 20)
                {
                    rSum += r; gSum += g; bSum += b; count++;
                }
            }
            if (count == 0)
            {
                for (int i = 0; i + 3 < bytes.Length; i += 4)
                {
                    bSum += bytes[i]; gSum += bytes[i + 1]; rSum += bytes[i + 2]; count++;
                }
            }
            ClassicVisualiser.AlbumArtAccentColor = count > 0
                ? ((byte)(rSum / count), (byte)(gSum / count), (byte)(bSum / count))
                : null;
        }
        catch
        {
            ClassicVisualiser.AlbumArtAccentColor = null;
        }
    }

    [RelayCommand]
    private void SelectPlayerLayout(string option)
    {
        if (Enum.TryParse<PlayerLayoutMode>(option, out var mode) && Enum.IsDefined(mode))
            LayoutMode = mode;
    }
    [ObservableProperty] public partial bool ShowLyrics { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLyrics))]
    [NotifyPropertyChangedFor(nameof(NoLyricsVisibility))]
    public partial LyricLine? ActiveLyricLine { get; set; }
    public bool HasLyrics => LyricsLines.Count > 0;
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
            Error = "This action is unavailable for the current tracks or stream.";
            return;
        }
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
        else Error = $"Unknown video fit: {option}";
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
            Error = "The selected track is no longer available.";
            return;
        }
        UseAdvanced(service =>
        {
            service.WriteProperty(property, option);
            try
            {
                if (property == "sid" && option != "no") service.WriteProperty("sub-visibility", "yes");
            }
            finally { Refresh(); }
        });
    }

    private static bool IsMpvEnabled(string value) => value != "no" && value != "0" && value.Length != 0;

    public void RunAdvancedCommand(string command) => UseAdvanced(service =>
    {
        service.ExecuteCommand(command);
        AdvancedOutput = "Command sent to mpv. Playback errors are shown above the controls.";
        Refresh();
    });

    public void QueryAdvancedProperty(string name) => UseAdvanced(service => AdvancedOutput = service.ReadProperty(name));
    public void SetAdvancedProperty(string name, string value) => UseAdvanced(service =>
    {
        service.WriteProperty(name, value);
        AdvancedOutput = $"{name} = {service.ReadProperty(name)}";
        Refresh();
    });

    [RelayCommand]
    private void ClearAbLoop() => UseAdvanced(service =>
    {
        service.WriteProperty("ab-loop-a", "no");
        service.WriteProperty("ab-loop-b", "no");
        AdvancedOutput = "A / B loop cleared.";
    });

    private void UseAdvanced(Action<IAdvancedPlaybackService> action)
    {
        if (!CanUseAdvanced)
        {
            Error = "Open non-MIDI media before using mpv controls.";
            return;
        }
        Error = "";
        try { action((IAdvancedPlaybackService)playback); }
        catch (Exception ex) { AdvancedOutput = ex.Message; Report(ex); }
    }

    public string VideoVisibility => HasMedia && (Properties?.IsVideo == true || UsesVisualisation) ? "Visible" : "Collapsed";
    public string ArtworkVisibility => HasMedia && Properties?.IsVideo != true && (!UsesVisualisation || !VisualiserMode) ? "Visible" : "Collapsed";
    public string VisualiserBackdropVisibility => HasMedia && Properties?.IsVideo != true && UsesVisualisation && !VisualiserMode ? "Visible" : "Collapsed";
    public string PlayPauseGlyph => PlayPauseText == "Pause" ? "\uE62E" : "\uF5B0";
    public bool CanControl => HasMedia && !IsBusy;
    public bool HasMultipleFiles => HasMedia && files.Count > 1;
    public bool CanShuffle => CanControl && files.Count > 1;
    public bool HasPrevious => CanControl && files.Count > 1 && (RepeatMode == RepeatMode.All || (IsShuffling ? shufflePosition > 0 : index > 0));
    public bool HasNext => CanControl && files.Count > 1 && (RepeatMode == RepeatMode.All || (IsShuffling ? shufflePosition + 1 < shuffleOrder.Count : index + 1 < files.Count));
    private bool SupportsVisualisation => playback is IVisualisationPlaybackService && Properties is { IsVideo: false }
        && !MediaSource.IsMidi(Properties.Path);
    private bool UsesVisualisation => SupportsVisualisation && Visualisation != AudioVisualisation.AlbumArt;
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
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{files[index]}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Report(ex); }
    }

    public string VideoControlsVisibility => HasMedia && Properties?.IsVideo == true ? "Visible" : "Collapsed";
    public bool CanVisualise => CanControl && SupportsVisualisation;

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
        ClassicVisualiser.TransparentBackground = !value;
        PlayerSettings.Save(Visualisation, value, LayoutMode);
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
        if (!restoringSettings) PlayerSettings.Save(value, VisualiserMode, LayoutMode);
    }

    [RelayCommand]
    private Task ChangeVisualisationAsync(string option)
    {
        if (Enum.TryParse<AudioVisualisation>(option, out var selected) && Enum.IsDefined(selected))
            return SelectVisualisationAsync(selected);
        Error = $"Unknown audio display: {option}";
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
    private void AddCustomVisualiser() => AddCustomVisualiserRequested?.Invoke(this, EventArgs.Empty);

    public async Task ImportCustomVisualisersAsync(IntPtr owner)
    {
        try
        {
            var imported = await CustomVisualiserStore.PickAndCacheAsync(owner);
            OnPropertyChanged(nameof(CachedCustomVisualiser));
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

    [RelayCommand]
    private async Task SelectCustomVisualiserAsync()
    {
        if (CachedCustomVisualiser == null) return;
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
            Error = "No optical disc drive was found on this PC.";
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
            Error = $"Unable to open the folder: {ex.Message}";
        }
        finally { isPickingFolder = false; }
    }

    public async Task OpenAsync(IEnumerable<string> paths, bool scanFolder = true)
    {
        if (disposed) return;
        if (IsBusy)
        {
            Error = "Another file is still opening. Please try again.";
            return;
        }
        var selected = paths.ToArray();
        if (selected.Length == 0)
        {
            Error = "No media files were supplied.";
            return;
        }
        var unsupported = selected.FirstOrDefault(path => !MediaSource.IsSupported(path));
        if (unsupported != null)
        {
            Error = "Unsupported media source. Choose a supported file or enter a valid media URL.";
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
                ? await visualPlayback.OpenAsync(files[index], Visualisation)
                : await playback.OpenAsync(files[index]);
            if (disposed) return;
            HasMedia = true;
            if (!string.IsNullOrEmpty(Properties.ArtworkError)) Error = Properties.ArtworkError;
            CanSetVolume = playback.CanSetVolume;
            if (CanSetVolume) playback.Volume = Volume;
            if (CanUseAdvanced)
            {
                var eqState = EqualiserBridge.ReadState();
                lastEqualiserRevision = eqState.Revision;
                if (Enum.TryParse<SoundProfile>(eqState.Profile, out var syncedProfile) && Enum.IsDefined(syncedProfile))
                    SoundProfile = syncedProfile;
                ((IAdvancedPlaybackService)playback).WriteProperty("af", EqualiserBridge.BuildMpvFilter(eqState));
                ((IAdvancedPlaybackService)playback).WriteProperty("loop-file", RepeatMode == RepeatMode.One ? "inf" : "no");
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
        if (HasMedia && Properties != null)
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

    public MediaTagData? CreatePropertiesDataForPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (Properties != null && string.Equals(Properties.Path, path, StringComparison.OrdinalIgnoreCase))
            return CreatePropertiesData();
        if (!File.Exists(path)) return null;
        var fi = new FileInfo(path);
        var artwork = EmbeddedArtwork.Read(path);
        var isVideo = artwork.IsVideo ?? false;
        var input = new MediaTagInput(path, Path.GetFileNameWithoutExtension(path), "", "", fi.Length, isVideo, false, artwork.Data, "", "", Array.Empty<MediaTrackSummary>());
        return MediaTagService.Read(input);
    }

    public MediaTagData? CreatePropertiesData()
    {
        if (Properties == null) return null;
        var tracks = AudioTracks.Concat(SubtitleTracks).Concat(VideoTracks)
            .Select(t => new MediaTrackSummary(t.Type.ToString(), t.Label, t.Width, t.Height))
            .ToArray();
        var lyricsText = LyricsLines.Count > 0
            ? string.Join(Environment.NewLine, LyricsLines.Select(l => l.Text))
            : "";
        var input = new MediaTagInput(
            Properties.Path, Properties.Title, Properties.Artist, Properties.Album,
            Properties.Size, Properties.IsVideo, Properties.IsStream,
            Properties.AlbumArt, Properties.SizeText, lyricsText, tracks);
        return MediaTagService.Read(input);
    }

    public async Task<(bool Success, string? Error)> SaveMediaTagsAsync(MediaTagUpdate update)
    {
        var isCurrent = Properties != null && string.Equals(Properties.Path, update.Path, StringComparison.OrdinalIgnoreCase);
        if (!isCurrent)
        {
            try
            {
                await MediaTagService.SaveAsync(update);
                return (true, null);
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        var state = playback.GetState();
        try
        {
            await playback.StopAsync();
            await MediaTagService.SaveAsync(update);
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
                    reloaded = await vis.OpenAsync(update.Path, Visualisation, state.Position, !state.IsPlaying);
                else
                {
                    reloaded = await playback.OpenAsync(update.Path);
                    if (state.Position > 0) playback.Seek(state.Position);
                    if (!state.IsPlaying) await playback.TogglePauseAsync();
                }
                Properties = reloaded;
                IsPlaying = state.IsPlaying;
                PlayPauseText = state.IsPlaying ? "Pause" : "Play";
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
        if (!IsMusic) return;
        ShowLyrics = !ShowLyrics;
        if (ShowLyrics) ShowQueue = false;
    }

    [RelayCommand]
    private void LoadLrc() => LoadLrcRequested?.Invoke(this, EventArgs.Empty);

    public void SetLyrics(IReadOnlyList<LyricLine> lines)
    {
        ++lyricsVersion;
        LyricsLines.Clear();
        foreach (var line in lines) LyricsLines.Add(line);
        RebuildDisplayLyrics();
        ActiveLyricLine = null;
        OnPropertyChanged(nameof(HasLyrics));
        OnPropertyChanged(nameof(NoLyricsVisibility));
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
        OnPropertyChanged(nameof(HasLyrics));
        OnPropertyChanged(nameof(NoLyricsVisibility));
        LyricsChanged?.Invoke(this, EventArgs.Empty);

        var lines = await Task.Run(() => LrcParser.LoadForMedia(path));
        if (disposed || token != lyricsVersion) return;

        if (lines.Count == 0 && Properties?.Path == path && PlayerSettings.LoadLyricsInternetFallback())
        {
            if (PlayerSettings.LoadLyricsUnison())
            {
                var plain = await OnlineLyrics.TryFetchPlainAsync(path, Properties.Title, Properties.Artist, Properties.Album);
                if (disposed || token != lyricsVersion) return;
                var referenceLines = plain?.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
                var unison = await UnisonLyrics.TryFetchAsync(Properties.Title, Properties.Artist, Properties.Album, referenceLines);
                if (disposed || token != lyricsVersion) return;
                if (unison != null)
                {
                    lines = unison.Lines;
                    LyricsSource = "Lyrics from Unison";
                    LyricsSubmitter = unison.Submitter;
                    LyricsSubmitterKeyId = unison.SubmitterKeyId;
                    LyricsVideoId = unison.VideoId;
                }
            }

            if (lines.Count == 0 && PlayerSettings.LoadLyricsLrclib())
            {
                var online = await OnlineLyrics.TryFetchAsync(path, Properties.Title, Properties.Artist, Properties.Album);
                if (disposed || token != lyricsVersion) return;
                if (online != null)
                {
                    lines = online.Lines;
                    LyricsSource = "Lyrics from LRCLIB";
                    LyricsSubmitter = "";
                    if (PlayerSettings.LoadLyricsEmbed())
                    {
                        var syncedText = online.SyncedText;
                        _ = Task.Run(() => OnlineLyrics.TryEmbed(path, syncedText));
                    }
                }
            }
        }

        foreach (var line in lines) LyricsLines.Add(line);
        RebuildDisplayLyrics();
        OnPropertyChanged(nameof(HasLyrics));
        OnPropertyChanged(nameof(NoLyricsVisibility));
        LyricsChanged?.Invoke(this, EventArgs.Empty);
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
            if (writers.Length > 0) parts.Add("Written by " + string.Join(", ", writers));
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
            StatusMessage = $"Added {valid.Length} item(s) to queue.";
        }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private void CopySnapshot()
    {
        if (CanSetVideoFit && CanUseAdvanced) CopySnapshotRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SaveSnapshotAs()
    {
        if (CanSetVideoFit && CanUseAdvanced) SaveSnapshotRequested?.Invoke(this, EventArgs.Empty);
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
    private void AddMpvPlugin() => AddMpvPluginRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenMpvPluginsFolder() => MpvPluginStore.OpenFolder();

    public async Task ImportMpvPluginsAsync(IntPtr owner)
    {
        try
        {
            var imported = await MpvPluginStore.PickAndImportAsync(owner);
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
            StatusMessage = $"Loaded {imported.Count} mpv plugin(s).";
        }
        catch (Exception ex) { Report(ex); }
    }

    [RelayCommand]
    private async Task LoadExternalSubtitleAsync()
    {
        if (!CanUseAdvanced || IsBusy) return;
        try
        {
            var selected = await picker.PickAsync();
            if (selected.Count == 0) return;
            var escaped = selected[0].Replace("\\", "\\\\").Replace("\"", "\\\"");
            UseAdvanced(service =>
            {
                service.ExecuteCommand($"sub-add \"{escaped}\" select");
                Refresh();
                StatusMessage = $"Loaded subtitle: {Path.GetFileName(selected[0])}";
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

    private void SeekRelative(double deltaMilliseconds)
    {
        if (!CanControl || !CanSeek) return;
        var state = playback.GetState();
        Seek(state.Position + deltaMilliseconds);
    }

    public void Refresh()
    {
        if (!HasMedia || IsBusy || disposed) return;
        try
        {
            var state = playback.GetState();
            UpdateActiveLyric(state.Position);
            IsPlaying = state.IsPlaying;
            PlayPauseText = state.IsPlaying ? "Pause" : "Play";
            CanSeek = state.IsSeekable;
            Duration = Math.Max(1, state.Duration);
            Position = Math.Clamp(state.Position, 0, Duration);
            CurrentTimeText = FormatTime(state.Position);
            TotalTimeText = state.Duration > 0 && (state.IsSeekable || Properties?.IsStream != true)
                ? FormatTime(state.Duration)
                : "Live";
            Elapsed = state.Duration > 0 && (state.IsSeekable || Properties?.IsStream != true)
                ? $"{CurrentTimeText} / {TotalTimeText}"
                : $"{CurrentTimeText} / Streaming";
            if (playback is IAdvancedPlaybackService advanced)
            {
                AvailableFeatures = advanced.GetAvailableFeatures();
                if (CanUseAdvanced)
                {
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
        }
        catch (Exception ex) { Report(ex); }
    }

    partial void OnPropertiesChanged(MediaProperties? value)
    {
        AudioTracks = Array.Empty<PlaybackTrack>();
        SubtitleTracks = Array.Empty<PlaybackTrack>();
        VideoTracks = Array.Empty<PlaybackTrack>();
        IsMuted = false;
        AvailableFeatures = PlaybackRequirement.None;
        _ = UpdateVisualiserAccentAsync(value?.AlbumArt);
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
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildQueueItems()
    {
        QueueItems.Clear();
        for (var i = 0; i < files.Count; i++)
        {
            var title = i == index && HasMedia && Properties != null && !string.IsNullOrWhiteSpace(Properties.Title)
                ? Properties.Title
                : ReadQueueTitle(files[i]);
            QueueItems.Add(new QueueItem(i, files[i], title, i == index));
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string ReadQueueTitle(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            var tagTitle = file.Tag.Title;
            if (!string.IsNullOrWhiteSpace(tagTitle)) return tagTitle.Trim();
        }
        catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException or IOException or UnauthorizedAccessException)
        {
        }
        return MediaSource.DisplayName(path);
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
        if (!disposed) { Error = message; PlayPauseText = "Play"; }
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
