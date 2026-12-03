using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Rise.Amm;

public sealed partial class ConvertWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const int BaseWidth = 420;
    private const int BaseHeight = 560;

    public ConvertViewModel ViewModel { get; }

    public ConvertWindow(
        string sourcePath,
        bool isVideo,
        Func<IntPtr, IMediaPropertyStorage> storageFactory,
        IMediaConverter converter)
    {
        InitializeComponent();
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ViewModel = new ConvertViewModel(sourcePath, isVideo, storageFactory(handle), converter);
        ViewModel.ConvertSucceeded += OnConvertSucceeded;
        ViewModel.ConvertFailed += OnConvertFailed;

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(ConvertTitleBar);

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

        Closed += OnClosed;
    }

    private void OnConvertSucceeded(object? sender, EventArgs e)
    {
        var storyboard = new Storyboard();
        var duration = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        AddAnimation(storyboard, CompletionPanel, "Opacity", 0, 1, duration, ease);
        AddAnimation(storyboard, CompletionTransform, "ScaleX", 0.94, 1.0, duration, ease);
        AddAnimation(storyboard, CompletionTransform, "ScaleY", 0.94, 1.0, duration, ease);
        AddAnimation(storyboard, CompletionTransform, "TranslateY", 14, 0, duration, ease);
        storyboard.Begin();
    }

    private static void AddAnimation(
        Storyboard storyboard,
        DependencyObject target,
        string propertyPath,
        double from,
        double to,
        TimeSpan duration,
        EasingFunctionBase easing)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = duration,
            EasingFunction = easing
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, propertyPath);
        storyboard.Children.Add(anim);
    }

    private void OnConvertFailed(object? sender, string error)
    {
        ErrorTip.Subtitle = error;
        ErrorTip.Target = RootGrid;
        ErrorTip.IsOpen = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsConverting)
        {
            ViewModel.CancelOrStop();
            return;
        }
        Close();
    }

    private void OnFinishClick(object sender, RoutedEventArgs e) => Close();

    private void OnClosed(object sender, WindowEventArgs e)
    {
        ViewModel.CancelOrStop();
        ViewModel.ConvertSucceeded -= OnConvertSucceeded;
        ViewModel.ConvertFailed -= OnConvertFailed;
    }
}
