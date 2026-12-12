using Microsoft.UI.Xaml;

namespace Rise.App.Player;

internal static class VisibilityExtensions
{
    internal static Visibility ToVisibility(this bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
