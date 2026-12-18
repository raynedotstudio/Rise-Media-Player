using System;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Rise.DeviceSupport;

internal sealed class AppleDeviceDetailsPage : UserControl
{
    private readonly AppleDeviceDetailsViewModel viewModel;
    private readonly ProgressRing loadingRing;
    private readonly ScrollViewer pageScroll;
    private readonly Image heroImage;
    private readonly FontIcon heroGlyph;
    private readonly TextBlock titleText;
    private readonly TextBlock typeText;
    private readonly Button playBtn;
    private readonly Button shuffleBtn;
    private readonly Segmented categorySwitch;

    private readonly Grid generalTab;
    private readonly Grid musicTab;
    private readonly Grid moviesTab;
    private readonly Grid tvShowsTab;
    private readonly Grid photosTab;

    private readonly Grid generalEmpty;
    private readonly Grid musicEmpty;
    private readonly Grid moviesEmpty;
    private readonly Grid tvShowsEmpty;
    private readonly Grid photosEmpty;

    public AppleDeviceDetailsPage(AppleDeviceDetailsViewModel viewModel)
    {
        this.viewModel = viewModel;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;

        var root = new Grid { Margin = new Thickness(-56, -56, -56, 0) };

        loadingRing = new ProgressRing
        {
            Width = 48,
            Height = 48,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsActive = true,
        };
        root.Children.Add(loadingRing);

        pageScroll = new ScrollViewer { Visibility = Visibility.Collapsed };
        var pageStack = new StackPanel { Spacing = 16 };

        // Hero header matching AlbumDetailsPage
        var hero = new Grid { MinHeight = 240 };
        var heroGrid = new Grid
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(56, 0, 56, 0),
            ColumnSpacing = 24,
        };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        heroImage = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        heroGlyph = new FontIcon { FontSize = 64, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var artFrame = new Border
        {
            Width = 180,
            Height = 180,
            Padding = new Thickness(16),
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(8),
            Background = Application.Current.Resources["SolidBackgroundFillColorSecondaryBrush"] as Brush,
            BorderBrush = Application.Current.Resources["ControlStrokeColorSecondaryBrush"] as Brush,
            BorderThickness = new Thickness(1),
            Child = new Grid { Children = { heroGlyph, heroImage } },
        };
        Grid.SetColumn(artFrame, 0);
        heroGrid.Children.Add(artFrame);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 10 };
        titleText = new TextBlock
        {
            Style = Application.Current.Resources["TitleLargeTextBlockStyle"] as Style,
            TextWrapping = TextWrapping.NoWrap,
        };
        infoStack.Children.Add(new Viewbox { HorizontalAlignment = HorizontalAlignment.Left, StretchDirection = StretchDirection.DownOnly, Child = titleText });

        typeText = new TextBlock
        {
            Style = Application.Current.Resources["SubtitleTextBlockStyle"] as Style,
            Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        infoStack.Children.Add(typeText);

        if (viewModel.HasStorage)
        {
            var storagePanel = new StackPanel { Spacing = 4, MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left };
            storagePanel.Children.Add(new TextBlock
            {
                Text = viewModel.StorageText,
                Style = Application.Current.Resources["BodyTextBlockStyle"] as Style,
                Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
            });
            storagePanel.Children.Add(new ProgressBar { Height = 4, Minimum = 0, Maximum = 100, Value = viewModel.StorageUsedPercent });
            infoStack.Children.Add(storagePanel);
        }

        playBtn = CreateActionButton("\uE768", ResourceStrings.Get("AppleDevice_Play"), viewModel.PlayAllMusicCommand, accent: true);
        shuffleBtn = CreateActionButton("\uE8B1", ResourceStrings.Get("AppleDevice_Shuffle"), viewModel.ShuffleMusicCommand, accent: false);
        var explorerBtn = CreateActionButton("\uE8E5", ResourceStrings.Get("Devices_OpenInExplorer"), viewModel.OpenInExplorerCommand, accent: false);
        var ejectBtn = CreateActionButton("\uF847", ResourceStrings.Get("Devices_Eject"), viewModel.EjectCommand, accent: false);

        var actionsBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { playBtn, shuffleBtn, explorerBtn, ejectBtn },
        };
        infoStack.Children.Add(actionsBar);
        Grid.SetColumn(infoStack, 1);
        heroGrid.Children.Add(infoStack);
        hero.Children.Add(heroGrid);
        pageStack.Children.Add(hero);

