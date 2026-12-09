using System;
using System.Threading.Tasks;
using Screenbox.Core.Contexts;
using Screenbox.Core.Services;

namespace Screenbox.Core.Coordinators;

/// <summary>
/// Represents a stateful coordinator that owns library watchers and drives library
/// fetch operations through <see cref="Services.ILibraryService"/>.
/// </summary>
public interface ILibraryCoordinator : IDisposable
{
    /// <summary>
    /// Ensures file-system watchers are created for the configured library folders.
    /// Safe to call multiple times; no-ops if already watching.
    /// </summary>
    Task EnsureWatchingAsync();

    /// <summary>
    /// Recreates watchers. Call when library folder settings change.
    /// </summary>
    Task RefreshWatchersAsync();

    /// <summary>
    /// Fetches the music library and applies the result to <see cref="Contexts.LibraryContext"/>.
    /// </summary>
    Task FetchMusicAsync(bool useCache = true);

    /// <summary>
    /// Fetches the videos library and applies the result to <see cref="Contexts.LibraryContext"/>.
    /// </summary>
    Task FetchVideosAsync(bool useCache = true);
}
