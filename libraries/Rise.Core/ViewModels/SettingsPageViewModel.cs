using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class SettingsPageViewModel : ObservableRecipient
{
    public LibrarySettingsContext LibrarySettings { get; }
    public GeneralSettingsContext GeneralSettings { get; }

    [ObservableProperty] public partial ElementTheme Theme { get; set; }

    public IReadOnlyList<MediaPlayerOption> MediaPlayers { get; } = DetectMediaPlayers();

    [ObservableProperty] public partial MediaPlayerOption? SelectedMediaPlayer { get; set; }

    public ObservableCollection<string> MusicLocations { get; } = new();

    public ObservableCollection<string> VideoLocations { get; } = new();

    private readonly IFilesService _filesService;
    private readonly ILibraryCoordinator _libraryCoordinator;
    private readonly ILogger<SettingsPageViewModel> _logger;

    public SettingsPageViewModel(
        LibrarySettingsContext librarySettings,
        GeneralSettingsContext generalSettings,
        IFilesService filesService,
        ILibraryCoordinator libraryCoordinator,
        ILogger<SettingsPageViewModel> logger)
    {
        LibrarySettings = librarySettings;
        GeneralSettings = generalSettings;
        _filesService = filesService;
        _libraryCoordinator = libraryCoordinator;
        _logger = logger;

        Theme = GeneralSettings.Theme;
        SelectedMediaPlayer = MediaPlayers.FirstOrDefault(p => p.Path == GeneralSettings.MediaPlayerPath) ?? MediaPlayers[0];
    }

    partial void OnThemeChanged(ElementTheme value)
    {
        GeneralSettings.Theme = value;
    }

    [RelayCommand]
    private async Task RefreshLibrariesAsync()
    {
        await Task.WhenAll(RefreshMusicLibrary(), RefreshVideosLibrary());
    }

    [RelayCommand]
    private async Task AddMusicFolderAsync()
    {
        string? path = await _filesService.PickFolderAsync();
        if (path is null) return;

        LibrarySettings.AddMusicFolder(path);
        UpdateLocations();
        await RefreshMusicLibrary();
    }

    [RelayCommand]
    private async Task RemoveMusicFolderAsync(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;

        LibrarySettings.RemoveMusicFolder(folder);
        UpdateLocations();
        await RefreshMusicLibrary();
    }

    [RelayCommand]
    private async Task AddVideoFolderAsync()
    {
        string? path = await _filesService.PickFolderAsync();
        if (path is null) return;

        LibrarySettings.AddVideoFolder(path);
        UpdateLocations();
        await RefreshVideosLibrary();
    }

    [RelayCommand]
    private async Task RemoveVideoFolderAsync(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;

        LibrarySettings.RemoveVideoFolder(folder);
        UpdateLocations();
        await RefreshVideosLibrary();
    }

    [RelayCommand]
    private Task OpenMusicFolderAsync(string? folder)
    {
        return string.IsNullOrEmpty(folder) ? Task.CompletedTask : _filesService.OpenFolderAsync(folder);
    }

    [RelayCommand]
    private Task OpenVideoFolderAsync(string? folder)
    {
        return string.IsNullOrEmpty(folder) ? Task.CompletedTask : _filesService.OpenFolderAsync(folder);
    }

    partial void OnSelectedMediaPlayerChanged(MediaPlayerOption? value)
    {
        GeneralSettings.MediaPlayerPath = value?.Path ?? string.Empty;
    }

    private static IReadOnlyList<MediaPlayerOption> DetectMediaPlayers()
    {
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var candidates = new (string Name, string Path)[]
        {
            ("Windows Media Player", System.IO.Path.Combine(system32, "wmplayer.exe")),
            ("VLC media player", System.IO.Path.Combine(programFiles, "VideoLAN", "VLC", "vlc.exe")),
            ("MPC-HC", System.IO.Path.Combine(programFiles, "MPC-HC", "mpc-hc64.exe")),
            ("MPC-HC", System.IO.Path.Combine(programFiles, "MPC-HC", "mpc-hc.exe")),
            ("PotPlayer", System.IO.Path.Combine(programFiles, "DAUM", "PotPlayer", "PotPlayerMini64.exe")),
        };

        var players = new List<MediaPlayerOption> { new("System default", string.Empty) };
        foreach ((string name, string path) in candidates)
        {
            if (System.IO.File.Exists(path))
            {
                players.Add(new MediaPlayerOption(name, path));
            }
        }

        return players;
    }

    public void LoadLibraryLocations()
    {
        UpdateLocations();
    }

    private void UpdateLocations()
    {
        MusicLocations.Clear();
        foreach (string folder in LibrarySettings.MusicFolders)
        {
            MusicLocations.Add(folder);
        }

        VideoLocations.Clear();
        foreach (string folder in LibrarySettings.VideoFolders)
        {
            VideoLocations.Add(folder);
        }
    }

    private async Task RefreshMusicLibrary()
    {
        try
        {
            await _libraryCoordinator.RefreshWatchersAsync();
            await _libraryCoordinator.FetchMusicAsync(false);
        }
        catch (UnauthorizedAccessException)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.MusicLibraryAccessDenied));
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.None, message: e.Message));
            _logger.LogError(e, "Failed to refresh the music library from settings.");
        }
    }

    private async Task RefreshVideosLibrary()
    {
        try
        {
            await _libraryCoordinator.RefreshWatchersAsync();
            await _libraryCoordinator.FetchVideosAsync(false);
        }
        catch (UnauthorizedAccessException)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.VideosLibraryAccessDenied));
        }
        catch (Exception e)
        {
            Messenger.Send(new NotificationMessage(NotificationLevel.Error, NotificationKind.None, message: e.Message));
            _logger.LogError(e, "Failed to refresh the videos library from settings.");
        }
    }
}