        // Content & Segmented tabs
        var bodyStack = new StackPanel { Margin = new Thickness(56, 16, 56, 24), Spacing = 16 };
        categorySwitch = new Segmented { SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Left };
        categorySwitch.Items.Add(new SegmentedItem { Content = ResourceStrings.Get("AppleDevice_Tab_General"), Tag = "General" });
        categorySwitch.Items.Add(new SegmentedItem { Content = ResourceStrings.Get("AppleDevice_Tab_Music"), Tag = "Music" });
        categorySwitch.Items.Add(new SegmentedItem { Content = ResourceStrings.Get("AppleDevice_Tab_Movies"), Tag = "Movies" });
        categorySwitch.Items.Add(new SegmentedItem { Content = ResourceStrings.Get("AppleDevice_Tab_TvShows"), Tag = "TvShows" });
        categorySwitch.Items.Add(new SegmentedItem { Content = ResourceStrings.Get("AppleDevice_Tab_Photos"), Tag = "Photos" });
        categorySwitch.SelectionChanged += (_, _) => UpdateTabVisibility();
        bodyStack.Children.Add(categorySwitch);

        (generalTab, generalEmpty) = BuildListTab(viewModel.DetailItems, CreateDetailRowTemplate(), "\uE946", ResourceStrings.Get("AppleDevice_Empty_Details_Title"), ResourceStrings.Get("AppleDevice_Empty_Details_Message"), null);
        (musicTab, musicEmpty) = BuildListTab(viewModel.MusicItems, CreateMediaRowTemplate(), "\uEC4F", ResourceStrings.Get("AppleDevice_Empty_Music_Title"), ResourceStrings.Get("AppleDevice_Empty_Music_Message"), OnMediaItemClick);
        (moviesTab, moviesEmpty) = BuildListTab(viewModel.MovieItems, CreateMediaRowTemplate(), "\uE8B2", ResourceStrings.Get("AppleDevice_Empty_Movies_Title"), ResourceStrings.Get("AppleDevice_Empty_Movies_Message"), OnMediaItemClick);
        (tvShowsTab, tvShowsEmpty) = BuildListTab(viewModel.TvShowItems, CreateMediaRowTemplate(), "\uE7F4", ResourceStrings.Get("AppleDevice_Empty_TvShows_Title"), ResourceStrings.Get("AppleDevice_Empty_TvShows_Message"), OnMediaItemClick);
        (photosTab, photosEmpty) = BuildPhotosTab();

        bodyStack.Children.Add(generalTab);
        bodyStack.Children.Add(musicTab);
        bodyStack.Children.Add(moviesTab);
        bodyStack.Children.Add(tvShowsTab);
        bodyStack.Children.Add(photosTab);

        pageStack.Children.Add(bodyStack);
        pageScroll.Content = pageStack;
        root.Children.Add(pageScroll);
        Content = root;

