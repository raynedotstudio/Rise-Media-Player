using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.Amm;

public sealed partial class ConvertViewModel : ObservableObject
{
    private readonly IMediaPropertyStorage storage;
    private readonly IMediaConverter converter;
    private CancellationTokenSource? convertCts;
    private Stopwatch? convertStopwatch;

    public event EventHandler? ConvertSucceeded;
    public event EventHandler<string>? ConvertFailed;

    public ConvertViewModel(
        string sourcePath,
        bool isVideo,
        IMediaPropertyStorage storage,
        IMediaConverter converter)
    {
        this.storage = storage;
        this.converter = converter;
        SourcePath = sourcePath;
        SourceName = Path.GetFileName(sourcePath);
        IsVideo = isVideo;

        Profiles = isVideo
            ? new ConvertProfile[]
            {
                new("Video - H.264 + AAC (MP4)", ".mp4", "mp4", "libx264", "aac", true, false),
                new("Video - H.264 + MP3 (MP4)", ".mp4", "mp4", "libx264", "libmp3lame", true, false),
                new("Video - VP9 + Opus (WebM)", ".webm", "webm", "libvpx-vp9", "libopus", true, false),
                new("Video - H.264 + AAC (MKV)", ".mkv", "matroska", "libx264", "aac", true, false),
                new("Audio - MP3", ".mp3", "mp3", "", "libmp3lame", false, false),
                new("Audio - FLAC (Lossless)", ".flac", "flac", "", "flac", false, true)
            }
            : new ConvertProfile[]
            {
                new("Audio - MP3", ".mp3", "mp3", "", "libmp3lame", false, false),
                new("Audio - AAC (M4A)", ".m4a", "mp4", "", "aac", false, false),
                new("Audio - FLAC (Lossless)", ".flac", "flac", "", "flac", false, true),
                new("Audio - Ogg Vorbis", ".ogg", "ogg", "", "libvorbis", false, false),
                new("Audio - Opus", ".opus", "opus", "", "libopus", false, false),
                new("Audio - WAV (PCM)", ".wav", "wav", "", "pcm_s16le", false, true)
            };

        SelectedProfile = Profiles[0];
        UpdateDestinationForProfile();
    }

