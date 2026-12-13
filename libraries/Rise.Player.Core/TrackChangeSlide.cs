using System;

namespace Rise.App.Player;

public readonly record struct TrackPartsToSlide(bool Title, bool Artwork, bool Album, bool Artist);

// Decides which track info parts slide in when the track changes. Parts that stay the same do not move.
public static class TrackChangeSlide
{
    public static bool ShouldAnimate(string? previousPath, string? nextPath) =>
        previousPath != null && nextPath != null && !string.Equals(previousPath, nextPath, StringComparison.OrdinalIgnoreCase);

    public static TrackPartsToSlide Parts(bool sameArtwork, bool sameAlbum, bool sameArtist) =>
        new(Title: true, Artwork: !sameArtwork, Album: !sameAlbum, Artist: !sameArtist);

    public static double Offset(int navigationDirection) => navigationDirection >= 0 ? 28.0 : -28.0;
}