        viewModel.StateChanged += (_, _) => SyncState();
        Loaded += (_, _) => _ = viewModel.LoadAsync();
        Unloaded += (_, _) => viewModel.Dispose();
    }

    private void SyncState()
    {
        loadingRing.IsActive = viewModel.IsLoading;
        loadingRing.Visibility = viewModel.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        pageScroll.Visibility = viewModel.IsLoading ? Visibility.Collapsed : Visibility.Visible;

        titleText.Text = viewModel.DeviceName;
        typeText.Text = viewModel.DeviceType;
        heroImage.Source = viewModel.DeviceIconBitmap;
        heroImage.Visibility = viewModel.DeviceIconBitmap is not null ? Visibility.Visible : Visibility.Collapsed;
        heroGlyph.Glyph = viewModel.FallbackGlyph;
        heroGlyph.Visibility = viewModel.DeviceIconBitmap is null ? Visibility.Visible : Visibility.Collapsed;

        playBtn.IsEnabled = viewModel.HasMusic;
        shuffleBtn.IsEnabled = viewModel.HasMusic;

        generalEmpty.Visibility = viewModel.DetailItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        musicEmpty.Visibility = viewModel.MusicItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        moviesEmpty.Visibility = viewModel.MovieItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        tvShowsEmpty.Visibility = viewModel.TvShowItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        photosEmpty.Visibility = viewModel.PhotoItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateTabVisibility();
    }

    private void UpdateTabVisibility()
    {
        var idx = categorySwitch.SelectedIndex;
        generalTab.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        musicTab.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        moviesTab.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        tvShowsTab.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
        photosTab.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMediaItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AppleDeviceMediaItem item)
            viewModel.OpenMediaItemCommand.Execute(item);
    }

    private (Grid Tab, Grid Empty) BuildListTab(object itemsSource, DataTemplate template, string emptyGlyph, string emptyTitle, string emptyMsg, ItemClickEventHandler? onClick)
    {
        var empty = BuildEmptyState(emptyGlyph, emptyTitle, emptyMsg);
        var list = new ListView
        {
            ItemsSource = itemsSource,
            ItemTemplate = template,
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = onClick is not null,
        };
        if (Application.Current.Resources.TryGetValue("MediaListViewStyle", out var styleObj) && styleObj is Style style)
            list.Style = style;
        list.ContainerContentChanging += OnAlternatingListContainerContentChanging;
        if (onClick is not null)
            list.ItemClick += onClick;

        return (new Grid { Visibility = Visibility.Collapsed, Children = { empty, list } }, empty);
    }

    private static void OnAlternatingListContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.ItemContainer is not ListViewItem item) return;
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        item.CornerRadius = new CornerRadius(4);
        if (args.ItemIndex % 2 == 0)
        {
            item.Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush;
            item.BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush;
            item.BorderThickness = new Thickness(1);
        }
        else
        {
            item.Background = null;
            item.BorderBrush = null;
            item.BorderThickness = new Thickness(0);
        }
    }

    private (Grid Tab, Grid Empty) BuildPhotosTab()
    {
        var empty = BuildEmptyState("\uEB9F", ResourceStrings.Get("AppleDevice_Empty_Photos_Title"), ResourceStrings.Get("AppleDevice_Empty_Photos_Message"));
        var grid = new GridView
        {
            ItemsSource = viewModel.PhotoItems,
            ItemTemplate = CreatePhotoCardTemplate(),
            IsItemClickEnabled = true,
            SelectionMode = ListViewSelectionMode.None,
        };
        if (Application.Current.Resources.TryGetValue("GridViewItemMediaCardStyle", out var styleObj) && styleObj is Style style)
            grid.ItemContainerStyle = style;
        grid.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is AppleDevicePhotoItem photo)
                viewModel.OpenPhotoCommand.Execute(photo);
        };

        return (new Grid { Visibility = Visibility.Collapsed, Children = { empty, grid } }, empty);
    }

    private static Button CreateActionButton(string glyph, string label, System.Windows.Input.ICommand command, bool accent)
    {
        var btn = new Button
        {
            Command = command,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new FontIcon { Glyph = glyph, FontSize = 16 },
                    new TextBlock { Text = label },
                },
            },
        };
        if (accent && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var styleObj) && styleObj is Style style)
            btn.Style = style;
        return btn;
    }

    private static Grid BuildEmptyState(string glyph, string title, string message) => new()
    {
        MinHeight = 240,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new StackPanel
            {
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new FontIcon { Glyph = glyph, FontSize = 64, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = title, Style = Application.Current.Resources["SubtitleTextBlockStyle"] as Style, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = message, Style = Application.Current.Resources["BodyTextBlockStyle"] as Style, Opacity = 0.7, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 },
                },
            },
        },
    };

    private static DataTemplate CreateDetailRowTemplate() => (DataTemplate)XamlReader.Load("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Padding="12,10" ColumnSpacing="16" Background="Transparent">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="180" />
                    <ColumnDefinition Width="*" />
                </Grid.ColumnDefinitions>
                <TextBlock Text="{Binding Label}" Style="{ThemeResource BodyTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center" />
                <TextBlock Grid.Column="1" Text="{Binding Value}" Style="{ThemeResource BodyStrongTextBlockStyle}" IsTextSelectionEnabled="True" TextWrapping="Wrap" VerticalAlignment="Center" />
            </Grid>
        </DataTemplate>
        """);

    private static DataTemplate CreateMediaRowTemplate() => (DataTemplate)XamlReader.Load("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Padding="12,10" ColumnSpacing="12" Background="Transparent">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*" />
                    <ColumnDefinition Width="Auto" />
                </Grid.ColumnDefinitions>
                <StackPanel VerticalAlignment="Center" Spacing="2">
                    <TextBlock Text="{Binding Title}" Style="{ThemeResource BodyStrongTextBlockStyle}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap" />
                    <TextBlock Text="{Binding Subtitle}" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap" />
                </StackPanel>
                <TextBlock Grid.Column="1" VerticalAlignment="Center" Text="{Binding DurationText}" Style="{ThemeResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorTertiaryBrush}" />
            </Grid>
        </DataTemplate>
        """);

    private static DataTemplate CreatePhotoCardTemplate() => (DataTemplate)XamlReader.Load("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Width="168" Padding="4" RowSpacing="6" Background="Transparent">
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition Height="Auto" />
                </Grid.RowDefinitions>
                <Border Width="160" Height="120" CornerRadius="6" BorderThickness="1"
                        BorderBrush="{ThemeResource ControlStrokeColorSecondaryBrush}"
                        Background="{ThemeResource SolidBackgroundFillColorSecondaryBrush}">
                    <Image Source="{Binding FilePath}" Stretch="UniformToFill" />
                </Border>
                <TextBlock Grid.Row="1" Text="{Binding Name}" Style="{ThemeResource CaptionTextBlockStyle}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap" HorizontalAlignment="Center" />
            </Grid>
        </DataTemplate>
        """);
}
