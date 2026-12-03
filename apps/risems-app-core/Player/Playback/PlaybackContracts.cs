using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Rise.App.Player;

public sealed record MediaProperties(string Path, string Title, string Artist, string Album,
    long Size, string Tracks)
{
    public bool IsVideo { get; init; }
    public bool IsStream { get; init; }
    public byte[]? AlbumArt { get; init; }
    public string ArtworkError { get; init; } = "";
    public string SizeText => IsStream ? "Network stream" : $"{Size:N0} bytes";
}

public readonly record struct PlaybackState(bool IsPlaying, bool IsSeekable, long Position, long Duration);

public enum RepeatMode
{
    Off,
    All,
    One
}

public enum PlayerLayoutMode
{
    Default,
    WindowsMediaPlayer
}

public enum AudioVisualisation
{
    AlbumArt,
    Alchemy,
    Bars,
    Scope,
    OceanMist,
    FireStorm,
    Battery,
    Ambience,
    Particle,
    Plenoptic,
    Custom
}
public enum SoundProfile { Off, Flat, BassBoost, Vocal, TrebleBoost, NightMode, Cinema }
public enum VideoFitMode { Fit, Fill, Height, Width, Stretch, Original }
public enum PlaybackTrackType { Audio, Subtitle, Video }

public sealed partial class QueueItem : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public QueueItem(int index, string path, string title, bool isCurrent)
    {
        Index = index;
        Path = path;
        Title = title;
        _isCurrent = isCurrent;
    }

    public int Index { get; }
    public string Path { get; }
    public string Title { get; }

    private bool _isCurrent;

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }
}

public sealed record PlaybackTrack(PlaybackTrackType Type, int Id, string Title, string Language, string Codec, bool IsSelected,
    int Width = 0, int Height = 0, long Bitrate = 0)
{
    public string Label
    {
        get
        {
            if (Type == PlaybackTrackType.Video)
            {
                var res = Height > 0 ? $"{Height}p" : (Width > 0 ? $"{Width}px" : $"Video {Id}");
                var rate = Bitrate > 0 ? $" ({Bitrate / 1000.0:0} kbps)" : "";
                var codec = string.IsNullOrWhiteSpace(Codec) ? "" : $" [{Codec}]";
                return string.IsNullOrWhiteSpace(Title) ? $"{res}{rate}{codec}" : $"{Title} ({res}{rate})";
            }
            return string.IsNullOrWhiteSpace(Title)
                ? $"{Type} {Id}" + (string.IsNullOrWhiteSpace(Language) ? "" : $" ({Language})")
                : Title + (string.IsNullOrWhiteSpace(Language) ? "" : $" ({Language})");
        }
    }
}

public interface IPlaybackTrackService
{
    IReadOnlyList<PlaybackTrack> GetTracks();
}

public interface IAdvancedPlaybackService
{
    void ExecuteCommand(string command);
    string ReadProperty(string name);
    void WriteProperty(string name, string value);
    PlaybackRequirement GetAvailableFeatures();
}

public interface IVisualisationPlaybackService
{
    Task<MediaProperties> OpenAsync(string path, AudioVisualisation visualisation, long position = 0, bool paused = false);
}

public interface IPlaybackService : IDisposable
{
    event EventHandler<string>? Failed;
    Task<MediaProperties> OpenAsync(string path);
    Task TogglePauseAsync();
    Task StopAsync();
    void Seek(long milliseconds);
    int Volume { get; set; }
    bool CanSetVolume { get; }
    PlaybackState GetState();
}

public interface IFilePicker
{
    Task<IReadOnlyList<string>> PickAsync();
}

public interface IFolderPicker
{
    Task<IReadOnlyList<string>> PickAsync();
}

public interface IPlaybackCompletionSource
{
    event EventHandler? Completed;
}

public interface IUiDispatcher
{
    void Enqueue(Action action);
}
