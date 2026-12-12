using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.App.Player.Services;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Storage.Streams;

namespace Rise.App.Player;

public sealed class AlbumArtView : UserControl
{
    private readonly Image image = new() { Stretch = Stretch.Uniform, MaxWidth = 640, MaxHeight = 640 };
    private readonly StackPanel placeholder = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Spacing = 12
    };
    private int request;
    private byte[]? lastArtworkData;

    public static readonly DependencyProperty ArtworkProperty = DependencyProperty.Register(
        nameof(Artwork), typeof(byte[]), typeof(AlbumArtView), new PropertyMetadata(null, OnArtworkChanged));

    public byte[]? Artwork
    {
        get => (byte[]?)GetValue(ArtworkProperty);
        set => SetValue(ArtworkProperty, value);
    }

    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(AlbumArtView), new PropertyMetadata(false, (sender, args) =>
        {
            var view = (AlbumArtView)sender;
            var compact = (bool)args.NewValue;
            view.placeholder.Children[0].SetValue(WidthProperty, compact ? 32d : 96d);
            view.placeholder.Children[0].SetValue(HeightProperty, compact ? 32d : 96d);
            view.placeholder.Children[1].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            view.placeholder.Spacing = compact ? 0 : 12;
        }));

    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public AlbumArtView()
    {
        AutomationProperties.SetName(image, Strings.Get("Ui_Album_Art_Name.Text"));
        placeholder.Children.Add(new SymbolIcon(Symbol.Audio) { Width = 96, Height = 96 });
        placeholder.Children.Add(new TextBlock { Text = Strings.Get("Ui_No_Album_Art.Text"), HorizontalAlignment = HorizontalAlignment.Center });
        var grid = new Grid();
        grid.Children.Add(image);
        grid.Children.Add(placeholder);
        Content = grid;
    }

    private static void OnArtworkChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((AlbumArtView)sender).LoadArtwork((byte[]?)args.NewValue);

    private async void LoadArtwork(byte[]? data)
    {
        if (data != null && lastArtworkData != null &&
            (ReferenceEquals(data, lastArtworkData) || (data.Length == lastArtworkData.Length && data.AsSpan().SequenceEqual(lastArtworkData))))
        {
            return;
        }
        lastArtworkData = data;
        var version = ++request;
        image.Source = null;
        placeholder.Visibility = Visibility.Visible;
        ((TextBlock)placeholder.Children[1]).Text = Strings.Get("Ui_No_Album_Art.Text");
        if (data == null || data.Length == 0) return;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(data);
                await writer.StoreAsync();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage { DecodePixelWidth = 640 };
            await bitmap.SetSourceAsync(stream);
            if (version != request) return;
            image.Source = bitmap;
            placeholder.Visibility = Visibility.Collapsed;
            HoverAnimation.FadeIn(image);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (version != request) return;
            ((TextBlock)placeholder.Children[1]).Text = Strings.Get("Ui_Album_Art_Failed.Text");
        }
    }
}
