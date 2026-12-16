using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System;
using System.IO;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class AdvancedConsoleWindow : Window
{
    private const int BaseWidth = 480;
    private const int BaseHeight = 640;

    public AdvancedConsoleWindow(PlayerViewModel viewModel)
    {
        InitializeComponent();
        WindowBackdropService.Apply(this);
        ViewModel = viewModel;

        Title = Strings.Get("Advanced_Title.Text");
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ConsoleTitleBar.Window = this;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        var scale = WindowDpi.ResizeScaled(AppWindow, handle, BaseWidth, BaseHeight);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = WindowDpi.Scaled(360, scale);
            presenter.PreferredMinimumHeight = WindowDpi.Scaled(420, scale);
        }

        RootGrid.RequestedTheme = PlayerSettingsStore.Instance.LoadTheme();
    }

    public PlayerViewModel ViewModel { get; }
}
