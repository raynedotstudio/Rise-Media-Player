using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player;

// Shared colour picker flyout; reports every change as a #RRGGBB hex string.
internal static class HexColourPicker
{
    internal static void Show(FrameworkElement anchor, string hex, Action<string> onChanged)
    {
        var picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
            Color = SubtitleStyling.ParseColour(hex),
        };
        picker.ColorChanged += (_, args) =>
            onChanged($"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}");
        new Flyout { Content = picker }.ShowAt(anchor);
    }
}
