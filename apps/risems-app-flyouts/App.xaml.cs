using Microsoft.UI.Xaml;

namespace RiseMS.Flyouts;

public sealed partial class App : Application
{
    private FlyoutHost? host;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // No main window: the host owns the flyout surface and the hotkey listener.
        host = new FlyoutHost();
    }
}
