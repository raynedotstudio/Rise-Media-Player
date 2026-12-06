using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Rise.App.Player;

public sealed partial class SettingsWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const int BaseWidth = 840;
    private const int BaseHeight = 720;

    private readonly SettingsView settingsView;

    public SettingsWindow(Func<IntPtr, PlayerViewModel> createViewModel, Action<ElementTheme> onThemeChanged)
    {
        InitializeComponent();

        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var viewModel = createViewModel(handle);
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(SettingsTitleBar);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        var dpi = GetDpiForWindow(handle);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(
            (int)Math.Round(BaseWidth * scale),
            (int)Math.Round(BaseHeight * scale)));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(520 * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(480 * scale);
        }

        RootGrid.RequestedTheme = PlayerSettings.LoadTheme();
        settingsView = new SettingsView(viewModel, theme =>
        {
            RootGrid.RequestedTheme = theme;
            onThemeChanged(theme);
        });
        SettingsHost.Content = settingsView;
    }

    internal System.Threading.Tasks.Task RunSettingsSelfTestAsync(Action<string> log) =>
        settingsView.RunSettingsSelfTestAsync(log);
}
