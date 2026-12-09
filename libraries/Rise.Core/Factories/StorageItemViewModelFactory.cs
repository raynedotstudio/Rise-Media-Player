using Screenbox.Core.Services;
using Screenbox.Core.ViewModels;
using Microsoft.Extensions.Logging;

namespace Screenbox.Core.Factories;

public sealed class StorageItemViewModelFactory
{
    private readonly IFilesService _filesService;
    private readonly ISourceMetadataService _sourceMetadataService;
    private readonly MediaViewModelFactory _mediaFactory;
    private readonly ILogger<StorageItemViewModel> _logger;

    public StorageItemViewModelFactory(
        IFilesService filesService,
        ISourceMetadataService sourceMetadataService,
        MediaViewModelFactory mediaFactory,
        ILogger<StorageItemViewModel> logger)
    {
        _filesService = filesService;
        _sourceMetadataService = sourceMetadataService;
        _mediaFactory = mediaFactory;
        _logger = logger;
    }

    public StorageItemViewModel GetInstance(string path)
    {
        return new StorageItemViewModel(_filesService, _sourceMetadataService, _mediaFactory, _logger, path);
    }
}
