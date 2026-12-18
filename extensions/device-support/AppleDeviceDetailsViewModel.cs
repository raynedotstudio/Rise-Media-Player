using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace Rise.DeviceSupport;

internal sealed record AppleDeviceDetailRow(string Label, string Value);

internal sealed partial class AppleDeviceDetailsViewModel : ObservableObject, IDisposable
{
    private readonly IMediaDeviceService service;
    private readonly DeviceHostBridge bridge;
    private readonly MediaDeviceItemViewModel device;
    private readonly DispatcherQueue? dispatcher;
    private CancellationTokenSource? loadCts;

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial string DeviceName { get; set; }

    [ObservableProperty]
    public partial string DeviceType { get; set; }

    [ObservableProperty]
    public partial BitmapImage? DeviceIconBitmap { get; set; }

    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    public AppleDeviceDetailsViewModel(IMediaDeviceService service, DeviceHostBridge bridge, MediaDeviceItemViewModel device)
    {
        this.service = service;
        this.bridge = bridge;
        this.device = device;
        dispatcher = DispatcherQueue.GetForCurrentThread();
        DeviceName = device.Name;
        DeviceType = FormatSubtitle(device.Hardware, device.Name, device.Model);
        var rel = AppleDeviceParser.ResolveIconRelativePath(
            device.Hardware ?? new AppleDeviceHardwareInfo(DeviceType, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
        DeviceIconBitmap = device.IconBitmap ?? (string.IsNullOrEmpty(rel) ? null : bridge.LoadIconBitmap(rel));
    }

    public string FallbackGlyph => DeviceType.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "\uE70A"
        : DeviceType.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || DeviceType.Contains("touch", StringComparison.OrdinalIgnoreCase) ? "\uE8EA"
        : "\uEC4F";

    public string StorageText => device.StorageText;
    public bool HasStorage => device.HasStorage;
    public double StorageUsedPercent => device.StorageUsedPercent;

    public ObservableCollection<AppleDeviceMediaItem> MusicItems { get; } = new();
    public ObservableCollection<AppleDeviceMediaItem> MovieItems { get; } = new();
    public ObservableCollection<AppleDeviceMediaItem> TvShowItems { get; } = new();
    public ObservableCollection<AppleDevicePhotoItem> PhotoItems { get; } = new();
    public ObservableCollection<AppleDeviceDetailRow> DetailItems { get; } = new();

    public bool HasMusic => MusicItems.Count > 0;

    public event EventHandler? StateChanged;
    public event EventHandler? Ejected;

    public async Task LoadAsync()
    {
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = new CancellationTokenSource();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(loadCts.Token, timeoutCts.Token);
        var token = linkedCts.Token;

        IsLoading = true;
        RaiseStateChanged();

        try
        {
            var snapshot = await AppleDeviceLibraryService.LoadAsync(device.Id, device.Name, device.Model, device.RootPath, device.Hardware, token);
            if (loadCts.Token.IsCancellationRequested) return;

            DeviceName = snapshot.DeviceName;
            DeviceType = FormatSubtitle(snapshot.Hardware, snapshot.DeviceName, device.Model);
            var rel = AppleDeviceParser.ResolveIconRelativePath(snapshot.Hardware);
            DeviceIconBitmap = string.IsNullOrEmpty(rel) ? null : bridge.LoadIconBitmap(rel);

            ReplaceItems(MusicItems, snapshot.Music);
            ReplaceItems(MovieItems, snapshot.Movies);
            ReplaceItems(TvShowItems, snapshot.TvShows);
            ReplaceItems(PhotoItems, snapshot.Photos);
            BuildDetailRows(snapshot);
        }
        catch (OperationCanceledException)
        {
            BuildDetailRows(new AppleDeviceLibrarySnapshot(
                DeviceName,
                device.Hardware ?? new AppleDeviceHardwareInfo(DeviceType, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty),
                Array.Empty<AppleDeviceMediaItem>(),
                Array.Empty<AppleDeviceMediaItem>(),
                Array.Empty<AppleDeviceMediaItem>(),
                Array.Empty<AppleDevicePhotoItem>()));
        }
        catch { }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(HasMusic));
            RaiseStateChanged();
        }
    }

