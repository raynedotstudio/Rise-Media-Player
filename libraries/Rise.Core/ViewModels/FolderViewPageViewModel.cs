using Screenbox.Core.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.UI.Dispatching;
using Screenbox.Core.Contexts;
using Screenbox.Core.Factories;
using Screenbox.Core.Messages;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public partial class FolderViewPageViewModel : ObservableRecipient,
    IRecipient<RefreshFolderMessage>
{
    public string TitleText => BreadcrumbLocations.LastOrDefault() is { } path
        ? Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar))
        : string.Empty;

    public ObservableCollection<StorageItemViewModel> Items { get; } = [];

    public string[] Breadcrumbs { get; private set; } = [];

    public string[] BreadcrumbLocations { get; private set; } = [];

    internal NavigationMetadata? NavData { get; private set; }

    [ObservableProperty] public partial StorageItemViewModel? ContextItem { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    [ObservableProperty] public partial bool IsLoading { get; set; }


    private readonly IFilesService _filesService;
    private readonly INavigationService _navigationService;
    private readonly LibrarySettingsContext _librarySettings;
    private readonly StorageItemViewModelFactory _storageVmFactory;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _loadingTimer;
    private bool _isActive;
    private object? _source;

    public FolderViewPageViewModel(IFilesService filesService, INavigationService navigationService,
        LibrarySettingsContext librarySettings, StorageItemViewModelFactory storageVmFactory)
    {
        _filesService = filesService;
        _storageVmFactory = storageVmFactory;
        _navigationService = navigationService;
        _librarySettings = librarySettings;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _loadingTimer = _dispatcherQueue.CreateTimer();

        Messenger.Register<RefreshFolderMessage>(this);
    }

    public void Receive(RefreshFolderMessage message)
    {
        if (!_isActive) return;
        _dispatcherQueue.TryEnqueue(RefreshFolderContent);
    }

    public async Task OnNavigatedTo(object? parameter)
    {
        _isActive = true;
        _source = parameter;
        NavData = parameter as NavigationMetadata;
        await FetchContentAsync(NavData?.Parameter ?? parameter);
    }

    public void OnBreadcrumbBarItemClicked(int index)
    {
        IReadOnlyList<string> crumbs = BreadcrumbLocations.Take(index + 1).ToArray();
        if (NavData != null)
        {
            if (index == 0)
            {
                _navigationService.Navigate(NavData.RootViewModelType);
            }
            else
            {
                _navigationService.Navigate(typeof(FolderViewPageViewModel),
                    new NavigationMetadata(NavData.RootViewModelType, crumbs));
            }
        }
        else
        {
            _navigationService.Navigate(typeof(FolderViewPageViewModel),
                new NavigationMetadata(typeof(FolderViewPageViewModel), crumbs));
        }
    }

    private async Task FetchContentAsync(object? parameter)
    {
        switch (parameter)
        {
            case IReadOnlyList<string> { Count: > 0 } breadcrumbs:
                BreadcrumbLocations = [.. breadcrumbs];
                Breadcrumbs = breadcrumbs.Select(GetFolderName).ToArray();
                await FetchFolderContentAsync(breadcrumbs.Last());
                break;
            case IReadOnlyList<string>:
                // Empty list - no network drives or folder specified
                IsEmpty = true;
                break;
            case "VideosLibrary":
                string? root = _librarySettings.VideoFolders.FirstOrDefault(Directory.Exists);
                if (root is null)
                {
                    IsEmpty = true;
                    return;
                }

                BreadcrumbLocations = [root];
                Breadcrumbs = [GetFolderName(root)];
                NavData = new NavigationMetadata(typeof(VideosPageViewModel), BreadcrumbLocations);
                await FetchFolderContentAsync(root);
                break;
        }
    }

    public void OnNavigatedFrom()
    {
        _isActive = false;
    }

    protected virtual void Navigate(object? parameter = null)
    {
        _navigationService.Navigate(typeof(FolderViewPageViewModel),
            new NavigationMetadata(NavData?.RootViewModelType ?? typeof(FolderViewPageViewModel), parameter));
    }

    [RelayCommand]
    private void Click(StorageItemViewModel? item)
    {
        if (item is null) return;

        if (item.IsFile)
        {
            if (item.Media?.Album is { } album)
            {
                _navigationService.Navigate(typeof(AlbumDetailsPageViewModel), album);
            }

            return;
        }

        string[] crumbs = BreadcrumbLocations.Append(item.Path).ToArray();
        Navigate(crumbs);
    }

    private async Task FetchFolderContentAsync(string folderPath)
    {
        Items.Clear();

        _loadingTimer.Debounce(() => IsLoading = true, TimeSpan.FromMilliseconds(800));

        IReadOnlyList<string> paths = _filesService.GetSupportedItems(folderPath);
        foreach (string path in paths)
        {
            if (!_isActive) break;
            StorageItemViewModel item = _storageVmFactory.GetInstance(path);
            Items.Add(item);
            if (!item.IsFile)
            {
                await item.UpdateCaptionAsync();
            }
        }

        _loadingTimer.Stop();
        IsLoading = false;
        IsEmpty = Items.Count == 0;
    }

    private async void RefreshFolderContent()
    {
        await FetchContentAsync(NavData?.Parameter ?? _source);
    }

    private static string GetFolderName(string path)
    {
        string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        return string.IsNullOrEmpty(name) ? path : name;
    }
}
