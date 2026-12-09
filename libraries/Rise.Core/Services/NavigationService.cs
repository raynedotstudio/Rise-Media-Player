using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Screenbox.Core.Services;

/// <summary>
/// Implements <see cref="INavigationService"/> on top of a root <see cref="Frame"/>.
/// The root frame is supplied by the app host because WinUI 3 has no <c>Window.Current</c>.
/// </summary>
public sealed class NavigationService : INavigationService
{
    public event EventHandler? Navigated;

    public Frame? RootFrame { get; set; }

    private readonly Dictionary<Type, Type> _vmPageMapping;

    public NavigationService(params KeyValuePair<Type, Type>[] mapping)
    {
        _vmPageMapping = new Dictionary<Type, Type>(mapping);
    }

    public bool TryGetPageType(Type vmType, out Type pageType)
    {
        return _vmPageMapping.TryGetValue(vmType, out pageType!);
    }

    public void Navigate(Type vmType, object? parameter = null)
    {
        if (!_vmPageMapping.TryGetValue(vmType, out var pageType)) return;
        if (RootFrame?.Content is IContentFrame page)
        {
            page.NavigateContent(pageType, parameter);
            Navigated?.Invoke(this, EventArgs.Empty);
        }
    }

    public void NavigateChild(Type parentVmType, Type targetVmType, object? parameter = null)
    {
        if (!_vmPageMapping.TryGetValue(parentVmType, out var parentPageType)) return;
        if (!_vmPageMapping.TryGetValue(targetVmType, out var targetPageType)) return;

        IContentFrame? page = RootFrame?.Content as IContentFrame;
        while (page != null)
        {
            if (page.ContentSourcePageType == parentPageType && page.FrameContent is IContentFrame childPage)
            {
                childPage.NavigateContent(targetPageType, parameter);
                Navigated?.Invoke(this, EventArgs.Empty);
                return;
            }

            page = page.FrameContent as IContentFrame;
        }
    }

    public void NavigateExisting(Type vmType, object? parameter = null)
    {
        if (!_vmPageMapping.TryGetValue(vmType, out var pageType)) return;

        IContentFrame? page = RootFrame?.Content as IContentFrame;
        while (page != null)
        {
            if (page.ContentSourcePageType == pageType)
            {
                page.NavigateContent(pageType, parameter);
                Navigated?.Invoke(this, EventArgs.Empty);
                break;
            }

            page = page.FrameContent as IContentFrame;
        }
    }
}
