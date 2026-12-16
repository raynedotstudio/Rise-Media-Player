using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using System;

namespace Rise.Amm;

internal static class UiHelpers
{
    public static T Theme<T>(string key) where T : class =>
        (T)Application.Current.Resources[key];

    public static Style CardStyle() => new(typeof(Border))
    {
        Setters =
        {
            new Setter(Border.BackgroundProperty, Theme<Brush>("CardBackgroundFillColorDefaultBrush")),
            new Setter(Border.BorderBrushProperty, Theme<Brush>("CardStrokeColorDefaultBrush")),
            new Setter(Border.BorderThicknessProperty, new Thickness(1)),
            new Setter(Border.CornerRadiusProperty, new CornerRadius(8)),
            new Setter(Border.PaddingProperty, new Thickness(16))
        }
    };

    public static Style InlineFlyoutButtonStyle() => new(typeof(Button))
    {
        Setters =
        {
            new Setter(Button.BackgroundProperty, new SolidColorBrush(Microsoft.UI.Colors.Transparent)),
            new Setter(Button.BorderThicknessProperty, new Thickness(0)),
            new Setter(Button.PaddingProperty, new Thickness(0)),
            new Setter(Button.ForegroundProperty, Theme<Brush>("AccentTextFillColorPrimaryBrush")),
            new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left),
            new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
            new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left)
        }
    };

    public static Style InlineLinkButtonStyle() => new(typeof(HyperlinkButton))
    {
        Setters =
        {
            new Setter(Control.PaddingProperty, new Thickness(0)),
            new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left),
            new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
            new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left)
        }
    };

    // Applies the player's window background now and keeps it in step with later changes.
    public static async void ApplyWindowBackdrop(Window window, AmmHostServices host)
    {
        window.SystemBackdrop = CreateBackdrop(await host.GetWindowBackdropAsync());
        host.WindowBackdropChanged += material =>
            window.DispatcherQueue.TryEnqueue(() => window.SystemBackdrop = CreateBackdrop(material));
    }

    private static SystemBackdrop CreateBackdrop(string material) => material switch
    {
        "Tabbed" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
        "Acrylic" => new DesktopAcrylicBackdrop(),
        _ => new MicaBackdrop { Kind = MicaKind.Base },
    };

    public static Binding Bind(object source, string path, BindingMode mode = BindingMode.OneWay) =>
        new()
        {
            Source = source,
            Path = new PropertyPath(path),
            Mode = mode,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        };

    public static Binding BindVisibility(object source, string path) =>
        new()
        {
            Source = source,
            Path = new PropertyPath(path),
            Mode = BindingMode.OneWay,
            Converter = BoolToVisibilityConverter.Instance
        };

    private sealed class BoolToVisibilityConverter : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public static readonly BoolToVisibilityConverter Instance = new();

        public object Convert(object value, Type targetType, object parameter, string language) =>
            value is true ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }
}
