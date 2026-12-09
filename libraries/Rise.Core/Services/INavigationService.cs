using System;

namespace Screenbox.Core.Services;

public interface INavigationService
{
    event EventHandler? Navigated;

    /// <summary>
    /// Gets or sets the root frame used to host content pages.
    /// </summary>
    Microsoft.UI.Xaml.Controls.Frame? RootFrame { get; set; }

    void Navigate(Type vmType, object? parameter = null);
    void NavigateChild(Type parentVmType, Type targetVmType, object? parameter = null);
    void NavigateExisting(Type vmType, object? parameter = null);
    bool TryGetPageType(Type vmType, out Type pageType);
}
