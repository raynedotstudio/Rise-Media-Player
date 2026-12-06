using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.App.Player.Extensions;
using Rise.Visualiser;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Rise.App.Player;

public class MpvVideoView : UserControl, IDisposable, IVideoFrameSink
{
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly DispatcherQueueTimer renderTimer;
    private readonly VideoFramePump pump;
    private Stream? bitmapStream;
    private readonly List<(DependencyObject Element, long Token)> visibilityWatchers = new();
    private MpvPlaybackService? playback;
    private byte[] bitmapFrame = Array.Empty<byte>();
    private int bitmapWidth;
    private int bitmapHeight;
    private int bitmapStride;
    private bool disposed;
    private WriteableBitmap? bitmap;

    internal long PresentedFrames => pump.PresentedFrames;
    internal double RenderMilliseconds => pump.RenderMilliseconds;

    public static readonly DependencyProperty FillWindowProperty = DependencyProperty.Register(
        nameof(FillWindow), typeof(bool), typeof(MpvVideoView), new PropertyMetadata(false,
            (sender, args) => ((MpvVideoView)sender).UpdateStretch()));

    public static readonly DependencyProperty FitModeProperty = DependencyProperty.Register(
        nameof(FitMode), typeof(VideoFitMode), typeof(MpvVideoView), new PropertyMetadata(VideoFitMode.Fit,
            (sender, args) => ((MpvVideoView)sender).UpdateStretch()));

    public VideoFitMode FitMode
    {
        get => (VideoFitMode)GetValue(FitModeProperty);
        set => SetValue(FitModeProperty, value);
    }

    private void UpdateStretch()
    {
        image.Stretch = Stretch.Fill;
        UpdateImageLayout();
    }

    private void UpdateImageLayout()
    {
        var mode = FillWindow ? VideoFitMode.Fill : FitMode;
        var (targetWidth, targetHeight) = VideoLayout.GetSize(ActualWidth, ActualHeight,
            bitmap?.PixelWidth ?? ActualWidth, bitmap?.PixelHeight ?? ActualHeight, mode);
        image.Width = targetWidth;
        image.Height = targetHeight;
        Canvas.SetLeft(image, (ActualWidth - targetWidth) / 2);
        Canvas.SetTop(image, (ActualHeight - targetHeight) / 2);
    }

    public bool FillWindow
    {
        get => (bool)GetValue(FillWindowProperty);
        set => SetValue(FillWindowProperty, value);
    }

    public MpvVideoView()
    {
        var viewport = new Canvas();
        viewport.Children.Add(image);
        Content = viewport;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        SizeChanged += (_, _) =>
        {
            UpdateImageLayout();
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, ActualWidth, ActualHeight) };
        };
        pump = new VideoFramePump(this);
        renderTimer = DispatcherQueue.CreateTimer();
        renderTimer.Interval = TimeSpan.FromMilliseconds(33);
        renderTimer.Tick += RenderFrame;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void Attach(MpvPlaybackService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        ObjectDisposedException.ThrowIf(disposed, this);
        pump.Attach(service);
        playback = service;
        UpdateRenderTimer();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        ClearVisibilityWatchers();
        DependencyObject? current = this;
        while (current != null)
        {
            var watched = current;
            var token = watched.RegisterPropertyChangedCallback(UIElement.VisibilityProperty,
                (_, _) => UpdateRenderTimer());
            visibilityWatchers.Add((watched, token));
            current = VisualTreeHelper.GetParent(current);
        }
        UpdateRenderTimer();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        renderTimer.Stop();
        ClearVisibilityWatchers();
    }

    private void ClearVisibilityWatchers()
    {
        foreach (var (element, token) in visibilityWatchers)
            element.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
        visibilityWatchers.Clear();
    }

    private bool IsEffectivelyVisible()
    {
        if (!IsLoaded) return false;
        DependencyObject? current = this;
        while (current != null)
        {
            if (current is UIElement element && element.Visibility != Visibility.Visible) return false;
            current = VisualTreeHelper.GetParent(current);
        }
        return true;
    }

    private void UpdateRenderTimer()
    {
        if (disposed || playback == null || playback.IsDisposed || pump.Faulted || !IsEffectivelyVisible())
            renderTimer.Stop();
        else if (!renderTimer.IsRunning)
            renderTimer.Start();
    }

    private void RenderFrame(DispatcherQueueTimer sender, object args)
    {
        if (disposed || !IsEffectivelyVisible())
        {
            UpdateRenderTimer();
            return;
        }
        if (!pump.RenderFrame() && pump.Faulted)
            renderTimer.Stop();
    }

    void IVideoFrameSink.Clear()
    {
        bitmap = null;
        image.Source = null;
    }

    void IVideoFrameSink.Present(ReadOnlySpan<byte> bgra, int outputWidth, int outputHeight, int outputStride)
    {
        if (bitmap == null || bitmapWidth != outputWidth || bitmapHeight != outputHeight)
        {
            bitmapStream?.Dispose();
            bitmap = new WriteableBitmap(outputWidth, outputHeight);
            bitmapStream = bitmap.PixelBuffer.AsStream();
            bitmapWidth = outputWidth;
            bitmapHeight = outputHeight;
            image.Source = bitmap;
            UpdateImageLayout();
        }
        bitmapStream!.Position = 0;
        bitmapStream.Write(bgra);
        bitmap.Invalidate();
        bitmapFrame = bgra.ToArray();
        bitmapStride = outputStride;
    }

    internal bool CaptionNeedsLightForeground(double captionWidth, double captionHeight, bool overlayVisible, double? left = null)
    {
        if (bitmap == null || bitmapFrame.Length == 0 || image.Width <= 0 || image.Height <= 0) return true;
        var width = bitmapWidth;
        var height = bitmapHeight;
        var stride = bitmapStride;
        double luminance = 0;
        const int samples = 8;
        for (var row = 0; row < samples; row++)
        {
            for (var column = 0; column < samples; column++)
            {
                var x = (left ?? ActualWidth - captionWidth) + captionWidth * (column + 0.5) / samples;
                var y = captionHeight * (row + 0.5) / samples;
                var sourceX = (int)Math.Floor((x - Canvas.GetLeft(image)) * width / image.Width);
                var sourceY = (int)Math.Floor((y - Canvas.GetTop(image)) * height / image.Height);
                if (sourceX < 0 || sourceX >= width || sourceY < 0 || sourceY >= height) continue;
                var offset = sourceY * stride + sourceX * 4;
                var tint = overlayVisible ? 127d / 255 : 1;
                luminance += 0.2126 * Linear(bitmapFrame[offset + 2] * tint / 255)
                    + 0.7152 * Linear(bitmapFrame[offset + 1] * tint / 255)
                    + 0.0722 * Linear(bitmapFrame[offset] * tint / 255);
            }
        }
        return luminance / (samples * samples) < 0.179;
    }

    private static double Linear(double channel) => channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        GC.SuppressFinalize(this);
        renderTimer.Stop();
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        ClearVisibilityWatchers();
        playback = null;
        pump.Detach();
        pump.Dispose();
        bitmapStream?.Dispose();
        bitmapStream = null;
        bitmapFrame = Array.Empty<byte>();
        image.Source = null;
        bitmap = null;
    }
}
