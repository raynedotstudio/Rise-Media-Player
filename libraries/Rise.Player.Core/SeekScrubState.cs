using System;

namespace Rise.App.Player;

// Tracks a drag on the seek bar: throttles live seeks and maps slider positions to playback time.
public sealed class SeekScrubState
{
    private static readonly TimeSpan DefaultLiveSeekInterval = TimeSpan.FromMilliseconds(500);

    private readonly TimeSpan liveSeekInterval;
    private DateTime lastLiveSeek = DateTime.MinValue;

    public SeekScrubState(TimeSpan? liveSeekInterval = null) =>
        this.liveSeekInterval = liveSeekInterval ?? DefaultLiveSeekInterval;

    public bool IsScrubbing { get; private set; }

    public void Begin()
    {
        IsScrubbing = true;
        lastLiveSeek = DateTime.MinValue;
    }

    public void End() => IsScrubbing = false;

    // Returns true when a live seek should be sent now. Only the first call in each interval passes.
    public bool ShouldLiveSeek(DateTime now)
    {
        if (!IsScrubbing) return false;
        if (now - lastLiveSeek < liveSeekInterval) return false;
        lastLiveSeek = now;
        return true;
    }

    // Maps a pointer position within the usable track to a fraction in [0, 1].
    public static double RatioFromTrackPosition(double trackPosition, double trackWidth) =>
        Math.Clamp(trackPosition / Math.Max(1, trackWidth), 0, 1);

    // Maps a slider value to the fraction of the slider's range it covers.
    public static double SliderRatio(double value, double maximum) =>
        maximum > 0 ? Math.Clamp(value / maximum, 0, 1) : 0;
}
