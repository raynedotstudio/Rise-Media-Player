using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.App.Player;

public static class MediaFormats
{
    public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly(new[]
    {
        ".3g2", ".3gp", ".aac", ".ac3", ".aif", ".aiff", ".alac", ".amr", ".ape", ".asf",
        ".au", ".avi", ".avchd", ".divx", ".drc", ".dts", ".dv", ".eac3", ".flac", ".flv",
        ".h261", ".h263", ".h264", ".iso", ".kar", ".m1v", ".m2t", ".m2ts", ".m2v", ".m4a", ".m4v",
        ".mid", ".midi", ".mjpeg", ".mjpg", ".mka", ".mkv", ".mlp", ".mod", ".mov", ".mp1",
        ".mp2", ".mp3", ".mp4", ".mpa", ".mpc", ".mpeg", ".mpg", ".mts", ".mxf", ".oga",
        ".ogg", ".ogm", ".ogv", ".opus", ".qt", ".ra", ".ram", ".rm", ".rmi", ".rmvb",
        ".s3m", ".snd", ".spx", ".tak", ".thd", ".ts", ".tta", ".vob", ".voc", ".w64",
        ".wav", ".webm", ".wma", ".wmv", ".wv", ".xm", ".it"
    });

    public static IReadOnlyList<string> SubtitleExtensions { get; } = Array.AsReadOnly(new[]
    {
        ".srt", ".ass", ".ssa", ".vtt", ".sub", ".sup", ".idx", ".smi", ".sami",
        ".mpl", ".jss", ".psb", ".dvbsub", ".usf", ".pjs", ".aqt", ".gsub", ".stl"
    });

    public static IReadOnlyList<string> AudioExtensions { get; } = Array.AsReadOnly(new[]
    {
        ".aac", ".ac3", ".aif", ".aiff", ".alac", ".amr", ".ape", ".au", ".dts", ".eac3",
        ".flac", ".m4a", ".mka", ".mp1", ".mp2", ".mp3", ".mpa", ".mpc", ".oga", ".ogg",
        ".opus", ".ra", ".ram", ".spx", ".tak", ".thd", ".tta", ".wav", ".wma", ".wv", ".w64"
    });

    private static readonly HashSet<string> Supported = new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsSupported(string path) => Supported.Contains(Path.GetExtension(path));

    public static Task<IReadOnlyList<string>> ReadFolderAsync(string path) => Task.Run<IReadOnlyList<string>>(() =>
    {
        var files = Directory.EnumerateFiles(path).Where(IsSupported)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) throw new InvalidOperationException("The selected folder contains no supported media files.");
        return files;
    });

    public static bool IsMidi(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".mid" or ".midi" or ".rmi" or ".kar";
}
