using System;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.MediaSources;

namespace Screenbox.Core.Services;

/// <summary>
/// Resolves cover art for media sources and caches it as a local image file.
/// </summary>
public interface IMediaThumbnailService
{
    /// <summary>
    /// Gets a cached artwork file for the specified media <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The media source to inspect.</param>
    /// <param name="requestedSize">The requested artwork dimension in pixels.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A local file URI for the artwork, or <see langword="null"/> when none is available.</returns>
    Task<Uri?> GetArtworkUriAsync(
        IMediaSource source,
        uint requestedSize = 300,
        CancellationToken cancellationToken = default);
}
