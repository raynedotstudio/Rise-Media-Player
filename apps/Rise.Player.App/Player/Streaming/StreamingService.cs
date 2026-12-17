using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.App.Player;

internal sealed record MusicCollection(IReadOnlyList<MusicTrack> Tracks, string? Error)
{
    internal static MusicCollection Success(IReadOnlyList<MusicTrack> tracks) => new(tracks, null);

    internal static MusicCollection Failure(string error) => new(Array.Empty<MusicTrack>(), error);
}

/// <summary>
/// The playback side's view of remote track metadata. Kept narrow so the mpv service does not
/// depend on the streaming resolvers or the view model.
/// </summary>
internal interface IRemoteTrackLookup
{
    bool TryGet(string path, out RemoteTrackInfo info);
    byte[]? GetCachedArtwork(string path);
}

/// <summary>
/// Everything the player needs from online music services. The view model talks only to this
/// contract, so the streaming implementation can be replaced or moved into an extension later.
/// </summary>
internal interface IStreamingService : IRemoteTrackLookup
{
    bool IsYouTubeResolverAvailable { get; }
    bool IsCollectionLink(string url);
    Task<MusicCollection> ResolveCollectionAsync(string url, CancellationToken cancellationToken = default);
    Task<string?> ResolvePlayableUrlAsync(MusicTrack track, CancellationToken cancellationToken = default);
    Task<RemoteTrackInfo?> GetMetadataAsync(string url, CancellationToken cancellationToken = default);
    Task<byte[]?> GetArtworkAsync(string path, CancellationToken cancellationToken = default);
    Task<StreamResolver.ResolvedStream> ResolveDirectStreamAsync(string url, CancellationToken cancellationToken = default);
    void Register(string path, RemoteTrackInfo info);
}

internal sealed class StreamingService : IStreamingService
{
    internal static StreamingService Instance { get; } = new();

    private StreamingService()
    {
    }

    public bool IsYouTubeResolverAvailable => YtDlp.IsInstalled();

    public bool IsCollectionLink(string url) =>
        AppleMusicLinkParser.IsAppleMusicUrl(url) || SpotifyLinkParser.IsSpotifyUrl(url);

    public async Task<MusicCollection> ResolveCollectionAsync(string url, CancellationToken cancellationToken = default)
    {
        if (AppleMusicLinkParser.IsAppleMusicUrl(url))
        {
            var resolution = await AppleMusicResolver.ResolveAsync(url, cancellationToken).ConfigureAwait(false);
            return resolution.Error is null
                ? MusicCollection.Success(resolution.Tracks)
                : MusicCollection.Failure(resolution.Error);
        }
        if (SpotifyLinkParser.IsSpotifyUrl(url))
            return await SpotifyResolver.ResolveAsync(url, cancellationToken).ConfigureAwait(false);
        return MusicCollection.Failure("This link is not a supported music service link.");
    }

    // Resolves a track to a full YouTube Music upload, falling back to the service's preview clip.
    public async Task<string?> ResolvePlayableUrlAsync(MusicTrack track, CancellationToken cancellationToken = default)
    {
        var watchUrl = await YtDlp.ResolveTrackAsync(track, cancellationToken).ConfigureAwait(false);
        if (watchUrl is not null) return watchUrl;
        return string.IsNullOrWhiteSpace(track.PreviewUrl) ? null : track.PreviewUrl;
    }

    public Task<RemoteTrackInfo?> GetMetadataAsync(string url, CancellationToken cancellationToken = default) =>
        StreamMetadata.ResolveAsync(url, cancellationToken);

    public Task<byte[]?> GetArtworkAsync(string path, CancellationToken cancellationToken = default) =>
        RemoteTrackRegistry.GetArtworkAsync(path, cancellationToken);

    public Task<StreamResolver.ResolvedStream> ResolveDirectStreamAsync(string url, CancellationToken cancellationToken = default) =>
        StreamResolver.ResolveAsync(url);

    public void Register(string path, RemoteTrackInfo info) => RemoteTrackRegistry.Register(path, info);

    public bool TryGet(string path, out RemoteTrackInfo info) => RemoteTrackRegistry.TryGet(path, out info);

    public byte[]? GetCachedArtwork(string path) => RemoteTrackRegistry.GetCachedArtwork(path);
}
