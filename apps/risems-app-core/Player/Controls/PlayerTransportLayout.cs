using System;
using System.Collections.Generic;

namespace Rise.App.Player;

[Flags]
internal enum TransportControl
{
    None = 0, Play = 1, Previous = 2, Next = 4, Time = 8, Mute = 16,
    Volume = 32, Repeat = 64, Tracks = 128, Fit = 256, FullScreen = 512,
    SkipBack = 1024, SkipForward = 2048, Shuffle = 4096, Queue = 8192, Lyrics = 16384, Chapters = 32768, Settings = 65536
}

// Decides which now-playing bar controls are shown, from their measured widths. Previous and next are never dropped;
// the view disables them instead. Each side must fit half of the width left after the centre section, so the centre stays in the middle
// and a side never runs past its share and gets clipped.
internal static class PlayerTransportLayout
{
    private const double ColumnGap = 16;
    private const double ItemSpacing = 4;
    private const double DefaultWidth = 44;

    private static readonly TransportControl[] OverflowOrder =
    {
        TransportControl.Queue, TransportControl.Lyrics, TransportControl.Tracks,
        TransportControl.Chapters, TransportControl.Fit, TransportControl.SkipBack, TransportControl.SkipForward,
        TransportControl.Volume, TransportControl.Time, TransportControl.FullScreen, TransportControl.Settings
    };

    // Queue-header controls: they are not part of the bar, so they never take bar width.
    private static readonly TransportControl Always = TransportControl.Play | TransportControl.Previous | TransportControl.Next
        | TransportControl.Repeat | TransportControl.Shuffle;

    // widths: the measured outer width of each bar control. fixedRightWidth: controls that always sit at the right end.
    internal static TransportControl Calculate(double availableWidth, IReadOnlyDictionary<TransportControl, double> widths,
        double fixedRightWidth, bool video, TransportLayoutModel layout, bool timeOnSeekBar)
    {
        var controls = Always | TransportControl.Volume | TransportControl.Queue | TransportControl.FullScreen | TransportControl.Settings;
        if (!timeOnSeekBar) controls |= TransportControl.Time;
        controls |= video
            ? TransportControl.Tracks | TransportControl.Chapters | TransportControl.SkipBack | TransportControl.SkipForward | TransportControl.Fit
            : TransportControl.Lyrics;
        while (!Fits(controls, availableWidth, widths, fixedRightWidth, layout) && TryDropNext(ref controls)) { }
        return controls;
    }

    private static bool Fits(TransportControl controls, double availableWidth, IReadOnlyDictionary<TransportControl, double> widths,
        double fixedRightWidth, TransportLayoutModel layout)
    {
        var left = SectionWidth(controls, widths, layout, TransportSection.Left);
        var centre = SectionWidth(controls, widths, layout, TransportSection.Center);
        var right = SectionWidth(controls, widths, layout, TransportSection.Right) + fixedRightWidth;
        return 2 * Math.Max(left, right) + centre + 2 * ColumnGap <= availableWidth;
    }

    private static double SectionWidth(TransportControl controls, IReadOnlyDictionary<TransportControl, double> widths,
        TransportLayoutModel layout, TransportSection section)
    {
        double total = 0;
        foreach (var control in layout.Items(section))
            if ((controls & control) != 0) total += WidthOf(control, widths) + ItemSpacing;
        return total;
    }

    private static bool TryDropNext(ref TransportControl controls)
    {
        foreach (var control in OverflowOrder)
        {
            if ((controls & control) == 0) continue;
            controls &= ~control;
            return true;
        }
        return false;
    }

    private static double WidthOf(TransportControl control, IReadOnlyDictionary<TransportControl, double> widths) =>
        widths.TryGetValue(control, out var width) ? width : DefaultWidth;
}
