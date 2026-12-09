using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Screenbox.Core.Contexts;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.Coordinators;

/// <summary>
/// Stateful coordinator that owns file-system watchers and invokes
/// <see cref="ILibraryService"/> operations for the configured library folders.
/// </summary>
public sealed partial class LibraryCoordinator : ILibraryCoordinator,
    IRecipient<SettingChangedMessage<LibrarySettingsContext, List<string>>>
{
    private readonly LibraryContext _context;
    private readonly ILibraryService _libraryService;
    private readonly LibrarySettingsContext _librarySettings;
    private readonly ILogger<LibraryCoordinator> _logger;

    private readonly DispatcherQueueTimer _musicRefreshTimer;
    private readonly DispatcherQueueTimer _videosRefreshTimer;

    private readonly List<FileSystemWatcher> _musicWatchers = new();
    private readonly List<FileSystemWatcher> _videoWatchers = new();

    private CancellationTokenSource? _musicFetchCts;
    private CancellationTokenSource? _videosFetchCts;

    public LibraryCoordinator(
        LibraryContext context,
        ILibraryService libraryService,
        LibrarySettingsContext librarySettings,
        ILogger<LibraryCoordinator> logger)
    {
        _context = context;
        _libraryService = libraryService;
        _librarySettings = librarySettings;
        _logger = logger;

        DispatcherQueue dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _musicRefreshTimer = dispatcherQueue.CreateTimer();
        _videosRefreshTimer = dispatcherQueue.CreateTimer();

        WeakReferenceMessenger.Default.Register<SettingChangedMessage<LibrarySettingsContext, List<string>>>(this);
    }

    public void Receive(SettingChangedMessage<LibrarySettingsContext, List<string>> message)
    {
        if (message.PropertyName is nameof(LibrarySettingsContext.MusicFolders) or nameof(LibrarySettingsContext.VideoFolders))
        {
            async void Refresh()
            {
                try
                {
                    await RefreshWatchersAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to refresh library watchers after a settings change.");
                }
            }

            Refresh();
        }
    }

    /// <inheritdoc/>
    public async Task EnsureWatchingAsync()
    {
        if (_musicWatchers.Count == 0)
        {
            CreateWatchers(_librarySettings.MusicFolders, _musicWatchers, _musicRefreshTimer, FetchMusicAsync);
        }

        if (_videoWatchers.Count == 0)
        {
            CreateWatchers(_librarySettings.VideoFolders, _videoWatchers, _videosRefreshTimer, FetchVideosAsync);
        }

        await Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task RefreshWatchersAsync()
    {
        StopWatching();
        await EnsureWatchingAsync();
    }

    /// <inheritdoc/>
    public async Task FetchMusicAsync(bool useCache = true)
    {
        _musicFetchCts?.Cancel();
        using CancellationTokenSource cts = new();
        _musicFetchCts = cts;
        _context.IsLoadingMusic = true;
        try
        {
            var progress = new Progress<MusicLibrary>(report => _context.Music = report);
            var result = await _libraryService.FetchMusicAsync(
                _librarySettings.MusicFolders, useCache, cts.Token, progress);
            _context.IsLoadingMusic = false;
            _context.Music = result;
        }
        catch (OperationCanceledException)
        {
            // ignored
        }
        finally
        {
            if (!cts.Token.IsCancellationRequested)
            {
                _context.IsLoadingMusic = false;
            }

            _musicFetchCts = null;
        }
    }

    /// <inheritdoc/>
    public async Task FetchVideosAsync(bool useCache = true)
    {
        _videosFetchCts?.Cancel();
        using CancellationTokenSource cts = new();
        _videosFetchCts = cts;
        _context.IsLoadingVideos = true;
        try
        {
            var progress = new Progress<VideosLibrary>(report => _context.Videos = report);
            var result = await _libraryService.FetchVideosAsync(
                _librarySettings.VideoFolders, useCache, cts.Token, progress);
            _context.IsLoadingVideos = false;
            _context.Videos = result;
        }
        catch (OperationCanceledException)
        {
            // ignored
        }
        finally
        {
            if (!cts.Token.IsCancellationRequested)
            {
                _context.IsLoadingVideos = false;
            }

            _videosFetchCts = null;
        }
    }

    public void Dispose()
    {
        StopWatching();
    }

    private void StopWatching()
    {
        foreach (FileSystemWatcher watcher in _musicWatchers)
        {
            watcher.Dispose();
        }

        foreach (FileSystemWatcher watcher in _videoWatchers)
        {
            watcher.Dispose();
        }

        _musicWatchers.Clear();
        _videoWatchers.Clear();
        _musicRefreshTimer.Stop();
        _videosRefreshTimer.Stop();
    }

    private void CreateWatchers(
        IReadOnlyList<string> folders,
        List<FileSystemWatcher> watchers,
        DispatcherQueueTimer timer,
        Func<bool, Task> fetchAction)
    {
        foreach (string folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;

            try
            {
                FileSystemWatcher watcher = new(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true,
                };

                watcher.Created += (_, _) => DebounceRefresh(timer, fetchAction);
                watcher.Deleted += (_, _) => DebounceRefresh(timer, fetchAction);
                watcher.Renamed += (_, _) => DebounceRefresh(timer, fetchAction);
                watcher.Changed += (_, _) => DebounceRefresh(timer, fetchAction);
                watchers.Add(watcher);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to watch library folder '{Folder}'.", folder);
            }
        }
    }

    private void DebounceRefresh(DispatcherQueueTimer timer, Func<bool, Task> fetchAction)
    {
        async void Refresh()
        {
            try
            {
                await fetchAction(false);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to refresh a library after a file-system change.");
            }
        }

        timer.Debounce(Refresh, TimeSpan.FromSeconds(1));
    }
}
