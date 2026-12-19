using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.UI;

namespace Rise.DeviceSupport;

internal sealed record AppleDeviceDetailRow(
    string Label,
    string Value,
    double ProgressValue = 0,
    Visibility ProgressVisibility = Visibility.Collapsed);

internal sealed record AppleDeviceStorageSegment(
    string Label,
    string Tooltip,
    double Weight,
    Color FillColor,
    bool IsFree);

internal sealed partial class AppleDeviceDetailsViewModel : ObservableObject, IDisposable
{
    private readonly IMediaDeviceService service;
    private readonly DeviceHostBridge bridge;
    private readonly MediaDeviceItemViewModel device;
    private readonly DispatcherQueue? dispatcher;
    private CancellationTokenSource? loadCts;
    private CancellationTokenSource? firmwareCts;
    private AppleDeviceHardwareInfo? latestHardware;

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial string DeviceName { get; set; }

    [ObservableProperty]
    public partial string DeviceType { get; set; }

    [ObservableProperty]
    public partial BitmapImage? DeviceIconBitmap { get; set; }

    [ObservableProperty]
    public partial BitmapImage? WallpaperBitmap { get; set; }

    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    [ObservableProperty]
    public partial bool IsFirmwareBusy { get; set; }

    [ObservableProperty]
    public partial bool IsFirmwareProgressIndeterminate { get; set; } = true;

    [ObservableProperty]
    public partial double FirmwareProgressPercent { get; set; }

    [ObservableProperty]
    public partial string FirmwareStatusText { get; set; } = string.Empty;

