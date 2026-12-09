using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Screenbox.Core.ViewModels;

/// <summary>
/// View model for the network drives page.
/// </summary>
public sealed partial class NetworkPageViewModel : ObservableRecipient
{
    [ObservableProperty] public partial string TitleText { get; set; }

    public NetworkPageViewModel()
    {
        TitleText = string.Empty;
        Breadcrumbs = new ObservableCollection<string>();
    }

    public ObservableCollection<string> Breadcrumbs { get; }

    public void OnNavigatedTo(object? parameter)
    {
        switch (parameter)
        {
            case NavigationMetadata { Parameter: IReadOnlyList<string> crumbs }:
                UpdateBreadcrumbs(crumbs);
                break;
            case IReadOnlyList<string> crumbs:
                UpdateBreadcrumbs(crumbs);
                break;
        }
    }

    private void UpdateBreadcrumbs(IReadOnlyList<string>? crumbs)
    {
        Breadcrumbs.Clear();
        if (crumbs == null) return;
        TitleText = crumbs.LastOrDefault() ?? string.Empty;
        foreach (string crumb in crumbs)
        {
            Breadcrumbs.Add(crumb);
        }
    }
}