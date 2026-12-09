using System.Collections.Generic;
using System.Threading.Tasks;

namespace Screenbox.Core.Services;

/// <summary>
/// Provides file system access used by the library browser.
/// All members operate on plain file-system paths.
/// </summary>
public interface IFilesService
{
    /// <summary>
    /// Shows a file picker and returns the selected path, or <see langword="null"/> when cancelled.
    /// </summary>
    Task<string?> PickFileAsync(params string[] formats);

    /// <summary>
    /// Shows a file picker that allows multiple selections and returns the selected paths.
    /// </summary>
    Task<IReadOnlyList<string>> PickMultipleFilesAsync(params string[] formats);

    /// <summary>
    /// Shows a save picker and returns the selected path, or <see langword="null"/> when cancelled.
    /// </summary>
    Task<string?> PickSaveFileAsync(string suggestedFileName, string extension);

    /// <summary>
    /// Shows a folder picker and returns the selected path, or <see langword="null"/> when cancelled.
    /// </summary>
    Task<string?> PickFolderAsync();

    /// <summary>
    /// Opens File Explorer with the specified file selected.
    /// </summary>
    Task OpenFileLocationAsync(string path);

    /// <summary>
    /// Opens File Explorer at the specified folder.
    /// </summary>
    Task OpenFolderAsync(string path);

    /// <summary>
    /// Returns the supported files and all sub-folders directly inside <paramref name="folderPath"/>.
    /// </summary>
    IReadOnlyList<string> GetSupportedItems(string folderPath);

    /// <summary>
    /// Returns the number of supported items directly inside <paramref name="folderPath"/>.
    /// </summary>
    int GetSupportedItemCount(string folderPath);
}
