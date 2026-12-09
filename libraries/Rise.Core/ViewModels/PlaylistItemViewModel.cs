using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Screenbox.Core.ViewModels;

/// <summary>
/// Represents an individual entry in a user playlist wrapping a canonical <see cref="MediaViewModel"/>.
/// </summary>
public sealed partial class PlaylistItemViewModel : ObservableObject
{
    public MediaViewModel Media { get; }

    public PlaylistItemViewModel(MediaViewModel media)
    {
        ArgumentNullException.ThrowIfNull(media);
        Media = media;
    }

    public override string ToString() => Media.ToString();
}