    public string SourcePath { get; }
    public string SourceName { get; }
    public bool IsVideo { get; }
    public string MediaTypeLabel => IsVideo ? "Video file" : "Audio file";
    public IReadOnlyList<ConvertProfile> Profiles { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDeinterlace))]
    [NotifyPropertyChangedFor(nameof(IsQualityEnabled))]
    [NotifyPropertyChangedFor(nameof(QualityLabel))]
    public partial ConvertProfile SelectedProfile { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityLabel))]
    public partial int Quality { get; set; } = 75;

    [ObservableProperty] public partial bool Deinterlace { get; set; }
    [ObservableProperty] public partial bool AppendConvertedSuffix { get; set; } = true;
    [ObservableProperty] public partial string DestinationPath { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    [NotifyPropertyChangedFor(nameof(CanEditOptions))]
    [NotifyPropertyChangedFor(nameof(IsSetup))]
    public partial bool IsConverting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup))]
    [NotifyPropertyChangedFor(nameof(IsNotCompleted))]
    public partial bool IsCompleted { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressPercentageText))]
    [NotifyPropertyChangedFor(nameof(EstimatedTimeRemainingText))]
    public partial double ProgressValue { get; set; }

    public bool IsSetup => !IsConverting && !IsCompleted;
    public bool IsNotCompleted => !IsCompleted;
    public bool ShowDeinterlace => IsVideo && SelectedProfile.IsVideoOutput;
    public bool IsQualityEnabled => !SelectedProfile.IsLossless && !IsConverting;
    public bool CanEditOptions => !IsConverting;
    public bool CanStart => !IsConverting && !string.IsNullOrWhiteSpace(DestinationPath);

    public string ProgressPercentageText => $"{Math.Round(ProgressValue):0}%";

    public string EstimatedTimeRemainingText
    {
        get
        {
            if (convertStopwatch == null || ProgressValue < 2.0 || convertStopwatch.Elapsed.TotalSeconds < 1.0)
                return "Estimating time remaining...";
            var remainingSeconds = convertStopwatch.Elapsed.TotalSeconds * (100.0 - ProgressValue) / ProgressValue;
            if (remainingSeconds < 1.0) return "Almost done...";
            var eta = TimeSpan.FromSeconds(Math.Ceiling(remainingSeconds));
            var formatted = eta.TotalHours >= 1 ? eta.ToString(@"h\:mm\:ss") : eta.ToString(@"m\:ss");
            return $"Estimated time remaining: {formatted}";
        }
    }

    public string QualityLabel
    {
        get
        {
            if (SelectedProfile.IsLossless) return "Lossless";
            var tier = Quality switch
            {
                >= 85 => "Very high",
                >= 65 => "High",
                >= 40 => "Medium",
                _ => "Compact"
            };
            return $"{Quality}% ({tier})";
        }
    }

    partial void OnSelectedProfileChanged(ConvertProfile value) => UpdateDestinationForProfile();
    partial void OnAppendConvertedSuffixChanged(bool value) => UpdateDestinationForProfile();
    partial void OnDestinationPathChanged(string value) => OnPropertyChanged(nameof(CanStart));

    private void UpdateDestinationForProfile()
    {
        var dir = Path.GetDirectoryName(SourcePath) ?? "";
        var baseName = Path.GetFileNameWithoutExtension(SourcePath);
        var suffix = AppendConvertedSuffix ? "-converted" : "";
        var candidate = Path.Combine(dir, $"{baseName}{suffix}{SelectedProfile.Extension}");
        if (string.Equals(candidate, SourcePath, StringComparison.OrdinalIgnoreCase))
            candidate = Path.Combine(dir, $"{baseName}-converted{SelectedProfile.Extension}");
        DestinationPath = candidate;
    }

    [RelayCommand]
    private async Task BrowseDestinationAsync()
    {
        var baseName = Path.GetFileNameWithoutExtension(DestinationPath);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = Path.GetFileNameWithoutExtension(SourcePath) + "-converted";
        var picked = await storage.PickSaveDestinationAsync(baseName, SelectedProfile.Extension, SelectedProfile.Name);
        if (!string.IsNullOrWhiteSpace(picked))
            DestinationPath = picked;
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (IsConverting || string.IsNullOrWhiteSpace(DestinationPath)) return;
        IsConverting = true;
        ProgressValue = 0;
        convertStopwatch = Stopwatch.StartNew();
        convertCts = new CancellationTokenSource();
        var progress = new Progress<double>(p => ProgressValue = Math.Clamp(p, 0, 100));

        try
        {
            var request = new MediaConvertRequest(
                SourcePath,
                DestinationPath,
                SelectedProfile,
                Quality,
                ShowDeinterlace && Deinterlace);
            await converter.ConvertAsync(request, progress, convertCts.Token);
            MediaTagService.CopyMetadata(SourcePath, DestinationPath);
            ProgressValue = 100;
            IsCompleted = true;
            ConvertSucceeded?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(DestinationPath)) File.Delete(DestinationPath); } catch { }
        }
        catch (Exception ex)
        {
            ConvertFailed?.Invoke(this, ex.Message);
        }
        finally
        {
            convertStopwatch?.Stop();
            convertStopwatch = null;
            convertCts.Dispose();
            convertCts = null;
            IsConverting = false;
        }
    }

    [RelayCommand]
    private void OpenConvertedFile()
    {
        if (File.Exists(DestinationPath))
            storage.OpenFile(DestinationPath);
    }

    [RelayCommand]
    private void OpenConvertedLocation()
    {
        if (File.Exists(DestinationPath))
            storage.OpenFileLocation(DestinationPath);
    }

    public void CancelOrStop() => convertCts?.Cancel();
}
