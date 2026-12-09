using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Screenbox.Core.Enums;

namespace Screenbox.Core.Helpers;

public static class FilesHelpers
{
    public static IReadOnlyList<string> SupportedAudioFormats { get; } =
        new[] { ".mp3", ".wav", ".wma", ".aac", ".mid", ".midi", ".mpa", ".ogg", ".oga", ".opus", ".weba", ".flac", ".m4a", ".m4b", ".wv", ".wvc", ".aiff", ".aif", ".aifc", ".ac3", ".ape", ".dts", ".nist", ".ra", ".spx" };

    public static IReadOnlyList<string> SupportedVideoFormats { get; } =
        new[] { ".avi", ".mp4", ".wmv", ".mov", ".mkv", ".flv", ".3gp", ".3g2", ".m4v", ".mpg", ".mpeg", ".webm", ".rm", ".rmvb", ".asf", ".wm", ".wtv", ".f4v", ".swf", ".vob", ".mxf", ".ogv", ".ogm", ".ts", ".mts", ".m2ts", ".m2t" };

    public static IReadOnlyList<string> SupportedPlaylistFormats { get; } =
        new[] { ".m3u8", ".m3u" };

    public static IReadOnlyList<string> SupportedFormats { get; } =
        SupportedVideoFormats.Concat(SupportedAudioFormats).Concat(SupportedPlaylistFormats).ToArray();

    public static bool IsSupportedAudio(string extension) => SupportedAudioFormats.Contains(NormalizeExtension(extension));
    public static bool IsSupportedVideo(string extension) => SupportedVideoFormats.Contains(NormalizeExtension(extension));
    public static bool IsSupportedPlaylist(string extension) => SupportedPlaylistFormats.Contains(NormalizeExtension(extension));
    public static bool IsSupported(string extension) => SupportedFormats.Contains(NormalizeExtension(extension));

    public static bool IsSupportedFile(string path) => IsSupported(Path.GetExtension(path));

    public static MediaPlaybackType GetMediaTypeForExtension(string extension)
    {
        if (IsSupportedVideo(extension)) return MediaPlaybackType.Video;
        if (IsSupportedAudio(extension)) return MediaPlaybackType.Music;
        if (IsSupportedPlaylist(extension)) return MediaPlaybackType.Playlist;
        return MediaPlaybackType.Unknown;
    }

    public static MediaPlaybackType GetMediaTypeForPath(string path) => GetMediaTypeForExtension(Path.GetExtension(path));

    private static string NormalizeExtension(string extension)
    {
        if (string.IsNullOrEmpty(extension)) return string.Empty;
        return extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();
    }
}
