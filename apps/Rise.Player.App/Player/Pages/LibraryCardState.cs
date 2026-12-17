using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Rise.App.Player;

// Per-card display state for the album grid. Bound from the card template and updated by the View menu.
public sealed class LibraryCardState : INotifyPropertyChanged
{
    private ImageSource? cover;
    private ImageSource? logo;
    private Visibility artVisibility = Visibility.Visible;
    private Visibility placeholderVisibility = Visibility.Visible;
    private Visibility artContainerVisibility = Visibility.Visible;
    private Visibility titleVisibility = Visibility.Visible;
    private Visibility logoVisibility = Visibility.Collapsed;
    private Visibility trackCountVisibility = Visibility.Collapsed;
    private Visibility runtimeVisibility = Visibility.Collapsed;
    private Visibility yearVisibility = Visibility.Collapsed;
    private Visibility ratingVisibility = Visibility.Collapsed;
    private Visibility detailsVisibility = Visibility.Collapsed;
    private Visibility playButtonVisibility = Visibility.Visible;

    public event PropertyChangedEventHandler? PropertyChanged;

    // Set once a card's art has been fetched, so a template swap does not fetch it again.
    public bool ArtLoaded { get; set; }

    public ImageSource? Cover
    {
        get => cover;
        set => Set(ref cover, value);
    }

    public ImageSource? Logo
    {
        get => logo;
        set => Set(ref logo, value);
    }

    public Visibility ArtVisibility
    {
        get => artVisibility;
        set => Set(ref artVisibility, value);
    }

    public Visibility PlaceholderVisibility
    {
        get => placeholderVisibility;
        set => Set(ref placeholderVisibility, value);
    }

    // Hides the whole art container, not just its contents.
    public Visibility ArtContainerVisibility
    {
        get => artContainerVisibility;
        set => Set(ref artContainerVisibility, value);
    }

    public Visibility TitleVisibility
    {
        get => titleVisibility;
        set => Set(ref titleVisibility, value);
    }

    public Visibility LogoVisibility
    {
        get => logoVisibility;
        set => Set(ref logoVisibility, value);
    }

    public Visibility TrackCountVisibility
    {
        get => trackCountVisibility;
        set => Set(ref trackCountVisibility, value);
    }

    public Visibility RuntimeVisibility
    {
        get => runtimeVisibility;
        set => Set(ref runtimeVisibility, value);
    }

    public Visibility YearVisibility
    {
        get => yearVisibility;
        set => Set(ref yearVisibility, value);
    }

    public Visibility RatingVisibility
    {
        get => ratingVisibility;
        set => Set(ref ratingVisibility, value);
    }

    public Visibility DetailsVisibility
    {
        get => detailsVisibility;
        set => Set(ref detailsVisibility, value);
    }

    public Visibility PlayButtonVisibility
    {
        get => playButtonVisibility;
        set => Set(ref playButtonVisibility, value);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
