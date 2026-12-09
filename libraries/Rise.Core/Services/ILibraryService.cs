using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.Models;

namespace Screenbox.Core.Services;

/// <summary>
/// Stateless service for library management operations.
/// All library locations are plain file-system paths.
/// </summary>
public interface ILibraryService
{
    /// <summary>
    /// Fetches music from the specified folders. Returns a <see cref="MusicLibrary"/> snapshot.
    /// Intermediate results are reported via <paramref name="progress"/>.
    /// </summary>
    Task<MusicLibrary> FetchMusicAsync(
        IReadOnlyList<string> folders,
        bool useCache,
        CancellationToken cancellationToken,
        IProgress<MusicLibrary>? progress = null);

    /// <summary>
    /// Fetches videos from the specified folders. Returns a <see cref="VideosLibrary"/> snapshot.
    /// Intermediate results are reported via <paramref name="progress"/>.
    /// </summary>
    Task<VideosLibrary> FetchVideosAsync(
        IReadOnlyList<string> folders,
        bool useCache,
        CancellationToken cancellationToken,
        IProgress<VideosLibrary>? progress = null);
}
