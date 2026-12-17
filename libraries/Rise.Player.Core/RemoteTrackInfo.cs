namespace Rise.App.Player;

/// <summary>
/// Display metadata for a remote track that has no file tags, such as an Apple Music track played from YouTube.
/// </summary>
public sealed record RemoteTrackInfo(string Title, string Artist, string Album, string? ArtworkUrl);
