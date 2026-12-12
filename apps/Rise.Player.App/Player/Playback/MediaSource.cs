using System;

namespace Rise.App.Player;

internal static class MediaSource
{
    internal static bool IsStream(string source) => Uri.TryCreate(source, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" or "rtsp" or "rtmp" or "rtmps" && !string.IsNullOrEmpty(uri.Host);

    internal static bool IsYouTube(string source) => IsYtdlSearch(source) || (Uri.TryCreate(source, UriKind.Absolute, out var uri)
        && (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)));

    // Music videos are stored with this prefix. The rest is a YouTube watch URL found by yt-dlp on the artist's channel, or a search query.
    internal const string YtdlSearchPrefix = "ytdl://ytsearch1:";

    internal static bool IsYtdlSearch(string source) =>
        source.StartsWith(YtdlSearchPrefix, StringComparison.OrdinalIgnoreCase);

    internal static string YtdlSearch(string query) => YtdlSearchPrefix + query;

    internal static string YtdlSearchQuery(string source) => IsYtdlSearch(source) ? source[YtdlSearchPrefix.Length..] : source;

    internal static bool IsDisc(string source) =>
        source.StartsWith("cdda://", StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("dvd://", StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("bd://", StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("dvdnav://", StringComparison.OrdinalIgnoreCase);

    internal static string ValidateStream(string source)
    {
        var address = source.Trim();
        if (!IsStream(address))
            throw new ArgumentException("Enter an absolute HTTP, HTTPS, RTSP, RTMP, or RTMPS media URL.");
        var uri = new Uri(address);
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("URLs with embedded credentials are not supported. Use a direct media URL without a username or password.");
        return uri.AbsoluteUri;
    }

    internal static bool IsSupported(string source) => IsStream(source) || IsDisc(source) || IsYtdlSearch(source) || MediaFormats.IsSupported(source);
    internal static bool IsMidi(string source) => !IsStream(source) && !IsDisc(source) && MediaFormats.IsMidi(source);
    internal static string DisplayName(string source)
    {
        if (IsDisc(source))
        {
            var (_, device) = DiscHelper.ParseDiscUri(source);
            var label = source.StartsWith("cdda://", StringComparison.OrdinalIgnoreCase) ? "Audio CD"
                : source.StartsWith("bd://", StringComparison.OrdinalIgnoreCase) ? "Blu-ray" : "DVD Video";
            return string.IsNullOrEmpty(device) ? label : $"{label} ({device})";
        }
        if (IsYtdlSearch(source)) return source[YtdlSearchPrefix.Length..];
        return IsStream(source) ? new Uri(source).GetLeftPart(UriPartial.Path) : System.IO.Path.GetFileName(source);
    }
}