    public AppleDeviceDetailsViewModel(IMediaDeviceService service, DeviceHostBridge bridge, MediaDeviceItemViewModel device)
    {
        this.service = service;
        this.bridge = bridge;
        this.device = device;
        dispatcher = DispatcherQueue.GetForCurrentThread();
        DeviceName = device.Name;
        StorageText = device.StorageText;
        DeviceType = FormatSubtitle(device.Hardware, device.Name, device.Model);
        var rel = AppleDeviceParser.ResolveIconRelativePath(
            device.Hardware ?? new AppleDeviceHardwareInfo(DeviceType, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
        DeviceIconBitmap = device.IconBitmap ?? (string.IsNullOrEmpty(rel) ? null : bridge.LoadIconBitmap(rel));
        service.DeviceRemoved += OnServiceDeviceRemoved;
    }

    public string FallbackGlyph => DeviceType.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "\uE70A"
        : DeviceType.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || DeviceType.Contains("touch", StringComparison.OrdinalIgnoreCase) ? "\uE8EA"
        : "\uEC4F";

    public IReadOnlyList<AppleDeviceMediaItem> MusicItems { get; private set; } = Array.Empty<AppleDeviceMediaItem>();
    public IReadOnlyList<AppleDeviceMediaItem> MovieItems { get; private set; } = Array.Empty<AppleDeviceMediaItem>();
    public IReadOnlyList<AppleDeviceMediaItem> TvShowItems { get; private set; } = Array.Empty<AppleDeviceMediaItem>();
    public IReadOnlyList<AppleDevicePhotoItem> PhotoItems { get; private set; } = Array.Empty<AppleDevicePhotoItem>();
    public IReadOnlyList<AppleDeviceAppItem> AppItems { get; private set; } = Array.Empty<AppleDeviceAppItem>();
    public ObservableCollection<AppleDeviceDetailRow> DetailItems { get; } = new();
    public IReadOnlyList<AppleDeviceStorageSegment> StorageSegments { get; private set; } = Array.Empty<AppleDeviceStorageSegment>();
    public bool HasStorage => StorageSegments.Count > 0 || device.HasStorage;
    public string StorageText { get; private set; }
    public string BatteryText { get; private set; } = string.Empty;
    public string BatteryGlyph { get; private set; } = "\uEBB5";
    public bool HasBattery => BatteryText.Length > 0;

    public bool HasWallpaper => WallpaperBitmap is not null;
    public bool HasMusic => MusicItems.Count > 0;
    public bool IsIosDevice =>
        DeviceType.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
        DeviceType.Contains("iPad", StringComparison.OrdinalIgnoreCase) ||
        DeviceType.Contains("touch", StringComparison.OrdinalIgnoreCase) ||
        (ActiveHardware?.DeviceType is string dt && (
            dt.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
            dt.Contains("iPad", StringComparison.OrdinalIgnoreCase) ||
            dt.Contains("touch", StringComparison.OrdinalIgnoreCase)));
    public string CurrentSoftwareVersion => ActiveHardware?.SoftwareVersion ?? string.Empty;
    public string ProductType => ActiveHardware?.ModelNumber ?? string.Empty;

    public string RestoreButtonLabel
    {
        get
        {
            var dt = ActiveHardware?.DeviceType;
            if (string.IsNullOrWhiteSpace(dt))
                dt = DeviceType;
            var shortType = dt.StartsWith("iPod", StringComparison.OrdinalIgnoreCase) ? "iPod"
                : dt.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "iPad"
                : dt.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ? "iPhone"
                : "Device";
            return ResourceStrings.Format("AppleDevice_RestoreFormat", shortType);
        }
    }

    private AppleDeviceHardwareInfo? ActiveHardware => latestHardware ?? device.Hardware;

    public event EventHandler? StateChanged;
    public event EventHandler? Ejected;
    public event EventHandler? Disconnected;

    public async Task LoadAsync(bool forceRefresh = false)
    {
        if (service.GetDevice(device.Id) is null)
        {
            IsLoading = false;
            RaiseStateChanged();
            RaiseDisconnected();
            return;
        }

        if (!forceRefresh && service.TryGetCachedSnapshot(device.Id) is { } cached)
        {
            await ApplySnapshotAsync(cached);
            IsLoading = false;
            OnPropertyChanged(nameof(HasMusic));
            RaiseStateChanged();
            return;
        }

        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = new CancellationTokenSource();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(loadCts.Token, timeoutCts.Token);
        var token = linkedCts.Token;

        IsLoading = true;
        RaiseStateChanged();

        try
        {
            var snapshot = await AppleDeviceLibraryService.LoadAsync(device.Id, device.Name, device.Model, device.RootPath, device.Hardware, token);
            if (loadCts.Token.IsCancellationRequested) return;
            if (service.GetDevice(device.Id) is null)
            {
                RaiseDisconnected();
                return;
            }

            service.CacheSnapshot(device.Id, snapshot);
            await ApplySnapshotAsync(snapshot);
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

    private async Task ApplySnapshotAsync(AppleDeviceLibrarySnapshot snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.DeviceName))
            DeviceName = snapshot.DeviceName;
        latestHardware = snapshot.Hardware;
        DeviceType = FormatSubtitle(snapshot.Hardware, snapshot.DeviceName, device.Model);
        var rel = AppleDeviceParser.ResolveIconRelativePath(snapshot.Hardware);
        DeviceIconBitmap = string.IsNullOrEmpty(rel) ? null : bridge.LoadIconBitmap(rel);
        WallpaperBitmap = await DecodePngBitmapAsync(snapshot.WallpaperPng);

        MusicItems = snapshot.Music;
        MovieItems = snapshot.Movies;
        TvShowItems = snapshot.TvShows;
        PhotoItems = snapshot.Photos;
        AppItems = snapshot.Apps ?? Array.Empty<AppleDeviceAppItem>();
        StorageSegments = BuildStorageSegments(snapshot);
        if (snapshot.TotalBytesOverride is > 0 && snapshot.FreeBytesOverride is >= 0)
            StorageText = MediaDeviceClassifier.FormatStorageSummary((ulong)snapshot.TotalBytesOverride.Value, (ulong)snapshot.FreeBytesOverride.Value);
        UpdateBattery(snapshot.Battery);
        BuildDetailRows(snapshot);
    }

    private static async Task<BitmapImage?> DecodePngBitmapAsync(byte[]? pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0) return null;
        try
        {
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pngBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> RenameDeviceAsync(string newName)
    {
        var trimmed = newName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || string.Equals(trimmed, DeviceName, StringComparison.Ordinal))
            return false;

        var ok = await service.RenameDeviceAsync(device.Id, trimmed);
        if (ok)
        {
            DeviceName = trimmed;
            RaiseStateChanged();
            await bridge.ShowNoticeAsync(ResourceStrings.Format("AppleDevice_RenamedFormat", trimmed), "\uE8AC");
            return true;
        }

        await bridge.ShowNoticeAsync(ResourceStrings.Get("AppleDevice_RenameFailed"), "\uE783");
        return false;
    }

    private void OnServiceDeviceRemoved(object? sender, MediaDeviceInfo removed)
    {
        if (string.Equals(removed.Id, device.Id, StringComparison.OrdinalIgnoreCase))
            RaiseDisconnected();
    }

    private void RaiseDisconnected()
    {
        if (dispatcher is null || dispatcher.HasThreadAccess)
            Disconnected?.Invoke(this, EventArgs.Empty);
        else
            dispatcher.TryEnqueue(() => Disconnected?.Invoke(this, EventArgs.Empty));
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

    public async Task<AppleFirmwareUpdateInfo?> CheckForUpdatesAsync()
    {
        if (IsFirmwareBusy) return null;
        var ct = BeginFirmwareOperation("Checking for software updates...", indeterminate: true);
        try
        {
            return await AppleFirmwareService.CheckForUpdateAsync(ProductType, CurrentSoftwareVersion, ct);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            await bridge.ShowNoticeAsync($"Update check failed: {ex.Message}", "\uE783");
            return null;
        }
        finally
        {
            EndFirmwareOperation();
        }
    }

    public async Task DownloadAndUpdateAsync(AppleFirmwareUpdateInfo updateInfo)
    {
        if (IsFirmwareBusy) return;
        var ct = BeginFirmwareOperation($"Preparing download for {updateInfo.LatestVersion}...", indeterminate: false);
        try
        {
            var fileName = Path.GetFileName(new Uri(updateInfo.DownloadUrl).LocalPath);
            if (string.IsNullOrWhiteSpace(fileName))
                fileName = $"{ProductType}_{updateInfo.LatestVersion}_{updateInfo.BuildId}.ipsw";
            var destPath = Path.Combine(bridge.DataFolder, "firmware", fileName);

            var progress = CreateFirmwareProgress();
            await AppleFirmwareService.DownloadIpswAsync(updateInfo.DownloadUrl, destPath, progress, ct);
            await RunRestoreCoreAsync(destPath, eraseRestore: false, progress, ct);
        }
        catch (OperationCanceledException)
        {
            await bridge.ShowNoticeAsync("Firmware update cancelled.", "\uE711");
        }
        catch (Exception ex)
        {
            await bridge.ShowNoticeAsync($"Firmware update failed: {ex.Message}", "\uE783");
        }
        finally
        {
            EndFirmwareOperation();
        }
    }

    public async Task RunFirmwareAsync(string? ipswPath, bool eraseRestore)
    {
        if (IsFirmwareBusy) return;
        var label = eraseRestore ? "Restoring device..." : "Updating device...";
        var ct = BeginFirmwareOperation(label, indeterminate: true);
        try
        {
            await RunRestoreCoreAsync(ipswPath, eraseRestore, CreateFirmwareProgress(), ct);
        }
        catch (OperationCanceledException)
        {
            await bridge.ShowNoticeAsync(eraseRestore ? "Device restore cancelled." : "Device update cancelled.", "\uE711");
        }
        catch (Exception ex)
        {
            await bridge.ShowNoticeAsync(ex.Message, "\uE783");
        }
        finally
        {
            EndFirmwareOperation();
        }
    }

    [RelayCommand]
    private void CancelFirmwareOperation()
    {
        firmwareCts?.Cancel();
    }

    private async Task RunRestoreCoreAsync(string? ipswPath, bool eraseRestore, IProgress<AppleFirmwareProgress> progress, CancellationToken ct)
    {
        var (ok, message) = await AppleFirmwareService.RunRestoreAsync(ActiveHardware?.Udid, ipswPath, eraseRestore, progress, ct);
        await bridge.ShowNoticeAsync(message, ok ? "\uE73E" : "\uE783");
        if (ok) _ = LoadAsync();
    }

    private CancellationToken BeginFirmwareOperation(string status, bool indeterminate)
    {
        firmwareCts?.Cancel();
        firmwareCts?.Dispose();
        firmwareCts = new CancellationTokenSource();
        IsFirmwareBusy = true;
        IsFirmwareProgressIndeterminate = indeterminate;
        FirmwareProgressPercent = 0;
        FirmwareStatusText = status;
        RaiseStateChanged();
        return firmwareCts.Token;
    }

    private void EndFirmwareOperation()
    {
        IsFirmwareBusy = false;
        IsFirmwareProgressIndeterminate = true;
        FirmwareProgressPercent = 0;
        FirmwareStatusText = string.Empty;
        RaiseStateChanged();
    }

    private IProgress<AppleFirmwareProgress> CreateFirmwareProgress() =>
        new Progress<AppleFirmwareProgress>(p =>
        {
            if (p.Percent is double pct)
            {
                IsFirmwareProgressIndeterminate = false;
                FirmwareProgressPercent = pct;
            }
            else
            {
                IsFirmwareProgressIndeterminate = true;
            }
            FirmwareStatusText = p.Status;
            RaiseStateChanged();
        });

    public void Dispose()
    {
        service.DeviceRemoved -= OnServiceDeviceRemoved;
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = null;
        firmwareCts?.Cancel();
        firmwareCts?.Dispose();
        firmwareCts = null;
    }

    private void UpdateBattery(AppleIosBatteryInfo? battery)
    {
        if (battery is null)
        {
            BatteryText = string.Empty;
            return;
        }

        var state = battery.IsCharging ? "Charging"
            : battery.ExternalConnected ? "Plugged in"
            : string.Empty;
        BatteryText = string.IsNullOrEmpty(state) ? $"{battery.LevelPercent}%" : $"{battery.LevelPercent}% · {state}";
        BatteryGlyph = battery.IsCharging || battery.ExternalConnected ? "\uEBB5" : battery.LevelPercent switch
        {
            >= 90 => "\uEBA7",
            >= 70 => "\uEBA5",
            >= 50 => "\uEBA3",
            >= 30 => "\uEBA1",
            >= 10 => "\uEB9F",
            _ => "\uEB9D",
        };
    }

    private void BuildDetailRows(AppleDeviceLibrarySnapshot snapshot)
    {
        DetailItems.Clear();
        var hw = snapshot.Hardware;
        AddDetail("AppleDevice_Detail_SoftwareVersion", hw.SoftwareVersion);
        if (HasStorage)
        {
            var total = snapshot.TotalBytesOverride is > 0 ? (ulong)snapshot.TotalBytesOverride.Value : device.TotalBytes;
            var free = snapshot.FreeBytesOverride is >= 0 ? (ulong)snapshot.FreeBytesOverride.Value : device.FreeBytes;
            var pct = total is > 0 && free is not null && free <= total
                ? Math.Clamp(100.0 * (total.Value - free.Value) / total.Value, 0, 100)
                : device.StorageUsedPercent;
            DetailItems.Add(new AppleDeviceDetailRow(
                ResourceStrings.Get("AppleDevice_Detail_Storage"),
                StorageText,
                pct,
                Visibility.Visible));
        }
        AddDetail("AppleDevice_Detail_Battery", BatteryText);
        AddDetail("AppleDevice_Detail_Location", device.RootPath);
        AddDetail("AppleDevice_Detail_DeviceType", hw.DeviceType);
        AddDetail("AppleDevice_Detail_Generation", hw.Generation);
        AddDetail("AppleDevice_Detail_Color", hw.Color);
        AddDetail("AppleDevice_Detail_SerialNumber", hw.SerialNumber);
    }

    private void AddDetail(string labelKey, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            DetailItems.Add(new AppleDeviceDetailRow(ResourceStrings.Get(labelKey), value));
    }

    private IReadOnlyList<AppleDeviceStorageSegment> BuildStorageSegments(AppleDeviceLibrarySnapshot snapshot)
    {
        var total = snapshot.TotalBytesOverride is > 0
            ? snapshot.TotalBytesOverride.Value
            : device.TotalBytes is > 0 ? (long)Math.Min(device.TotalBytes.Value, long.MaxValue) : 0L;
        if (total <= 0)
            return Array.Empty<AppleDeviceStorageSegment>();

        var free = snapshot.FreeBytesOverride is >= 0
            ? Math.Clamp(snapshot.FreeBytesOverride.Value, 0, total)
            : device.FreeBytes is ulong fb ? Math.Clamp((long)Math.Min(fb, long.MaxValue), 0, total) : 0L;
        var used = Math.Max(0L, total - free);

        var audio = Math.Clamp(snapshot.AudioBytes, 0, used);
        var video = Math.Clamp(snapshot.VideoBytes, 0, Math.Max(0, used - audio));
        var photos = Math.Clamp(snapshot.PhotoBytes, 0, Math.Max(0, used - audio - video));
        var apps = Math.Clamp(snapshot.AppBytes, 0, Math.Max(0, used - audio - video - photos));
        var docs = Math.Clamp(snapshot.DocumentsBytes, 0, Math.Max(0, used - audio - video - photos - apps));
        var remaining = Math.Max(0L, used - audio - video - photos - apps - docs);
        var other = remaining;

        var list = new List<AppleDeviceStorageSegment>(7);
        AddSegment(list, "Audio", audio, total, Color.FromArgb(255, 244, 162, 126), isFree: false);
        AddSegment(list, "Video", video, total, Color.FromArgb(255, 167, 139, 250), isFree: false);
        AddSegment(list, "Photos", photos, total, Color.FromArgb(255, 96, 165, 250), isFree: false);
        AddSegment(list, "Apps", apps, total, Color.FromArgb(255, 251, 191, 36), isFree: false);
        AddSegment(list, "Documents & Data", docs, total, Color.FromArgb(255, 45, 212, 191), isFree: false);
        AddSegment(list, "Other", other, total, Color.FromArgb(255, 100, 116, 139), isFree: false);
        AddSegment(list, "Free", free, total, Colors.Transparent, isFree: true);
        return list;
    }

    private static void AddSegment(List<AppleDeviceStorageSegment> list, string label, long bytes, long total, Color color, bool isFree)
    {
        if (bytes <= 0 || total <= 0) return;
        var pct = bytes * 100.0 / total;
        var tooltip = $"{label}\n{FormatBytes(bytes)} ({pct:F0}%)";
        list.Add(new AppleDeviceStorageSegment(label, tooltip, Math.Max(0.1, pct), color, isFree));
    }

    private static string FormatBytes(long bytes)
    {
        const double kb = 1000.0;
        const double mb = kb * 1000.0;
        const double gb = mb * 1000.0;
        if (bytes >= gb) return $"{bytes / gb:F2} GB";
        if (bytes >= mb) return $"{bytes / mb:F1} MB";
        if (bytes >= kb) return $"{bytes / kb:F0} KB";
        return $"{bytes} B";
    }

    private static string FormatSubtitle(AppleDeviceHardwareInfo? hw, string name, string model)
    {
        if (hw is null) return AppleDeviceParser.DetectDeviceType(name, model, null);
        return hw.Generation.StartsWith(hw.DeviceType, StringComparison.OrdinalIgnoreCase)
            ? hw.Generation
            : hw.DeviceType;
    }
}
