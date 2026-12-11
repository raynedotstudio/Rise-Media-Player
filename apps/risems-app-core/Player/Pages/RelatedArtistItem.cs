using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Rise.App.Player;

// One artist tile in the related-artists grid. The photo loads after the tile is created.
public sealed class RelatedArtistItem : INotifyPropertyChanged
{
    private ImageSource? image;

    public RelatedArtistItem(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public ImageSource? Image
    {
        get => image;
        private set
        {
            image = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlaceholderVisibility));
        }
    }

    public Visibility PlaceholderVisibility => Image is null ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task LoadImageAsync()
    {
        var uri = await ArtistCardArtwork.LoadAsync(Name, ArtistArtKind.Photo);
        if (uri is null) return;
        Image = new BitmapImage(uri);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
