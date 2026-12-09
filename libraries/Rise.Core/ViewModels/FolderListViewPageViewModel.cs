using Screenbox.Core.Factories;
using Screenbox.Core.Services;
using Screenbox.Core.Contexts;

namespace Screenbox.Core.ViewModels;

// To support navigation type matching
public sealed partial class FolderListViewPageViewModel : FolderViewPageViewModel
{
    private readonly INavigationService _navigationService;

    public FolderListViewPageViewModel(IFilesService filesService,
        INavigationService navigationService,
        LibrarySettingsContext librarySettings,
        StorageItemViewModelFactory storageVmFactory) :
        base(filesService, navigationService, librarySettings, storageVmFactory)
    {
        _navigationService = navigationService;
    }

    protected override void Navigate(object? parameter = null)
    {
        _navigationService.NavigateExisting(typeof(FolderListViewPageViewModel),
            new NavigationMetadata(NavData?.RootViewModelType ?? typeof(FolderListViewPageViewModel), parameter));
    }
}
