using System;
using System.ComponentModel;
using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;

namespace Rise.App.Player;

/// <summary>
/// Shared Open menu used by the content hub sidebar, the hub home page and the player menus.
/// Keeps the same commands, labels and icons everywhere.
/// </summary>
internal static class OpenMediaMenu
{
    public static MenuFlyout Create(IContentHubHost host)
    {
        var flyout = new MenuFlyout();
        var audioCd = Item(Strings.Get("Menu_Open_Audio_Cd.Text"), Icons.AudioCd, host.OpenAudioCdCommand);
        var dvd = Item(Strings.Get("Menu_Open_Dvd.Text"), Icons.Dvd, host.OpenDvdCommand);
        flyout.Items.Add(Item(Strings.Get("Menu_Open_Files.Text"), Icons.OpenFiles, host.OpenFilesCommand));
        flyout.Items.Add(Item(Strings.Get("Menu_Open_Folder.Text"), Icons.OpenFolder, host.OpenFolderCommand));
        flyout.Items.Add(Item(Strings.Get("Menu_Open_Url.Text"), Icons.OpenUrl, host.RequestStreamCommand));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(audioCd);
        flyout.Items.Add(dvd);

        void UpdateDiscItems()
        {
            audioCd.Visibility = host.HasAudioCd ? Visibility.Visible : Visibility.Collapsed;
            dvd.Visibility = host.HasDvd ? Visibility.Visible : Visibility.Collapsed;
        }

        void OnHostChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(IContentHubHost.HasAudioCd) or nameof(IContentHubHost.HasDvd)) UpdateDiscItems();
        }

        UpdateDiscItems();
        flyout.Opening += (_, _) =>
        {
            UpdateDiscItems();
            host.PropertyChanged += OnHostChanged;
            _ = host.RefreshDiscAvailabilityAsync();
        };
        flyout.Closed += (_, _) => host.PropertyChanged -= OnHostChanged;
        return flyout;
    }

    private static MenuFlyoutItem Item(string text, string glyph, ICommand command) =>
        new() { Text = text, Icon = MenuIcons.Create(glyph), Command = command };
}
