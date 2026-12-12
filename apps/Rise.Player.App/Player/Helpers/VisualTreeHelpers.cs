using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Rise.App.Player.Helpers;

internal static class VisualTreeHelpers
{
    internal static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject =>
        FindDescendant<T>(root, _ => true);

    internal static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && predicate(typed)) return typed;
            if (FindDescendant(child, predicate) is { } nested) return nested;
        }
        return null;
    }
}
