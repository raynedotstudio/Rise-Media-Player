using System.Collections.Generic;

namespace Screenbox.Core.Services;

/// <summary>
/// Opens local media files in the media player chosen in settings.
/// </summary>
public interface IMediaPlayerLauncher
{
    /// <summary>
    /// Gets a value indicating whether a custom media player is configured.
    /// </summary>
    bool HasCustomPlayer { get; }

    /// <summary>
    /// Opens the files in the chosen media player, or with the system default application when none is chosen.
    /// </summary>
    /// <param name="paths">The absolute paths of the files to open.</param>
    /// <param name="showOpenWithDialog">Whether to show the system Open With dialog when no custom player is set.</param>
    void Open(IEnumerable<string> paths, bool showOpenWithDialog = false);
}
