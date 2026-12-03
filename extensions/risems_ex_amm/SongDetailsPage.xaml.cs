using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;

namespace Rise.Amm;

public sealed class SongDetailsPage : Page
{
    private readonly List<Action<SongPropertiesViewModel>> bindings = new();
    private readonly List<FrameworkElement> audioOnly = new();
    private readonly List<FrameworkElement> videoOnly = new();

    private SongPropertiesViewModel? viewModel;

    public SongPropertiesViewModel ViewModel => viewModel!;

    public SongDetailsPage(SongPropertiesViewModel vm)
    {
        var primary = Card(new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 16,
            Children =
            {
                BuildHeader(),
                Divider(),
                Track(BuildAudioMetadata(), audioOnly),
                Track(BuildVideoMetadata(), videoOnly)
            }
        });

        Content = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 8,
            Children =
            {
                primary,
                Track(Card(BuildAudioSecondary()), audioOnly),
                Track(Card(BuildVideoTechnical()), videoOnly),
                Track(Card(BuildAudioExtra()), audioOnly),
                Track(Card(BuildVideoExtra()), videoOnly),
                Card(BuildComment())
            }
        };
        ApplyViewModel(vm);
    }

    private void ApplyViewModel(SongPropertiesViewModel vm)
    {
        viewModel = vm;
        foreach (var element in audioOnly)
        {
            element.SetBinding(UIElement.VisibilityProperty, UiHelpers.BindVisibility(vm, nameof(vm.IsAudio)));
        }
        foreach (var element in videoOnly)
        {
            element.SetBinding(UIElement.VisibilityProperty, UiHelpers.BindVisibility(vm, nameof(vm.IsVideo)));
        }
        foreach (var bind in bindings)
        {
            bind(vm);
        }
    }

    private Grid BuildHeader()
    {
        var artwork = new Image { Width = 96, Height = 96, Stretch = Stretch.UniformToFill };
        var artworkFrame = new Border
        {
            Width = 96,
            Height = 96,
            CornerRadius = new CornerRadius(6),
            Background = UiHelpers.Theme<Brush>("CardBackgroundFillColorSecondaryBrush"),
            Child = new Grid
            {
                Children =
                {
                    new FontIcon
                    {
                        Glyph = "\uE8D6",
                        FontSize = 32,
                        Foreground = UiHelpers.Theme<Brush>("TextFillColorSecondaryBrush")
                    },
                    artwork
                }
            }
        };

        var title = new TextBlock
        {
            FontSize = 20,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var subtitle = new TextBlock
        {
            Foreground = UiHelpers.Theme<Brush>("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var exportItem = new MenuFlyoutItem
        {
            Text = "Export thumbnail",
            Icon = new FontIcon { Glyph = "\uE159" }
        };
        var thumbnailButton = new SplitButton
        {
            Content = "Edit thumbnail",
            Flyout = new MenuFlyout
            {
                Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
                Items = { exportItem }
            }
        };

        var info = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 6,
            Children = { title, subtitle, thumbnailButton }
        };

        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(artworkFrame);
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        bindings.Add(vm =>
        {
            artwork.SetBinding(Image.SourceProperty, new Binding
            {
                Source = vm,
                Path = new PropertyPath(nameof(vm.Artwork)),
                Mode = BindingMode.OneWay,
                Converter = new ArtworkBitmapConverter()
            });
            title.SetBinding(TextBlock.TextProperty, UiHelpers.Bind(vm, nameof(vm.Title)));
            subtitle.SetBinding(TextBlock.TextProperty, UiHelpers.Bind(vm, nameof(vm.HeaderSubtitle)));
            thumbnailButton.Command = vm.PickArtworkCommand;
            thumbnailButton.SetBinding(Control.IsEnabledProperty, UiHelpers.Bind(vm, nameof(vm.IsLocal)));
            exportItem.Command = vm.ExportArtworkCommand;
        });

        return grid;
    }

    private Grid BuildAudioMetadata()
    {
        var grid = LabelValueGrid(34, 34, 34, 34, 34, 34);
        AddFieldRow(grid, 0, "Title", nameof(SongPropertiesViewModel.Title));
        AddFieldRow(grid, 1, "Artist(s)", nameof(SongPropertiesViewModel.Artist));
        AddFieldRow(grid, 2, "Album", nameof(SongPropertiesViewModel.Album));
        AddFieldRow(grid, 3, "Track number", nameof(SongPropertiesViewModel.Track));
        AddFieldRow(grid, 4, "Genre", nameof(SongPropertiesViewModel.Genres));
        AddFieldRow(grid, 5, "Release year", nameof(SongPropertiesViewModel.Year));
        return grid;
    }

    private Grid BuildVideoMetadata()
    {
        var grid = LabelValueGrid(34, 34);
        AddFieldRow(grid, 0, "Title", nameof(SongPropertiesViewModel.Title));
        AddFieldRow(grid, 1, "Release year", nameof(SongPropertiesViewModel.Year));
        return grid;
    }

    private Grid BuildAudioSecondary()
    {
        var grid = LabelValueGrid(34, 34, 34, 34);
        AddFieldRow(grid, 0, "Album artist", nameof(SongPropertiesViewModel.AlbumArtist));
        AddFieldRow(grid, 1, "Disc", nameof(SongPropertiesViewModel.Disc));

        var bitrate = new TextBlock
        {
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        AddRow(grid, 2, "Bitrate", bitrate);

        var rating = new RatingControl
        {
            Margin = new Thickness(8, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsClearEnabled = true
        };
        AddRow(grid, 3, "Rating", rating);

        bindings.Add(vm =>
        {
            void UpdateBitrate() => bitrate.Text = vm.Bitrate + " kbps";
            UpdateBitrate();
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Bitrate)) UpdateBitrate(); };
            rating.Value = (int)Math.Round(vm.Rating);
            rating.IsReadOnly = vm.IsReadOnly;
            rating.ValueChanged += (_, _) => vm.Rating = rating.Value;
        });
        return grid;
    }

    private Grid BuildVideoTechnical()
    {
        var grid = LabelValueGrid(30, 30, 0, 0);
        AddValueRow(grid, 0, "Resolution", nameof(SongPropertiesViewModel.Resolution));
        AddValueRow(grid, 1, "Duration", nameof(SongPropertiesViewModel.DurationText));
        AddValueRow(grid, 2, "Audio tracks", nameof(SongPropertiesViewModel.AudioSummary), wrap: true);
        AddValueRow(grid, 3, "Subtitles", nameof(SongPropertiesViewModel.SubtitleSummary), wrap: true);
        return grid;
    }

    private Grid BuildAudioExtra()
    {
        var grid = LabelValueGrid(34, 34, 34, 34, 34, 34, 34, 34);
        AddFieldRow(grid, 0, "Subtitle", nameof(SongPropertiesViewModel.Subtitle));
        AddFieldRow(grid, 1, "Composers", nameof(SongPropertiesViewModel.Composers));
        AddFieldRow(grid, 2, "Conductor", nameof(SongPropertiesViewModel.Conductor));
        AddFieldRow(grid, 3, "Grouping", nameof(SongPropertiesViewModel.Grouping));
        AddFieldRow(grid, 4, "BPM", nameof(SongPropertiesViewModel.BeatsPerMinute));
        AddFieldRow(grid, 5, "Track count", nameof(SongPropertiesViewModel.TrackCount));
        AddFieldRow(grid, 6, "Disc count", nameof(SongPropertiesViewModel.DiscCount));
        AddFieldRow(grid, 7, "Copyright", nameof(SongPropertiesViewModel.Copyright));
        return grid;
    }

    private Grid BuildVideoExtra()
    {
        var grid = LabelValueGrid(34, 34, 34, 34, 34, 34);
        AddFieldRow(grid, 0, "Subtitle", nameof(SongPropertiesViewModel.Subtitle));
        AddFieldRow(grid, 1, "Directors", nameof(SongPropertiesViewModel.Artist));
        AddFieldRow(grid, 2, "Producers", nameof(SongPropertiesViewModel.AlbumArtist));
        AddFieldRow(grid, 3, "Writers", nameof(SongPropertiesViewModel.Composers));
        AddFieldRow(grid, 4, "Genre", nameof(SongPropertiesViewModel.Genres));
        AddFieldRow(grid, 5, "Copyright", nameof(SongPropertiesViewModel.Copyright));
        return grid;
    }

    private StackPanel BuildComment()
    {
        var box = MakeFieldTextBox(acceptsReturn: true, wrap: true);
        box.MinHeight = 72;
        BindField(box, nameof(SongPropertiesViewModel.Comment));

        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock
                {
                    Foreground = UiHelpers.Theme<Brush>("TextFillColorSecondaryBrush"),
                    Text = "Comments"
                },
                box
            }
        };
    }

    private void AddFieldRow(Grid grid, int row, string label, string propertyName)
    {
        var box = MakeFieldTextBox();
        BindField(box, propertyName);
        AddRow(grid, row, label, box);
    }

    private void AddValueRow(Grid grid, int row, string label, string propertyName, bool wrap = false)
    {
        var text = new TextBlock
        {
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        bindings.Add(vm => text.SetBinding(TextBlock.TextProperty, UiHelpers.Bind(vm, propertyName)));
        AddRow(grid, row, label, text);
    }

    private void BindField(TextBox box, string propertyName)
    {
        bindings.Add(vm =>
        {
            box.SetBinding(TextBox.TextProperty, UiHelpers.Bind(vm, propertyName, BindingMode.TwoWay));
            box.SetBinding(TextBox.IsReadOnlyProperty, UiHelpers.Bind(vm, nameof(SongPropertiesViewModel.IsReadOnly)));
        });
    }

    private static TextBox MakeFieldTextBox(bool acceptsReturn = false, bool wrap = false) => new()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Left,
        AcceptsReturn = acceptsReturn,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
    };

    private static T Track<T>(T element, List<FrameworkElement> group) where T : FrameworkElement
    {
        group.Add(element);
        return element;
    }

    private static Border Card(FrameworkElement child) => new()
    {
        Background = UiHelpers.Theme<Brush>("CardBackgroundFillColorDefaultBrush"),
        BorderBrush = UiHelpers.Theme<Brush>("CardStrokeColorDefaultBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16),
        Child = child
    };

    private static Rectangle Divider() => new()
    {
        Height = 1,
        Margin = new Thickness(-16, 0, -16, 0),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Fill = UiHelpers.Theme<Brush>("DividerStrokeColorDefaultBrush")
    };

    // A row height of 0 means Auto.
    private static Grid LabelValueGrid(params double[] rowHeights)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var height in rowHeights)
        {
            grid.RowDefinitions.Add(new RowDefinition
            {
                Height = height > 0 ? new GridLength(height) : GridLength.Auto
            });
        }
        return grid;
    }

    private static void AddRow(Grid grid, int row, string label, FrameworkElement value)
    {
        var labelText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = UiHelpers.Theme<Brush>("TextFillColorSecondaryBrush"),
            Text = label
        };
        Grid.SetRow(labelText, row);
        Grid.SetColumn(labelText, 0);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        grid.Children.Add(labelText);
        grid.Children.Add(value);
    }
}
