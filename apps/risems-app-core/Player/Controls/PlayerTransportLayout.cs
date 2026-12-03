using System;

namespace Rise.App.Player;

[Flags]
internal enum TransportControl
{
    None = 0, Play = 1, Previous = 2, Next = 4, Time = 8, Mute = 16,
    Volume = 32, Repeat = 64, Tracks = 128, Fit = 256, FullScreen = 512,
    SkipBack = 1024, SkipForward = 2048, Shuffle = 4096, Queue = 8192, Lyrics = 16384
}

internal static class PlayerTransportLayout
{
    private static readonly TransportControl[] OverflowOrder =
    {
        TransportControl.Queue, TransportControl.Lyrics, TransportControl.Tracks,
        TransportControl.Fit, TransportControl.SkipBack, TransportControl.SkipForward,
        TransportControl.Volume, TransportControl.Previous, TransportControl.Next,
        TransportControl.Time, TransportControl.FullScreen,
        TransportControl.Shuffle, TransportControl.Repeat
    };

    internal static TransportControl Calculate(double availableWidth, double timeWidth, bool video, bool wmpLayout = false)
    {
        if (wmpLayout)
        {
            var wmpControls = TransportControl.Play | TransportControl.Previous | TransportControl.Next
                | TransportControl.Volume | TransportControl.Repeat | TransportControl.Shuffle
                | TransportControl.Queue | TransportControl.FullScreen;
            if (video) wmpControls |= TransportControl.SkipBack | TransportControl.SkipForward;
            else wmpControls |= TransportControl.Lyrics;

            double CenterWidth()
            {
                double w = 0;
                foreach (var c in new[] { TransportControl.Shuffle, TransportControl.SkipBack, TransportControl.Previous, TransportControl.Play, TransportControl.Next, TransportControl.SkipForward, TransportControl.Repeat })
                    if ((wmpControls & c) != 0) w += Width(c, timeWidth);
                return w;
            }

            // Drop symmetric pairs around Play until Center fits with room for ... on the right
            var maxCenter = Math.Max(60, availableWidth - 88);
            if (CenterWidth() > maxCenter && video)
                wmpControls &= ~(TransportControl.SkipBack | TransportControl.SkipForward);
            if (CenterWidth() > maxCenter)
                wmpControls &= ~(TransportControl.Previous | TransportControl.Next);

            var sideBudget = Math.Max(44, (availableWidth - CenterWidth()) * 0.5 - 16);
            var rightNeeded = 44d; // More (...) button is always visible
            foreach (var c in new[] { TransportControl.Volume, TransportControl.Lyrics, TransportControl.Queue, TransportControl.FullScreen })
                if ((wmpControls & c) != 0) rightNeeded += Width(c, timeWidth);
            foreach (var c in new[] { TransportControl.Queue, TransportControl.Lyrics, TransportControl.FullScreen, TransportControl.Volume })
            {
                if (rightNeeded <= sideBudget) break;
                if ((wmpControls & c) == 0) continue;
                wmpControls &= ~c;
                rightNeeded -= Width(c, timeWidth);
            }

            return wmpControls;
        }

        var controls = TransportControl.Play | TransportControl.Previous | TransportControl.Next
            | TransportControl.Time | TransportControl.Volume
            | TransportControl.Repeat | TransportControl.Shuffle | TransportControl.Queue | TransportControl.FullScreen;
        if (video) controls |= TransportControl.Tracks | TransportControl.SkipBack | TransportControl.SkipForward | TransportControl.Fit;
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
