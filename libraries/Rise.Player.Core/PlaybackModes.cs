namespace Rise.App.Player;

public enum RepeatMode
{
    Off,
    All,
    One
}

public enum VideoFitMode { Fit, Fill, Height, Width, Stretch, Original }

// The rules for cycling repeat and video fit, kept apart from the view model so they can be tested.
public static class PlaybackModes
{
    // Off goes to All when the queue has more than one track, otherwise straight to One.
    public static RepeatMode NextRepeat(RepeatMode current, bool queueHasMultiple) => current switch
    {
        RepeatMode.Off => queueHasMultiple ? RepeatMode.All : RepeatMode.One,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off
    };

    // Fill and Fit are the two modes the toggle switches between.
    public static VideoFitMode ToggledFit(VideoFitMode current) =>
        current == VideoFitMode.Fill ? VideoFitMode.Fit : VideoFitMode.Fill;
}
