using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rise.App.Player;

namespace Rise.App.Views;

internal sealed class TransportPanel : StackPanel
{
    private readonly MpvPlaybackService playback;
    private readonly Button playPause;
    private readonly Slider seek;
    private readonly Slider volume;
    private readonly TextBlock status;
    private readonly DispatcherTimer timer;
    private bool updatingSeek;

    public TransportPanel(MpvPlaybackService playback)
    {
        this.playback = playback;
        Spacing = 8;
        Padding = new Thickness(16);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        playPause = new Button { Content = "Play / Pause" };
        playPause.Click += async (_, _) => await this.playback.TogglePauseAsync();
        var stop = new Button { Content = "Stop" };
        stop.Click += async (_, _) => await this.playback.StopAsync();
        buttons.Children.Add(playPause);
        buttons.Children.Add(stop);
        Children.Add(buttons);

        var pathBox = new TextBox { PlaceholderText = "Path or URL to open" };
        var open = new Button { Content = "Open" };
        open.Click += async (_, _) =>
        {
            var target = pathBox.Text?.Trim();
            if (!string.IsNullOrEmpty(target))
                await this.playback.OpenAsync(target);
        };
        var openRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        openRow.Children.Add(pathBox);
        openRow.Children.Add(open);
        Children.Add(openRow);

        status = new TextBlock { Text = "Ready" };
        Children.Add(status);

        seek = new Slider { Minimum = 0, Maximum = 1, Header = "Position" };
        seek.ValueChanged += (_, e) =>
        {
            if (!updatingSeek) this.playback.Seek((long)e.NewValue);
        };
        Children.Add(seek);

        volume = new Slider { Minimum = 0, Maximum = 100, Value = 100, Header = "Volume" };
        volume.ValueChanged += (_, e) =>
        {
            if (this.playback.CanSetVolume) this.playback.Volume = (int)e.NewValue;
        };
        Children.Add(volume);

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
    }

    private void Refresh()
    {
        var state = playback.GetState();
        playPause.Content = state.IsPlaying ? "Pause" : "Play";
        status.Text = state.Duration > 0
            ? $"{Format(state.Position)} / {Format(state.Duration)}"
            : "Ready";
        updatingSeek = true;
        seek.Maximum = Math.Max(1, state.Duration);
        seek.Value = state.Position;
        updatingSeek = false;
    }

    private static string Format(long milliseconds) =>
        TimeSpan.FromMilliseconds(milliseconds).ToString(@"mm\:ss");
}
