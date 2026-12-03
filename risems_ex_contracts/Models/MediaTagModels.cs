using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.Amm;

public sealed record MediaTrackSummary(string Kind, string Label, int Width = 0, int Height = 0);

public sealed record MediaTagInput(
    string Path,
    string Title,
    string Artist,
    string Album,
    long Size,
    bool IsVideo,
    bool IsStream,
    byte[]? AlbumArt,
    string SizeText,
    string FallbackLyrics,
    IReadOnlyList<MediaTrackSummary> Tracks);

public sealed record MediaTagData(
    string Path,
    bool IsLocal,
    bool IsVideo,
    bool SupportsEmbeddedLyrics,
    string Title,
    string Artist,
    string Album,
    string Track,
    string Genres,
    string Year,
    string AlbumArtist,
    string Disc,
    int Bitrate,
    double Rating,
    byte[]? Artwork,
    string Lyrics,
    string Subtitle,
    string Composers,
    string Conductor,
    string Grouping,
    string BeatsPerMinute,
    string TrackCount,
    string DiscCount,
    string Copyright,
    string Comment,
    string Filename,
    string Extension,
    string OpensWith,
    string Location,
    string Size,
    DateTimeOffset CreatedDate,
    DateTimeOffset ModifiedDate,
    string Resolution,
    string DurationText,
    string AudioSummary,
    string SubtitleSummary);

public sealed record MediaTagUpdate(
    string Path,
    bool IsVideo,
    string Title,
    string Artist,
    string Album,
    string Track,
    string Genres,
    string Year,
    string AlbumArtist,
    string Disc,
    double Rating,
    byte[]? Artwork,
    bool ArtworkChanged,
    string Lyrics,
    bool LyricsChanged,
    string Subtitle,
    string Composers,
    string Conductor,
    string Grouping,
    string BeatsPerMinute,
    string TrackCount,
    string DiscCount,
    string Copyright,
    string Comment,
    DateTimeOffset? CreatedDate,
    DateTimeOffset? ModifiedDate,
    bool DatesChanged);

public sealed record ConvertProfile(
    string Name,
    string Extension,
    string ContainerFormat,
    string VideoCodec,
    string AudioCodec,
    bool IsVideoOutput,
    bool IsLossless);

public sealed record MediaConvertRequest(
    string SourcePath,
    string DestinationPath,
    ConvertProfile Profile,
    int QualityPercent,
    bool Deinterlace);

public interface IMediaConverter
{
    Task ConvertAsync(MediaConvertRequest request, IProgress<double> progress, CancellationToken cancellationToken);
}

public interface IMediaPropertyStorage
{
    Task<byte[]?> PickArtworkAsync();
    Task ExportArtworkAsync(byte[] artwork, string suggestedName);
    Task<string?> PickLrcLyricsAsync();
    Task<string?> PickSaveDestinationAsync(string suggestedName, string extension, string fileTypeLabel);
    string GetDefaultAppName(string extensionOrPath);
    void OpenFileLocation(string path);
    void OpenFile(string path);
    void OpenWindowsProperties(string path);
    void OpenWithDialog(string path);
}
