using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Rise.App.Player;

public sealed partial class HomePage : UserControl
{
    private int currentColumns = -1;

    public PlayerViewModel ViewModel { get; }

    public event EventHandler? SettingsRequested;

    public HomePage(PlayerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += (_, _) => UpdateResponsiveLayout(ActualWidth);
        SizeChanged += (_, e) => UpdateResponsiveLayout(e.NewSize.Width);
        CardsGrid.SizeChanged += (_, _) => UpdateRecentLayout();
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.RefreshRecentlyPlayed();
    }

    // Recent tiles use the card column count and gap, so each row fills the open-media width.
    private void UpdateRecentLayout()
    {
        if (CardsGrid.ActualWidth <= 0 || currentColumns <= 0) return;
        if (RecentList.Layout is not UniformGridLayout layout) return;

        var gap = currentColumns == 1 ? 0 : 6;
        var column = (CardsGrid.ActualWidth - gap * (currentColumns - 1)) / currentColumns;
        layout.MinItemWidth = column;
        layout.MinColumnSpacing = gap;
        RecentList.InvalidateMeasure();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.HasAudioCd) or nameof(PlayerViewModel.HasDvd))
            UpdateResponsiveLayout(ActualWidth, forceReflow: true);
    }

    private void UpdateResponsiveLayout(double width, bool forceReflow = false)
    {
        if (width <= 0) return;

        var compact = width < 540;
        LayoutRoot.Padding = compact ? new Thickness(16, 16, 16, 20) : new Thickness(28, 24, 28, 28);

        var columns = width >= 760 ? 3 : width >= 540 ? 2 : 1;
        if (columns != currentColumns)
        {
            currentColumns = columns;
            CardsGrid.ColumnDefinitions.Clear();
            for (var i = 0; i < columns; i++)
                CardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            CardsGrid.ColumnSpacing = columns == 1 ? 0 : 6;
            forceReflow = true;
        }

        UpdateRecentLayout();
        if (!forceReflow) return;

        var cards = new[] { FilesCard, FolderCard, UrlCard, AudioCdCard, DvdCard };
        var visible = cards.Where(c => c.Visibility == Visibility.Visible).ToList();
        var rows = (visible.Count + columns - 1) / columns;

        CardsGrid.RowDefinitions.Clear();
        for (var i = 0; i < rows; i++)
            CardsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        CardsGrid.RowSpacing = rows <= 1 ? 0 : 6;

        for (var i = 0; i < visible.Count; i++)
        {
            var card = visible[i];
            Grid.SetRow(card, i / columns);
            Grid.SetColumn(card, i % columns);
        }

        EqualiseCardHeights(visible);
    }

    // Cards wrap their descriptions differently, so size every card in a row to the tallest one.
    private void EqualiseCardHeights(IReadOnlyList<SettingsCard> cards)
    {
        foreach (var card in cards)
            card.ClearValue(FrameworkElement.HeightProperty);

        DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var row in cards.GroupBy(c => Grid.GetRow(c)))
            {
                var height = row.Max(c => c.ActualHeight);
                foreach (var card in row)
                    card.Height = height;
            }
        });
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
        => SettingsRequested?.Invoke(this, EventArgs.Empty);

    public event EventHandler<string>? PropertiesRequested;

    private void OnRecentElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is Button button && sender.ItemsSourceView.GetAt(args.Index) is RecentlyPlayedItem item)
            button.Tag = item;
    }

    // The flyout belongs to the tile it opened from, so its target identifies the item.
    private RecentlyPlayedItem? contextItem;

    private void OnRecentFlyoutOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout flyout) return;

        contextItem = (flyout.Target as Button)?.Tag as RecentlyPlayedItem;
        foreach (var entry in flyout.Items)
            if (entry is MenuFlyoutItem { Text: "Properties" } props)
                props.Visibility = ViewModel.AmmExtensionLoaded ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRecentPlayClick(object sender, RoutedEventArgs e)
    {
        if (contextItem != null)
            await ViewModel.OpenRecentAsync(contextItem);
    }

    private void OnRecentPropertiesClick(object sender, RoutedEventArgs e)
    {
        if (contextItem != null)
            PropertiesRequested?.Invoke(this, contextItem.Path);
    }

    private async void OnRecentTileClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: RecentlyPlayedItem item })
            await ViewModel.OpenRecentAsync(item);
    }

    private void OnRemoveRecentClick(object sender, RoutedEventArgs e)
    {
        if (contextItem != null)
            ViewModel.RemoveRecentlyPlayed(contextItem);
    }

    private void OnClearRecentClick(object sender, RoutedEventArgs e)
        => ViewModel.ClearRecentlyPlayed();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!ViewModel.CanOpenSource || !e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Play in Rise Media Player";
        e.DragUIOverride.IsCaptionVisible = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!ViewModel.CanOpenSource || !e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var files = new List<string>();
            foreach (var item in items.OfType<StorageFile>())
            {
                if (MediaFormats.IsSupported(item.Path))
                    files.Add(item.Path);
            }

            if (files.Count > 0)
                await ViewModel.OpenAsync(files);
        }
        catch { }
    }
}
