using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace Rise.App.Player;

internal static class FlyoutPlacement
{
    // Anchors a flyout to the bottom-right corner of the window content.
    public static void ShowAtBottomRight(FlyoutBase flyout, FrameworkElement anchor)
    {
        if (anchor.XamlRoot?.Content is not FrameworkElement root) return;
        flyout.ShowAt(root, new FlyoutShowOptions
        {
            Position = new Point(root.ActualWidth, root.ActualHeight),
            Placement = FlyoutPlacementMode.TopEdgeAlignedRight
        });
    }
}
