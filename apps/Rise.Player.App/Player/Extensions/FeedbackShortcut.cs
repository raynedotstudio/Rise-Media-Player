using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Rise.App.Player.Extensions;

// Win+Shift+F opens a new GitHub issue from any window.
internal static class FeedbackShortcut
{
    internal static bool TryHandle(KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.F || !IsDown(VirtualKey.Shift) || !(IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)))
            return false;

        _ = ExtensionRegistry.OpenLinkAsync(ExtensionRegistry.FeedbackUriRequest);
        args.Handled = true;
        return true;
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
