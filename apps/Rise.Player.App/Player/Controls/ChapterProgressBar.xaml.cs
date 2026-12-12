using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player.Controls;

// One ProgressBar per chapter, separated by 1px StackPanel spacing, so the gaps read as chapter breaks.
// Positions are ratios (0..1) of the full duration, in ascending order.
public sealed partial class ChapterProgressBar : UserControl
{
    public static readonly DependencyProperty ChapterPositionsProperty = DependencyProperty.Register(
        nameof(ChapterPositions), typeof(double[]), typeof(ChapterProgressBar),
        new PropertyMetadata(Array.Empty<double>(), (d, _) => ((ChapterProgressBar)d).Rebuild()));

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(ChapterProgressBar),
        new PropertyMetadata(0d, (d, _) => ((ChapterProgressBar)d).UpdateProgress()));

    public ChapterProgressBar()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Rebuild();
    }

    public double[] ChapterPositions
    {
        get => (double[])GetValue(ChapterPositionsProperty);
        set => SetValue(ChapterPositionsProperty, value);
    }

    // Overall progress 0..1 across the whole duration.
    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    private readonly List<ProgressBar> segments = [];
    private double[] segmentStarts = [0];
    private double[] segmentEnds = [1];

    private void Rebuild()
    {
        var bounds = ChapterPositions.Where(r => r > 0 && r < 1).Distinct().OrderBy(r => r).ToArray();
        segmentStarts = new[] { 0d }.Concat(bounds).ToArray();
        segmentEnds = bounds.Concat(new[] { 1d }).ToArray();

        // Star-sized columns scale with the control, so the segments need no width tracking.
        SegmentsGrid.ColumnDefinitions.Clear();
        SegmentsGrid.Children.Clear();
        segments.Clear();
        for (var i = 0; i < segmentStarts.Length; i++)
        {
            var span = Math.Max(segmentEnds[i] - segmentStarts[i], 0.0001);
            SegmentsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(span, GridUnitType.Star) });

            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Height = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Value = 0,
            };
            Grid.SetColumn(bar, i);
            SegmentsGrid.Children.Add(bar);
            segments.Add(bar);
        }

        UpdateProgress();
    }

    // Fills each segment left to right as the overall progress passes it.
    private void UpdateProgress()
    {
        for (var i = 0; i < segments.Count; i++)
        {
            var span = segmentEnds[i] - segmentStarts[i];
            segments[i].Value = span <= 0 ? 0 : Math.Clamp((Progress - segmentStarts[i]) / span, 0, 1) * 100;
        }
    }
}
