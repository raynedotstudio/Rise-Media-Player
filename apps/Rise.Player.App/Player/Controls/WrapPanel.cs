using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;

namespace Rise.App.Player.Controls;

/// <summary>
/// A lightweight wrapping panel. Children flow left to right and wrap onto new rows when the
/// available width is exhausted, so toolbars and setting controls never clip on narrow windows.
/// </summary>
public sealed class WrapPanel : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.Register(
        nameof(HorizontalSpacing), typeof(double), typeof(WrapPanel), new PropertyMetadata(0d, OnLayoutPropertyChanged));

    public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.Register(
        nameof(VerticalSpacing), typeof(double), typeof(WrapPanel), new PropertyMetadata(0d, OnLayoutPropertyChanged));

    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((WrapPanel)sender).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxWidth = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width);
        double lineWidth = 0;
        double lineHeight = 0;
        double widestLine = 0;
        double totalHeight = 0;
        var hasChild = false;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new Size(maxWidth, double.PositiveInfinity));
            var size = child.DesiredSize;
            var gap = hasChild ? HorizontalSpacing : 0;
            if (lineWidth > 0 && lineWidth + gap + size.Width > maxWidth + 0.01)
            {
                widestLine = Math.Max(widestLine, lineWidth);
                totalHeight += lineHeight + VerticalSpacing;
                lineWidth = 0;
                lineHeight = 0;
                gap = 0;
            }
            if (lineWidth > 0) lineWidth += gap;
            lineWidth += size.Width;
            lineHeight = Math.Max(lineHeight, size.Height);
            hasChild = true;
        }

        widestLine = Math.Max(widestLine, lineWidth);
        totalHeight += lineHeight;
        return new Size(widestLine, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var maxWidth = Math.Max(0, finalSize.Width);
        double x = 0;
        double y = 0;
        double lineHeight = 0;
        var hasChild = false;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            var gap = hasChild ? HorizontalSpacing : 0;
            if (x > 0 && x + gap + size.Width > maxWidth + 0.01)
            {
                y += lineHeight + VerticalSpacing;
                x = 0;
                lineHeight = 0;
                gap = 0;
            }
            if (x > 0) x += gap;
            child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width;
            lineHeight = Math.Max(lineHeight, size.Height);
            hasChild = true;
        }
        return finalSize;
    }
}
