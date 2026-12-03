using System;
using System.Threading.Tasks;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace RiseMS.Flyouts;

// Reads the current system media session (SMTC) and forwards transport commands to it.
internal sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private GlobalSystemMediaTransportControlsSession? session;

    public event Action? Changed;

    public bool IsPlaying { get; private set; }
    public bool HasSession => session is not null;
    public string Title { get; private set; } = string.Empty;
    public string Artist { get; private set; } = string.Empty;
    public TimeSpan Position { get; private set; }
    public TimeSpan Duration { get; private set; }
    public IRandomAccessStreamReference? Thumbnail { get; private set; }

    public async Task StartAsync()
    {
        manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        manager.CurrentSessionChanged += OnCurrentSessionChanged;
        AttachCurrent();
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) => AttachCurrent();

    private void OnSessionUpdated(GlobalSystemMediaTransportControlsSession sender, object args) => Refresh();

    public void Play() => _ = session?.TryTogglePlayPauseAsync();
    public void Previous() => _ = session?.TrySkipPreviousAsync();
    public void Next() => _ = session?.TrySkipNextAsync();

    private void AttachCurrent()
    {
        if (session is not null)
        {
            session.PlaybackInfoChanged -= OnSessionUpdated;
            session.MediaPropertiesChanged -= OnSessionUpdated;
            session.TimelinePropertiesChanged -= OnSessionUpdated;
        }

        session = manager?.GetCurrentSession();
        if (session is not null)
        {
            session.PlaybackInfoChanged += OnSessionUpdated;
            session.MediaPropertiesChanged += OnSessionUpdated;
            session.TimelinePropertiesChanged += OnSessionUpdated;
        }
        Refresh();
    }

    private async void Refresh()
    {
        if (session is null)
        {
            IsPlaying = false;
            Title = Artist = string.Empty;
            Thumbnail = null;
            Changed?.Invoke();
            return;
        }

        var info = session.GetPlaybackInfo();
        IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        var timeline = session.GetTimelineProperties();
        Position = timeline.Position;
        Duration = timeline.EndTime - timeline.StartTime;

        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            Title = props.Title ?? string.Empty;
            Artist = props.Artist ?? string.Empty;
            Thumbnail = props.Thumbnail;
        }
        catch (Exception)
        {
            // Some sources expose no metadata; keep the card text empty.
        }
        Changed?.Invoke();
    }
}
