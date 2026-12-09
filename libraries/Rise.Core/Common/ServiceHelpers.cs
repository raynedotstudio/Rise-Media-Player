using Microsoft.Extensions.DependencyInjection;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Factories;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Services;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core;

public static class ServiceHelpers
{
    public static void PopulateCoreServices(ServiceCollection services)
    {
        // View models
        services.AddTransient<PropertyViewModel>();
        services.AddTransient<VideosPageViewModel>();
        services.AddTransient<FolderViewPageViewModel>();
        services.AddTransient<FolderListViewPageViewModel>();
        services.AddTransient<MainPageViewModel>();
        services.AddTransient<SettingsPageViewModel>();
        services.AddTransient<AlbumDetailsPageViewModel>();
        services.AddTransient<ArtistDetailsPageViewModel>();
        services.AddTransient<PlaylistDetailsPageViewModel>();
        services.AddTransient<SongsPageViewModel>();
        services.AddTransient<AlbumsPageViewModel>();
        services.AddTransient<ArtistsPageViewModel>();
        services.AddTransient<AllVideosPageViewModel>();
        services.AddTransient<MusicPageViewModel>();
        services.AddTransient<SearchResultPageViewModel>();
        services.AddTransient<NotificationViewModel>();
        services.AddTransient<HomePageViewModel>();
        services.AddTransient<PlaylistViewModel>();
        services.AddTransient<PlaylistsPageViewModel>();
        services.AddTransient<SelectionViewModel>();
        services.AddSingleton<CommonViewModel>();

        // Factories
        services.AddSingleton<IMediaSourceFactory, MediaSourceFactory>();
        services.AddSingleton<MediaViewModelFactory>();
        services.AddSingleton<StorageItemViewModelFactory>();
        services.AddTransient<ArtistViewModelFactory>();
        services.AddTransient<AlbumViewModelFactory>();

        // Contexts
        services.AddSingleton<PlaylistsContext>();
        services.AddSingleton<LibraryContext>();
        services.AddSingleton<LibrarySettingsContext>();
        services.AddSingleton<GeneralSettingsContext>();
        services.AddSingleton<IMediaPlayerLauncher, MediaPlayerLauncher>();

        // Coordinators
        services.AddSingleton<ILibraryCoordinator, LibraryCoordinator>();

        // Services
        services.AddSingleton<ISettingsStorage, SettingsStorage>();
        services.AddSingleton<IDatabaseService, DatabaseService>();
        services.AddSingleton<IFilesService, FilesService>();
        services.AddSingleton<ILibraryService, LibraryService>();
        services.AddSingleton<ISearchService, SearchService>();
        services.AddSingleton<IPlaylistService, PlaylistService>();
        services.AddSingleton<ISourceMetadataService, StorageMetadataService>();
        services.AddSingleton<IMediaThumbnailService, MediaThumbnailService>();
    }
}
