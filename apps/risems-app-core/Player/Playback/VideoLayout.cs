using System;

namespace Rise.App.Player;

internal static class VideoLayout
{
    internal static (double Width, double Height) GetSize(double viewportWidth, double viewportHeight,
        double sourceWidth, double sourceHeight, VideoFitMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (viewportWidth <= 0 || viewportHeight <= 0 || sourceWidth <= 0 || sourceHeight <= 0)
            return (0, 0);
        if (mode == VideoFitMode.Stretch) return (viewportWidth, viewportHeight);
        var widthScale = viewportWidth / sourceWidth;
        var heightScale = viewportHeight / sourceHeight;
        var scale = mode switch
        {
            VideoFitMode.Fill => Math.Max(widthScale, heightScale),
            VideoFitMode.Height => heightScale,
            VideoFitMode.Width => widthScale,
            VideoFitMode.Original => 1,
            _ => Math.Min(widthScale, heightScale)
        };
        return (sourceWidth * scale, sourceHeight * scale);
    }
}
