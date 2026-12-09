using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Navigation;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class VideosPageViewModel : ObservableRecipient,
    IRecipient<PropertyChangedMessage<VideosLibrary>>
{
    public ObservableCollection<string> Breadcrumbs { get; } = new();

    [ObservableProperty] public partial bool HasVideos { get; set; }

    private readonly List<string> _breadcrumbLocations = new();
    private readonly LibraryContext _libraryContext;
    private readonly LibrarySettingsContext _librarySettings;
    private readonly ILibraryCoordinator _libraryCoordinator;
    private readonly IFilesService _filesService;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly ILogger<VideosPageViewModel> _logger;

    public VideosPageViewModel(
        LibraryContext libraryContext,
        LibrarySettingsContext librarySettings,
        ILibraryCoordinator libraryCoordinator,
        IFilesService filesService,
        ILogger<VideosPageViewModel> logger)
    {
        _libraryContext = libraryContext;
        _librarySettings = librarySettings;
        _libraryCoordinator = libraryCoordinator;
        _filesService = filesService;
        _logger = logger;
        HasVideos = true;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        Messenger.Register<PropertyChangedMessage<VideosLibrary>>(this);
    }

    public void Receive(PropertyChangedMessage<VideosLibrary> message)
    {
        _dispatcherQueue.TryEnqueue(UpdateVideos);
    }

    public void UpdateVideos()
    {
        if (Breadcrumbs.Count == 0 && TryGetFirstFolder(out string firstFolder))
        {
            Breadcrumbs.Add(Path.GetFileName(firstFolder.TrimEnd(Path.DirectorySeparatorChar)));
            _breadcrumbLocations.Add(firstFolder);
        }

        HasVideos = _libraryContext.Videos.Videos.Count > 0;
    }

    public void OnContentFrameNavigated(object sender, NavigationEventArgs e)
    {
        IReadOnlyList<string>? crumbs = e.Parameter as IReadOnlyList<string>;
        UpdateBreadcrumbs(crumbs);
    }

    private bool TryGetFirstFolder(out string folder)
    {
        folder = _librarySettings.VideoFolders.FirstOrDefault(Directory.Exists) ?? string.Empty;
        return folder.Length > 0;
    }

    private void UpdateBreadcrumbs(IReadOnlyList<string>? crumbs)
    {
        Breadcrumbs.Clear();
        _breadcrumbLocations.Clear();
        if (crumbs == null)
        {
            if (TryGetFirstFolder(out string firstFolder))
            {
                Breadcrumbs.Add(Path.GetFileName(firstFolder.TrimEnd(Path.DirectorySeparatorChar)));
                _breadcrumbLocations.Add(firstFolder);
            }
        }
        else
        {
            foreach (string folder in crumbs)
            {
                Breadcrumbs.Add(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)));
                _breadcrumbLocations.Add(folder);
            }
        }
    }

    /// <summary>
    /// Requests adding a new folder to the Videos library.
    /// </summary>
    [RelayCommand]
    private async Task AddFolderAsync()
    {
        try
        {
            string? path = await _filesService.PickFolderAsync();
            if (path is null) return;

            _librarySettings.AddVideoFolder(path);
            await _libraryCoordinator.RefreshWatchersAsync();
            await _libraryCoordinator.FetchVideosAsync(false);
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.FolderAddFailed, message: e.Message));
        }
    }
}
