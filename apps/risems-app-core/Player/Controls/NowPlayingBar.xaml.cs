using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System;
using System.ComponentModel;
using Windows.System;

namespace Rise.App.Player;

public sealed partial class NowPlayingBar : UserControl
{
    public PlayerViewModel ViewModel { get; }
    private readonly Action onExpand;
    private bool isSeeking;

    public NowPlayingBar(PlayerViewModel viewModel, Action onExpand, Action onQueueClick)
    {
        ViewModel = viewModel;
        this.onExpand = onExpand;
        InitializeComponent();
        TransportBar.Initialize(viewModel, isMiniBar: true, queueAction: onQueueClick);

        MiniSeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => isSeeking = true), true);
        MiniSeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) =>
        {
            ViewModel.Seek(MiniSeekSlider.Value);
            isSeeking = false;
        }), true);
        MiniSeekSlider.PointerCaptureLost += (_, _) =>
        {
            if (isSeeking)
            {
                ViewModel.Seek(MiniSeekSlider.Value);
                isSeeking = false;
            }
        };

        ViewModel.PropertyChanged += OnViewModelChanged;
        UpdateLayoutPlacement();
        SyncPosition();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.Position))
        {
            SyncPosition();
        }
        else if (e.PropertyName is nameof(PlayerViewModel.Duration) or nameof(PlayerViewModel.Properties)
            or nameof(PlayerViewModel.LayoutMode) or nameof(PlayerViewModel.CanSeek))
        {
            Bindings.Update();
            UpdateLayoutPlacement();
            SyncPosition();
        }
    }

    private void UpdateLayoutPlacement()
    {
        bool isWmp = ViewModel.LayoutMode == PlayerLayoutMode.WindowsMediaPlayer;
        if (isWmp)
        {
            // WMP mode: Album art + info on Left, Transport controls centered across full bar
            TransportBar.SetDefaultCenterElement(null);
            if (!MiniPlayerRoot.Children.Contains(NowPlayingInfoButton))
                MiniPlayerRoot.Children.Add(NowPlayingInfoButton);
            Grid.SetRow(NowPlayingInfoButton, 1);
            Grid.SetColumn(NowPlayingInfoButton, 0);
            NowPlayingInfoButton.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            // Standard (Default) mode: Controls on Left, Album art + info in Middle, Other controls on Right
            MiniPlayerRoot.Children.Remove(NowPlayingInfoButton);
            TransportBar.SetDefaultCenterElement(NowPlayingInfoButton);
        }
    }

    private void SyncPosition()
    {
        if (isSeeking) return;
        double max = ViewModel.Duration > 0 ? ViewModel.Duration : 1;
        if (Math.Abs(MiniSeekSlider.Maximum - max) > 0.5)
            MiniSeekSlider.Maximum = max;
        MiniSeekSlider.Value = Math.Clamp(ViewModel.Position, 0, max);
    }

    private void OnSeekValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (isSeeking) ViewModel.Seek(e.NewValue);
    }

    private void OnSeekKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End
            or VirtualKey.PageUp or VirtualKey.PageDown)
        {
            ViewModel.Seek(MiniSeekSlider.Value);
        }
    }

    private void OnExpandClick(object sender, RoutedEventArgs e) => onExpand();
}
