using Microsoft.UI.Xaml;
using Rise.App.Player;
using Rise.App.Player.Services;
using System;
using System.Linq;

namespace Rise.App;

public partial class App : Application
{
    public App()
    {
        LocalSettingsStore.Register(new Rise.App.Services.JsonFileSettings());
        ExternalLauncher.Register(new Rise.App.Services.DesktopExternalLauncher());
        HoverAnimation.RegisterAnimationsEnabled(() => true);
        ShellIntegration.Register(new Rise.App.Services.DesktopShellIntegration());
        ShellPlatform.Register(
            filePicker: _ => new Rise.App.Services.DesktopFilePicker(() => Array.Empty<string>()),
            folderPicker: _ => new Rise.App.Services.DesktopFolderPicker(() => null),
            dispatcher: queue => new Rise.App.Services.DesktopUiDispatcher((Microsoft.UI.Dispatching.DispatcherQueue)queue),
            mediaControls: _ => new Rise.App.Services.DesktopMediaControls(),
            propertyStorage: _ => new Rise.App.Services.DesktopMediaPropertyStorage());
        PlatformServiceStore.Register(
            share: new Rise.App.Services.DesktopShareService(),
            clipboard: new Rise.App.Services.DesktopClipboardService(),
            cast: new Rise.App.Services.DesktopCastService());
        this.InitializeComponent();
    }

    internal static Window? MainWindow { get; private set; }

    internal static MpvPlaybackService? Playback { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var shell = new ShellWindow();
        MainWindow = shell;
        shell.Activate();

        var initialPath = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();
        if (initialPath is not null)
            _ = shell.ViewModel.OpenAsync(new[] { initialPath });
    }
}
