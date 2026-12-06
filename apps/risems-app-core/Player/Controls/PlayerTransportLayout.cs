using System;

namespace Rise.App.Player;

[Flags]
internal enum TransportControl
{
    None = 0, Play = 1, Previous = 2, Next = 4, Time = 8, Mute = 16,
    Volume = 32, Repeat = 64, Tracks = 128, Fit = 256, FullScreen = 512,
    SkipBack = 1024, SkipForward = 2048, Shuffle = 4096, Queue = 8192, Lyrics = 16384, Chapters = 32768
}

internal static class PlayerTransportLayout
{
    private static readonly TransportControl[] OverflowOrder =
    {
        TransportControl.Queue, TransportControl.Lyrics, TransportControl.Tracks,
        TransportControl.Chapters, TransportControl.Fit, TransportControl.SkipBack, TransportControl.SkipForward,
        TransportControl.Volume, TransportControl.Previous, TransportControl.Next,
        TransportControl.Time, TransportControl.FullScreen,
        TransportControl.Shuffle, TransportControl.Repeat
    };

    internal static TransportControl Calculate(double availableWidth, double timeWidth, bool video)
    {
        var controls = TransportControl.Play | TransportControl.Previous | TransportControl.Next
            | TransportControl.Time | TransportControl.Volume
            | TransportControl.Repeat | TransportControl.Shuffle | TransportControl.Queue | TransportControl.FullScreen;
        if (video) controls |= TransportControl.Tracks | TransportControl.Chapters | TransportControl.SkipBack | TransportControl.SkipForward | TransportControl.Fit;
        else controls |= TransportControl.Lyrics;
        var requiredWidth = 44d + 2 * 16; // More button and the transport grid's two column gaps.
        foreach (var control in Enum.GetValues<TransportControl>())
            if ((controls & control) != 0) requiredWidth += Width(control, timeWidth);
        foreach (var control in OverflowOrder)
        {
            if (requiredWidth <= availableWidth) break;
            if ((controls & control) == 0) continue;
            controls &= ~control;
            requiredWidth -= Width(control, timeWidth);
        }
        return controls;
    }

    private static double Width(TransportControl control, double timeWidth) => control switch
    {
        TransportControl.Play => 60,
        TransportControl.Previous or TransportControl.Next => 52,
        TransportControl.Time => timeWidth + 12,
        _ => 44
    };
}
