using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Rise.Amm;

public sealed partial class PropertiesWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const int BaseWidth = 380;
    private const int BaseHeight = 560;

    public SongPropertiesViewModel ViewModel { get; }

    public PropertiesWindow(
        MediaTagData data,
        Func<IntPtr, IMediaPropertyStorage> storageFactory,
        Func<MediaTagUpdate, Task<(bool Success, string? Error)>> saveAsync)
    {
        InitializeComponent();
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ViewModel = new SongPropertiesViewModel(data, storageFactory(handle), saveAsync);
        ViewModel.SaveSucceeded += OnSaveSucceeded;
        ViewModel.SaveFailed += OnSaveFailed;

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(PropsTitleBar);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        var dpi = GetDpiForWindow(handle);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var width = (int)Math.Round(BaseWidth * scale);
        var height = (int)Math.Round(BaseHeight * scale);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = width;
            presenter.PreferredMinimumHeight = height;
        }

        LyricsNavItem.Visibility = ViewModel.SupportsEmbeddedLyrics ? Visibility.Visible : Visibility.Collapsed;
        PropsNav.SelectedItem = DetailsNavItem;
        Closed += OnClosed;
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is not NavigationViewItem item) return;
        var pageType = item.Tag?.ToString() switch
        {
            "Lyrics" => typeof(SongLyricsPage),
            "File" => typeof(SongFilePage),
            _ => typeof(SongDetailsPage)
        };
        PropsFrame.Navigate(pageType, ViewModel);
    }

    private void OnSaveSucceeded(object? sender, EventArgs e) => Close();

    private void OnSaveFailed(object? sender, string error)
    {
        ErrorTip.Subtitle = error;
        ErrorTip.Target = SaveButton;
        ErrorTip.IsOpen = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private void OnClosed(object sender, WindowEventArgs e)
    {
        ViewModel.SaveSucceeded -= OnSaveSucceeded;
        ViewModel.SaveFailed -= OnSaveFailed;
    }
}
