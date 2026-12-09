using CommunityToolkit.Mvvm.ComponentModel;
using Screenbox.Core.Models;

namespace Screenbox.Core.Contexts;

/// <summary>
/// Holds the state for library management operations.
/// </summary>
public sealed partial class LibraryContext : ObservableRecipient
{
    [ObservableProperty]
    public partial bool IsLoadingVideos { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMusic { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial MusicLibrary Music { get; set; } = MusicLibrary.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial VideosLibrary Videos { get; set; } = VideosLibrary.Empty;
}
