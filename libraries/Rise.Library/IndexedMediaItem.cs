namespace Rise.Library;

public sealed record IndexedMediaItem(
    string Path,
    string Name,
    string Extension,
    long SizeBytes,
    DateTimeOffset Modified,
    string? Title = null,
    string? Album = null,
    string? Artist = null,
    string? Genre = null,
    uint Year = 0,
    TimeSpan Duration = default,
    DateTimeOffset Created = default,
    double? Rating = null,
    uint TrackNumber = 0);
