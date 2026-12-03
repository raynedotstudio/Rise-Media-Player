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

    public HomePage(PlayerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += (_, _) => UpdateResponsiveLayout(ActualWidth);
        SizeChanged += (_, e) => UpdateResponsiveLayout(e.NewSize.Width);
        ViewModel.PropertyChanged += OnViewModelChanged;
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
            CardsGrid.ColumnSpacing = columns == 1 ? 0 : 12;
            forceReflow = true;
        }

        if (!forceReflow) return;

        var cards = new[] { FilesCard, FolderCard, UrlCard, AudioCdCard, DvdCard };
        var visible = cards.Where(c => c.Visibility == Visibility.Visible).ToList();
        var rows = (visible.Count + columns - 1) / columns;

        CardsGrid.RowDefinitions.Clear();
        for (var i = 0; i < rows; i++)
            CardsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        CardsGrid.RowSpacing = rows <= 1 ? 0 : 12;

        foreach (var card in cards)
        {
            if (card.Content is StackPanel panel)
                panel.Orientation = columns == 1 ? Orientation.Horizontal : Orientation.Vertical;
        }

        for (var i = 0; i < visible.Count; i++)
        {
            var card = visible[i];
            Grid.SetRow(card, i / columns);
            Grid.SetColumn(card, i % columns);
        }
    }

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
