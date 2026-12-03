using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace RiseMS.Equaliser;

// One row in the Apps tab. Holds the meter capture for a single app while the user has it switched on,
// and the app's own volume and mute from the Windows audio session.
public sealed class AppAudioRow : INotifyPropertyChanged, IDisposable
{
    private readonly double[] levels = new double[9];
    private ProcessLoopbackCapture? capture;
    private double level;
    private double volume = 1.0;
    private bool isMuted;
    private string statusText = string.Empty;
    private string selectedOutputDevice = "Default";

    public AppAudioRow(int processId, string displayName)
    {
        ProcessId = processId;
        DisplayName = displayName;
        Icon = AppIconProvider.Load(processId);
        SetCapturing(true);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Output devices offered in the row's dropdown, with the default device first.
    public IReadOnlyList<string> OutputDevices { get; } = BuildOutputDeviceNames();

    // Speaker glyph that reflects the app's mute state.
    public string MuteGlyph => isMuted ? "\uE74F" : "\uE767";

    public string SelectedOutputDevice
    {
        get => selectedOutputDevice;
        set
        {
            if (selectedOutputDevice == value) return;
            selectedOutputDevice = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOutputDevice)));
        }
    }

    public int ProcessId { get; }

    public string DisplayName { get; }

    // The app's executable icon, or null when the process can't be read.
    public Microsoft.UI.Xaml.Media.ImageSource? Icon { get; }

    // Meter state comes straight from the capture, so the switch always shows what is actually running.
    public bool IsCapturing
    {
        get => capture != null;
        set => SetCapturing(value);
    }

    // Capture stage or failure reason, shown under the app name.
    public string StatusText
    {
        get => statusText;
        private set
        {
            if (statusText == value) return;
            statusText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        }
    }

    // Overall level for this app, 0 to 100, used by the ProgressBar.
    public double Level
    {
        get => level;
        private set
        {
            if (Math.Abs(level - value) < 0.5) return;
            level = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Level)));
        }
    }

    // The app's own volume, 0 to 100.
    public double Volume
    {
        get => volume * 100.0;
        set
        {
            var next = Math.Clamp(value / 100.0, 0.0, 1.0);
            if (Math.Abs(volume - next) < 0.005) return;
            volume = next;
            AudioSessionScanner.SetProcessVolume(ProcessId, (float)volume);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Volume)));
        }
    }

    // The app's own mute state, applied to its Windows audio session.
    public bool IsMuted
    {
        get => isMuted;
        set
        {
            if (isMuted == value) return;
            isMuted = value;
            AudioSessionScanner.SetProcessMute(ProcessId, isMuted);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMuted)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MuteGlyph)));
        }
    }

    private static List<string> BuildOutputDeviceNames()
    {
        var names = new List<string> { "Default" };
        foreach (var device in OutputDeviceList.GetRenderDevices())
            if (!string.IsNullOrEmpty(device.Name) && !names.Contains(device.Name))
                names.Add(device.Name);
        return names;
    }

    private void SetCapturing(bool on)
    {
        if (on)
        {
            if (capture != null) return;
            try
            {
                capture = new ProcessLoopbackCapture(ProcessId);
                capture.Start();
            }
            catch
            {
                capture?.Dispose();
                capture = null;
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCapturing)));
        }
        else
        {
            StopCapture();
        }
    }

    private void StopCapture()
    {
        capture?.Dispose();
        capture = null;
        Level = 0;
        StatusText = string.Empty;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCapturing)));
    }

    public void Refresh()
    {
        if (capture == null)
        {
            Level = 0;
            return;
        }

        StatusText = capture.Status;
        capture.CopyLevels(levels);
        var max = 0.0;
        foreach (var v in levels)
            if (v > max) max = v;
        Level = max * 100.0;
    }

    public void Dispose()
    {
        StopCapture();
    }
}
