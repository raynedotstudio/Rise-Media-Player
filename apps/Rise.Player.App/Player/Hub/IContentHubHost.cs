using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Input;
using Rise.App.Player;
using Rise.Library;

namespace Rise.App.Player.Hub;

/// <summary>
/// The only playback surface the content hub relies on. Keeps hub pages decoupled from the player view model.
/// </summary>
public interface IContentHubHost : INotifyPropertyChanged
{
    LibraryIndexer LibraryIndexer { get; }
    string Error { get; set; }

    IReadOnlyList<RecentlyPlayedItem> RecentlyPlayed { get; }
    bool HasRecentlyPlayed { get; }
    bool HasAudioCd { get; }
    bool HasDvd { get; }
    bool CanOpenSource { get; }

    ICommand OpenFilesCommand { get; }
    ICommand OpenFolderCommand { get; }
    ICommand RequestStreamCommand { get; }
    ICommand OpenAudioCdCommand { get; }
    ICommand OpenDvdCommand { get; }
    ICommand AddMusicFolderCommand { get; }
    ICommand AddVideoFolderCommand { get; }

    Task EnsureLibraryIndexAsync();
    bool CanOpenProperties { get; }
    IntPtr OwnerWindowHandle { get; set; }
    Task OpenPropertiesAsync(string path);
    Task ShareFileAsync(string path, string title);
    void RevealInExplorer(string path);
    Task OpenAsync(IEnumerable<string> paths, bool scanFolder = true);
    Task OpenShuffledAsync(IEnumerable<string> paths);
    Task OpenRecentAsync(RecentlyPlayedItem item);
    Task SetQueuePathsAsync(IReadOnlyList<string> paths, int startIndex);
    void EnqueuePaths(IReadOnlyList<string> paths, bool playNext);
    void RefreshRecentlyPlayed();
    void ClearRecentlyPlayed();
    void RemoveRecentlyPlayed(RecentlyPlayedItem item);
    Task RefreshDiscAvailabilityAsync();
    void Run(Func<Task> action);
}