    private void RaiseStateChanged()
    {
        if (dispatcher is null || dispatcher.HasThreadAccess)
            StateChanged?.Invoke(this, EventArgs.Empty);
        else
            dispatcher.TryEnqueue(() => StateChanged?.Invoke(this, EventArgs.Empty));
    }

    [RelayCommand]
    private async Task PlayAllMusicAsync()
    {
        var paths = MusicItems.Select(m => m.FilePath).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToArray();
        if (paths.Length > 0) await bridge.QueuePathsAsync(paths, 0);
    }

    [RelayCommand]
    private async Task ShuffleMusicAsync()
    {
        var paths = MusicItems.Select(m => m.FilePath).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToArray();
        if (paths.Length > 0) await bridge.ShufflePathsAsync(paths);
    }

    [RelayCommand]
    private async Task OpenMediaItemAsync(AppleDeviceMediaItem? item)
    {
        if (item is null) return;
        if (!string.IsNullOrWhiteSpace(item.FilePath))
        {
            if (item.Category == AppleDeviceMediaCategory.Music)
            {
                var paths = MusicItems.Select(m => m.FilePath).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToArray();
                var index = Array.IndexOf(paths, item.FilePath);
                if (index >= 0)
                {
                    await bridge.QueuePathsAsync(paths, index);
                    return;
                }
            }

            await bridge.OpenPathsAsync([item.FilePath]);
            return;
        }

        if (item.StorageFile is not null)
            await Windows.System.Launcher.LaunchFileAsync(item.StorageFile);
    }

    [RelayCommand]
    private static async Task OpenPhotoAsync(AppleDevicePhotoItem? photo)
    {
        if (photo is null) return;
        try
        {
            var file = photo.StorageFile ?? (photo.FilePath is not null ? await StorageFile.GetFileFromPathAsync(photo.FilePath) : null);
            if (file is not null)
                await Windows.System.Launcher.LaunchFileAsync(file);
        }
        catch { }
    }

    [RelayCommand]
    private Task OpenInExplorerAsync() => DevicesViewModel.OpenDeviceInExplorerAsync(device);

    [RelayCommand]
    private async Task EjectAsync()
    {
        if (await service.EjectDeviceAsync(device.Id, device.RootPath))
        {
            await bridge.ShowNoticeAsync(ResourceStrings.Get("Devices_SafeToDisconnect"), "\uF847");
            Ejected?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = null;
    }

    private void BuildDetailRows(AppleDeviceLibrarySnapshot snapshot)
    {
        DetailItems.Clear();
        var hw = snapshot.Hardware;
        AddDetail("AppleDevice_Detail_DeviceName", snapshot.DeviceName);
        AddDetail("AppleDevice_Detail_DeviceType", hw.DeviceType);
        AddDetail("AppleDevice_Detail_Generation", hw.Generation);
        AddDetail("AppleDevice_Detail_Color", hw.Color);
        AddDetail("AppleDevice_Detail_SoftwareVersion", hw.SoftwareVersion);
        AddDetail("AppleDevice_Detail_ModelNumber", hw.ModelNumber);
        AddDetail("AppleDevice_Detail_SerialNumber", hw.SerialNumber);
        AddDetail("AppleDevice_Detail_Storage", device.StorageText);
        AddDetail("AppleDevice_Detail_Location", device.RootPath);
    }

    private void AddDetail(string labelKey, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            DetailItems.Add(new AppleDeviceDetailRow(ResourceStrings.Get(labelKey), value));
    }

    private static string FormatSubtitle(AppleDeviceHardwareInfo? hw, string name, string model)
    {
        if (hw is null) return AppleDeviceParser.DetectDeviceType(name, model, null);
        return hw.Generation.StartsWith(hw.DeviceType, StringComparison.OrdinalIgnoreCase)
            ? hw.Generation
            : hw.DeviceType;
    }

    private static void ReplaceItems<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
            target.Add(item);
    }
}
