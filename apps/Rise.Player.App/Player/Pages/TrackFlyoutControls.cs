using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Stateless controls shared by the subtitle and audio sections of the flyout.
internal static class TrackFlyoutControls
{
    internal static string TrackId(PlaybackTrack track) => track.Id.ToString(CultureInfo.InvariantCulture);

    internal static ListViewItem Item(string label, string parameter) => new() { Content = label, Tag = parameter };

    // Single-select track list; the tag holds the mpv track id.
    internal static ListView TrackList(IEnumerable<ListViewItem> items, string? selectedTag, Action<string> onPick)
    {
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        foreach (var item in items) list.Items.Add(item);
        list.SelectedItem = list.Items.OfType<ListViewItem>().FirstOrDefault(i => (string)i.Tag == selectedTag);
        list.SelectionChanged += (_, args) =>
        {
            if (args.AddedItems.FirstOrDefault() is ListViewItem { Tag: string parameter }) onPick(parameter);
        };
        return list;
    }

    // Flyout row that opens a sub-page: no background, text on the left, chevron on the right.
    internal static Button SubMenuRow(string text, Action onClick)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            Children = { label, chevron }
        };
        Grid.SetColumn(chevron, 1);
        var row = new Button
        {
            Background = Transparent(),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 6, 12, 6),
            Content = grid
        };
        row.Click += (_, _) => onClick();
        return row;
    }

    // Borderless, transparent icon button used by sub-page headers and the timing nudge controls.
    internal static Button IconButton(string glyph, double size = 12) => new()
    {
        Content = new FontIcon { Glyph = glyph, FontSize = size },
        Background = Transparent(),
        BorderThickness = new Thickness(0)
    };

    // Back arrow and the heading for a sub-page; Back is the only action on the header.
    internal static Grid SecondaryPageHeader(string title, Action onBack)
    {
        var back = IconButton("\uE72B");
        back.Width = 32;
        back.Height = 32;
        back.Padding = new Thickness(0);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(back, Strings.Get("Menu_Back.Text"));
        ToolTipService.SetToolTip(back, Strings.Get("Menu_Back.Text"));
        back.Click += (_, _) => onBack();

        var heading = SectionHeading(title);
        heading.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            }
        };
        Grid.SetColumn(heading, 1);
        grid.Children.Add(back);
        grid.Children.Add(heading);
        return grid;
    }

    internal static TextBlock SectionHeading(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
    };

    private static SolidColorBrush Transparent() => new(Microsoft.UI.Colors.Transparent);
}
