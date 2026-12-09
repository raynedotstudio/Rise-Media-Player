using System;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Factories;
using Screenbox.Core.Helpers;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class StorageItemViewModel : ObservableObject
{
    public string Name { get; }

    public string Path { get; }

    public DateTimeOffset DateCreated { get; }

    public MediaViewModel? Media { get; }

    public bool IsFile { get; }

    [ObservableProperty] public partial string CaptionText { get; set; }
    [ObservableProperty] public partial uint ItemCount { get; set; }

    private readonly IFilesService _filesService;
    private readonly ISourceMetadataService _sourceMetadataService;
    private readonly ILogger<StorageItemViewModel> _logger;

    public StorageItemViewModel(
        IFilesService filesService,
        ISourceMetadataService sourceMetadataService,
        MediaViewModelFactory mediaFactory,
        ILogger<StorageItemViewModel> logger,
        string path)
    {
        _filesService = filesService;
        _sourceMetadataService = sourceMetadataService;
        _logger = logger;
        CaptionText = string.Empty;
        Path = path;

        FileSystemInfo info = Directory.Exists(path)
            ? new DirectoryInfo(path)
            : new FileInfo(path);

        Name = info.Name;
        DateCreated = info.CreationTime;

        if (info is FileInfo)
        {
            IsFile = true;
            if (FilesHelpers.IsSupportedFile(path))
            {
                Media = mediaFactory.GetOrCreate(path);
                Name = Media.Name;
            }
        }
    }

    public async Task UpdateCaptionAsync()
    {
        try
        {
            if (!IsFile)
            {
                ItemCount = (uint)_filesService.GetSupportedItemCount(Path);
                return;
            }

            if (Media is not null)
            {
                if (!string.IsNullOrEmpty(Media.Caption))
                {
                    CaptionText = Media.Caption;
                    return;
                }

                (string? artist, TimeSpan duration) =
                    await _sourceMetadataService.GetSummaryPropertiesAsync(Media.Source);

                if (!string.IsNullOrEmpty(artist))
                {
                    CaptionText = artist;
                }
                else if (duration > TimeSpan.Zero)
                {
                    CaptionText = Humanizer.ToDuration(duration);
                }
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to update the caption for storage item '{FileName}'.", System.IO.Path.GetFileName(Path));
        }
    }
}
