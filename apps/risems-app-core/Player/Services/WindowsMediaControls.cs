using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Rise.App.Player.Services;

public sealed class WindowsMediaControls : IMediaControls
{
    private readonly MediaPlayer mediaPlayer;
    private readonly SystemMediaTransportControls controls;

    public event EventHandler<TransportCommand>? CommandRequested;

    private readonly TaskbarThumbnailToolbar? thumbnailToolbar;

    public WindowsMediaControls(IntPtr windowHandle)
    {
        try { thumbnailToolbar = new TaskbarThumbnailToolbar(windowHandle, c => CommandRequested?.Invoke(this, c)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Thumbnail toolbar init failed: {ex}"); }

        mediaPlayer = new MediaPlayer
        {
            CommandManager = { IsEnabled = false },
            AudioCategory = MediaPlayerAudioCategory.Media
        };
        controls = mediaPlayer.SystemMediaTransportControls;
        controls.IsEnabled = true;
        controls.IsPlayEnabled = true;
        controls.IsPauseEnabled = true;
        controls.IsStopEnabled = true;
        controls.IsNextEnabled = true;
        controls.IsPreviousEnabled = true;
        controls.ButtonPressed += OnButtonPressed;
    }

    private void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        TransportCommand? command = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => TransportCommand.Play,
            SystemMediaTransportControlsButton.Pause => TransportCommand.Pause,
            SystemMediaTransportControlsButton.Stop => TransportCommand.Stop,
            SystemMediaTransportControlsButton.Next => TransportCommand.Next,
            SystemMediaTransportControlsButton.Previous => TransportCommand.Previous,
            _ => null
        };
        if (command is { } c) CommandRequested?.Invoke(this, c);
    }

    public void SetPlaybackStatus(bool isPlaying, bool hasMedia)
    {
        controls.PlaybackStatus = !hasMedia
            ? MediaPlaybackStatus.Stopped
            : isPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        thumbnailToolbar?.SetPlaying(isPlaying && hasMedia, hasMedia);
    }

    public void SetMetadata(string title, string artist, string album, byte[]? albumArt, bool isStream)
    {
        var updater = controls.DisplayUpdater;
        updater.ClearAll();
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = title ?? string.Empty;
        updater.MusicProperties.Artist = artist ?? string.Empty;
        updater.MusicProperties.AlbumTitle = album ?? string.Empty;

        if (albumArt is { Length: > 0 })
        {
            try
            {
                var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(albumArt);
                    writer.StoreAsync().AsTask().GetAwaiter().GetResult();
                    writer.DetachStream();
                }
                stream.Seek(0);
                updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SMTC artwork failed: {ex.Message}");
            }
        }

        updater.Update();
    }

    public void Dispose()
    {
        thumbnailToolbar?.Dispose();
        controls.ButtonPressed -= OnButtonPressed;
        controls.IsEnabled = false;
        mediaPlayer.Dispose();
    }
}
