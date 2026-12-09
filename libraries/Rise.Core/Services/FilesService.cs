using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using Screenbox.Core.Helpers;

namespace Screenbox.Core.Services;

/// <summary>
/// Implements <see cref="IFilesService"/> using <see cref="System.IO"/> and the
/// Windows App SDK storage pickers, which do not require WinRT interop.
/// </summary>
public sealed class FilesService : IFilesService
{
    private readonly ILogger<FilesService> _logger;

    public FilesService(ILogger<FilesService> logger)
    {
        _logger = logger;
    }

    public async Task<string?> PickFileAsync(params string[] formats)
    {
        FileOpenPicker picker = CreateOpenPicker(formats);
        PickFileResult? result = await picker.PickSingleFileAsync();
        return result?.Path;
    }

    public async Task<IReadOnlyList<string>> PickMultipleFilesAsync(params string[] formats)
    {
        FileOpenPicker picker = CreateOpenPicker(formats);
        IReadOnlyList<PickFileResult> results = await picker.PickMultipleFilesAsync();
        return results.Select(r => r.Path).ToList();
    }

    public async Task<string?> PickSaveFileAsync(string suggestedFileName, string extension)
    {
        WindowId windowId = GetWindowId();
        FileSavePicker picker = new(windowId)
        {
            SuggestedFileName = suggestedFileName,
            SuggestedStartLocation = PickerLocationId.MusicLibrary,
        };

        string normalizedExtension = extension.StartsWith('.') ? extension : "." + extension;
        picker.FileTypeChoices.Add("Playlist", new List<string> { normalizedExtension });

        PickFileResult? result = await picker.PickSaveFileAsync();
        return result?.Path;
    }

    public async Task<string?> PickFolderAsync()
    {
        WindowId windowId = GetWindowId();
        FolderPicker picker = new(windowId)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
        };

        PickFolderResult? result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }

    public Task OpenFileLocationAsync(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
                {
                    UseShellExecute = true,
                });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"")
                {
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to open file location.");
        }

        return Task.CompletedTask;
    }

    public Task OpenFolderAsync(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"")
                {
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to open folder.");
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<string> GetSupportedItems(string folderPath)
    {
        var items = new List<string>();
        if (!Directory.Exists(folderPath)) return items;

        try
        {
            foreach (string directory in Directory.EnumerateDirectories(folderPath))
            {
                items.Add(directory);
            }

            foreach (string file in Directory.EnumerateFiles(folderPath))
            {
                if (FilesHelpers.IsSupportedFile(file))
                {
                    items.Add(file);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(e, "Failed to enumerate folder contents.");
        }

        items.Sort(StringComparer.CurrentCultureIgnoreCase);
        return items;
    }

    public int GetSupportedItemCount(string folderPath)
    {
        return GetSupportedItems(folderPath).Count;
    }

    private static FileOpenPicker CreateOpenPicker(string[] formats)
    {
        FileOpenPicker picker = new(GetWindowId())
        {
            SuggestedStartLocation = PickerLocationId.VideosLibrary,
            ViewMode = PickerViewMode.Thumbnail,
        };

        string[] effectiveFormats = formats.Length > 0 ? formats : FilesHelpers.SupportedFormats.ToArray();
        foreach (string format in effectiveFormats)
        {
            picker.FileTypeFilter.Add(format.StartsWith('.') ? format : "." + format);
        }

        return picker;
    }

    private static WindowId GetWindowId()
    {
        if (WindowProvider.MainWindow is not { } window)
        {
            throw new InvalidOperationException("The main window is not available.");
        }

        return window.AppWindow.Id;
    }
}
