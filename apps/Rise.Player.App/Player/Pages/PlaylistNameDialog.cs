using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Asks for a new playlist's name. Returns the trimmed name, or null if the user cancelled or left it blank.
internal static class PlaylistNameDialog
{
    public static async Task<string?> ShowAsync(XamlRoot xamlRoot)
    {
        var box = new TextBox { PlaceholderText = Strings.Get("Playlists_NewName.PlaceholderText") };
        var dialog = new ContentDialog
        {
            Title = Strings.Get("Playlists_NewTitle.Text"),
            Content = box,
            PrimaryButtonText = Strings.Get("Playlists_NewCreate.Text"),
            CloseButtonText = Strings.Get("Playlists_NewCancel.Text"),
            DefaultButton = ContentDialogButton.Primary,
            Background = (Brush)Application.Current.Resources["AcrylicBackgroundFillColorDefaultBrush"],
            XamlRoot = xamlRoot
        };
        dialog.IsPrimaryButtonEnabled = false;
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        return box.Text.Trim();
    }
}
