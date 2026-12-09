using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.UI.Dispatching;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class MusicPageViewModel : ObservableRecipient,
    IRecipient<PropertyChangedMessage<MusicLibrary>>
{
    [ObservableProperty] public partial bool HasContent { get; set; }

    private readonly LibraryContext _libraryContext;
    private readonly LibrarySettingsContext _librarySettings;
    private readonly ILibraryCoordinator _libraryCoordinator;
    private readonly IFilesService _filesService;
    private readonly DispatcherQueue _dispatcherQueue;

    public MusicPageViewModel(
        LibraryContext libraryContext,
        LibrarySettingsContext librarySettings,
        ILibraryCoordinator libraryCoordinator,
        IFilesService filesService)
    {
        _libraryContext = libraryContext;
        _librarySettings = librarySettings;
        _libraryCoordinator = libraryCoordinator;
        _filesService = filesService;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        HasContent = true;

        Messenger.Register<PropertyChangedMessage<MusicLibrary>>(this);
    }

    public void Receive(PropertyChangedMessage<MusicLibrary> message)
    {
        _dispatcherQueue.TryEnqueue(UpdateSongs);
    }

    public void UpdateSongs()
    {
        HasContent = _libraryContext.Music.Songs.Count > 0 || _libraryContext.IsLoadingMusic;
        AddFolderCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Requests adding a new folder to the Music library.
    /// </summary>
    [RelayCommand]
    private async Task AddFolderAsync()
    {
        try
        {
            string? path = await _filesService.PickFolderAsync();
            if (path is null) return;

            _librarySettings.AddMusicFolder(path);
            await _libraryCoordinator.RefreshWatchersAsync();
            await _libraryCoordinator.FetchMusicAsync(false);
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.FolderAddFailed, message: e.Message));
        }
    }
}
