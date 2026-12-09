using Microsoft.UI.Xaml;

namespace Screenbox.Core.Helpers;

/// <summary>
/// Provides access to the app's main window for services that need a window identity
/// (for example, Windows App SDK pickers).
/// </summary>
public static class WindowProvider
{
    public static Window? MainWindow { get; set; }
}
