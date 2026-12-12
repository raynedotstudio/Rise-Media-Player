using System;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Enumeration;
using Windows.Media.Casting;
using Windows.Media.Core;
using Rise.App.Player.Services;

namespace Rise.App.Player;

/// <summary>
/// Screenbox-style Cast flyout for discovering and casting to nearby Windows casting devices.
/// </summary>
internal static class CastFlyoutHelper
{
    private sealed record CastDeviceEntry(string Id, string Name, string Glyph);

    private static CastingConnection? activeConnection;
    private static Windows.Media.Playback.MediaPlayer? castingMediaPlayer;

    internal static void ShowCastFlyout(FrameworkElement? anchor, PlayerViewModel model)
    {
        if (anchor == null || anchor.XamlRoot == null) return;

        var dispatcher = anchor.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
        var devices = new ObservableCollection<CastDeviceEntry>();

        var statusRing = new ProgressRing { Width = 16, Height = 16, IsActive = true };
        var statusText = new TextBlock
        {
            Text = activeConnection != null ? Strings.Get("Cast_Casting_Active.Text") : Strings.Get("Cast_Looking.Text"),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 13,
            Opacity = 0.85
        };

        var headerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { statusRing, statusText }
        };

        var emptyText = new TextBlock
        {
            Text = Strings.Get("Cast_No_Devices.Text"),
            FontSize = 12,
            Opacity = 0.65,
            Margin = new Thickness(0, 6, 0, 6),
            Visibility = Visibility.Collapsed
        };

        var deviceList = new ListView
        {
            ItemsSource = devices,
            SelectionMode = ListViewSelectionMode.Single,
            MaxHeight = 220,
            ItemTemplate = CreateDeviceItemTemplate()
        };

        var castButton = new Button
        {
            Content = "Cast",
            Style = Application.Current.Resources["AccentButtonStyle"] as Style,
            IsEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var disconnectButton = new Button
        {
            Content = "Disconnect",
            Visibility = (activeConnection != null).ToVisibility(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        deviceList.SelectionChanged += (_, _) =>
        {
            castButton.IsEnabled = deviceList.SelectedItem is CastDeviceEntry && model.HasMedia;
        };

        var root = new StackPanel
        {
            Width = 300,
            Spacing = 10,
            Children = { headerRow, emptyText, deviceList, castButton, disconnectButton }
        };

        var flyout = new Flyout { Content = root };

        DeviceWatcher? watcher = null;
        try
        {
            var selector = CastingDevice.GetDeviceSelector(CastingPlaybackTypes.Audio | CastingPlaybackTypes.Video);
            watcher = DeviceInformation.CreateWatcher(selector);

            watcher.Added += (_, info) =>
            {
                dispatcher.TryEnqueue(() =>
                {
                    if (devices.Any(d => d.Id == info.Id)) return;
                    devices.Add(new CastDeviceEntry(info.Id, info.Name, "\uEC15"));
                    emptyText.Visibility = Visibility.Collapsed;
                });
            };

            watcher.Removed += (_, update) =>
            {
                dispatcher.TryEnqueue(() =>
                {
                    var match = devices.FirstOrDefault(d => d.Id == update.Id);
                    if (match != null) devices.Remove(match);
                    if (devices.Count == 0) emptyText.Visibility = Visibility.Visible;
                });
            };

            watcher.EnumerationCompleted += (_, _) =>
            {
                dispatcher.TryEnqueue(() =>
                {
                    statusRing.IsActive = false;
                    statusRing.Visibility = Visibility.Collapsed;
                    statusText.Text = devices.Count > 0 ? Strings.Get("Cast_To_Device.Text") : Strings.Get("Cast_Title.Text");
                    emptyText.Visibility = (devices.Count == 0).ToVisibility();
                });
            };

            watcher.Start();
        }
        catch
        {
            statusRing.IsActive = false;
            statusRing.Visibility = Visibility.Collapsed;
            statusText.Text = Strings.Get("Cast_Title.Text");
            emptyText.Text = Strings.Get("Cast_Discovery_Unavailable.Text");
            emptyText.Visibility = Visibility.Visible;
        }

        castButton.Click += async (_, _) =>
        {
            if (deviceList.SelectedItem is not CastDeviceEntry entry) return;
            var path = model.Properties?.Path;
            if (string.IsNullOrWhiteSpace(path)) return;

            castButton.IsEnabled = false;
            statusRing.IsActive = true;
            statusRing.Visibility = Visibility.Visible;
            statusText.Text = Strings.Format("Cast_Connecting.Text", entry.Name);

            try
            {
                await DisconnectAsync();
                var device = await CastingDevice.FromIdAsync(entry.Id);
                if (device == null)
                {
                    statusText.Text = Strings.Get("Cast_Device_Unavailable.Text");
                    return;
                }

                castingMediaPlayer = new Windows.Media.Playback.MediaPlayer();
                var uri = Uri.TryCreate(path, UriKind.Absolute, out var parsed)
                    ? parsed
                    : new Uri(path);
                castingMediaPlayer.Source = Windows.Media.Core.MediaSource.CreateFromUri(uri);

                activeConnection = device.CreateCastingConnection();
                var result = await activeConnection.RequestStartCastingAsync(castingMediaPlayer.GetAsCastingSource());
                if (result == CastingConnectionErrorStatus.Succeeded)
                {
                    statusText.Text = Strings.Format("Cast_Casting_To.Text", entry.Name);
                    disconnectButton.Visibility = Visibility.Visible;
                }
                else
                {
                    statusText.Text = Strings.Format("Cast_Failed.Text", result);
                    await DisconnectAsync();
                }
            }
            catch (Exception ex)
            {
                statusText.Text = Strings.Format("Cast_Failed.Text", ex.Message);
                await DisconnectAsync();
            }
            finally
            {
                statusRing.IsActive = false;
                statusRing.Visibility = Visibility.Collapsed;
                castButton.IsEnabled = deviceList.SelectedItem is CastDeviceEntry;
            }
        };

        disconnectButton.Click += (_, _) => _ = ErrorDialog.Guard(castButton.XamlRoot, async () =>
        {
            await DisconnectAsync();
            disconnectButton.Visibility = Visibility.Collapsed;
            statusText.Text = Strings.Get("Cast_Disconnected.Text");
        });

        flyout.Closed += (_, _) =>
        {
            try
            {
                if (watcher != null &&
                    (watcher.Status == DeviceWatcherStatus.Started || watcher.Status == DeviceWatcherStatus.EnumerationCompleted))
                {
                    watcher.Stop();
                }
            }
            catch { }
        };

        FlyoutPlacement.ShowAtBottomRight(flyout, anchor);
    }

    private static async System.Threading.Tasks.Task DisconnectAsync()
    {
        try
        {
            if (activeConnection != null)
            {
                await activeConnection.DisconnectAsync();
                activeConnection.Dispose();
                activeConnection = null;
            }
        }
        catch { activeConnection = null; }

        try
        {
            castingMediaPlayer?.Dispose();
            castingMediaPlayer = null;
        }
        catch { castingMediaPlayer = null; }
    }

    private static DataTemplate CreateDeviceItemTemplate()
    {
        const string xaml =
            "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
            "<StackPanel Orientation=\"Horizontal\" Spacing=\"10\" Padding=\"4,6\">" +
            "<FontIcon Glyph=\"{Binding Glyph}\" FontSize=\"16\" />" +
            "<TextBlock Text=\"{Binding Name}\" VerticalAlignment=\"Center\" TextTrimming=\"CharacterEllipsis\" />" +
            "</StackPanel>" +
            "</DataTemplate>";
        return (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(xaml);
    }
}
