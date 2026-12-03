using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RiseMS.Equaliser;

// Captures the audio of a single process (and its child processes) using the
// Windows process-loopback API (Windows 10 build 20348+). Works on x64 and ARM64
// and does not need Equalizer APO or any driver.
internal sealed class ProcessLoopbackCapture : IDisposable
{
    private const int FftSize = 2048;
    private static readonly int[] BandFrequencies = { 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    private const string VirtualDeviceProcessLoopback = "VAD\\Process_Loopback";
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid IidIActivateAudioInterfaceCompletionHandler = new("41D949AB-9862-444A-80F6-C261334DA5EB");
    private static readonly Guid IidIAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid SubFormatFloat = new("00000003-0000-0010-8000-00AA00389B71");

    private readonly object gate = new();
    private readonly double[] smoothedLevels = new double[9];
    private readonly float[] ring = new float[FftSize];
    private readonly double[] real = new double[FftSize];
    private readonly double[] imag = new double[FftSize];
    private readonly double[] window = new double[FftSize];
    private readonly int targetProcessId;
    private int ringPos;
    private int sampleRate = 48000;
    private volatile bool running;
    private int channels = 2;
    private Thread? thread;

    public ProcessLoopbackCapture(int processId)
    {
        targetProcessId = processId;
        for (var i = 0; i < FftSize; i++)
            window[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
    }

    public int ProcessId => targetProcessId;

    // Last capture stage reached or failure, shown on the row so a silent start failure can be seen.
    public string Status { get; private set; } = "Starting";

    public void Start()
    {
        if (running) return;
        running = true;
        thread = new Thread(CaptureLoop) { IsBackground = true, Name = $"EqualiserAppCapture-{targetProcessId}" };
        thread.Start();
    }

    public void CopyLevels(double[] destination)
    {
        lock (gate)
        {
            var count = Math.Min(destination.Length, smoothedLevels.Length);
            for (var i = 0; i < count; i++)
                destination[i] = smoothedLevels[i];
        }
    }

    public void Dispose()
    {
        running = false;
        try { thread?.Join(1000); } catch { }
        thread = null;
    }

    private void CaptureLoop()
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        IntPtr eventHandle = IntPtr.Zero;
        var mixFormatPtr = IntPtr.Zero;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;

        try
        {
            // The mix format comes from the default render endpoint. The process-loopback client does not support GetMixFormat.
            var hr = CoCreateInstance(ClsidMmDeviceEnumerator, IntPtr.Zero, 23, typeof(IMMDeviceEnumerator).GUID, out var enumObj);
            if (hr < 0 || enumObj is not IMMDeviceEnumerator mmEnum) return;
            enumerator = mmEnum;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) < 0 || device == null) { Status = "No default output device"; return; }
            var iidClient = IidIAudioClient;
            if (device.Activate(ref iidClient, 23, IntPtr.Zero, out var defClientObj) < 0 || defClientObj is not IAudioClient defClient) { Status = "Cannot open output device"; return; }
            try
            {
                if (defClient.GetMixFormat(out mixFormatPtr) < 0 || mixFormatPtr == IntPtr.Zero) { Status = "Cannot read output format"; return; }
            }
            finally
            {
                Marshal.ReleaseComObject(defClient);
            }

            var wf = Marshal.PtrToStructure<WaveFormatEx>(mixFormatPtr);
            sampleRate = Math.Max(8000, wf.nSamplesPerSec);
            channels = Math.Max(1, (int)wf.nChannels);
            var bits = wf.wBitsPerSample;
            var isFloat = wf.wFormatTag == 3;
            if (wf.wFormatTag == 0xFFFE && wf.cbSize >= 22)
            {
                var subFormat = Marshal.PtrToStructure<Guid>(IntPtr.Add(mixFormatPtr, 24));
                isFloat = subFormat == SubFormatFloat;
            }

            client = ActivateProcessLoopbackClient(targetProcessId);
            if (client == null) { Status = "Process loopback activation failed"; return; }

            const int AudclntStreamFlagsLoopback = 0x00020000;
            const int AudclntStreamFlagsEventCallback = 0x00040000;
            const int AudclntShareModeShared = 0;
            var initHr = client.Initialize(AudclntShareModeShared, AudclntStreamFlagsLoopback | AudclntStreamFlagsEventCallback,
                10_000_000, 0, mixFormatPtr, IntPtr.Zero);
            if (initHr < 0) { Status = $"Initialize failed 0x{initHr:X8}"; return; }

            eventHandle = CreateEventW(IntPtr.Zero, false, false, null);
            if (eventHandle == IntPtr.Zero) { Status = "No event handle"; return; }
            if (client.SetEventHandle(eventHandle) < 0) { Status = "SetEventHandle failed"; return; }

            var iidCapture = IidIAudioCaptureClient;
            if (client.GetService(ref iidCapture, out var capObj) < 0 || capObj is not IAudioCaptureClient cap) { Status = "GetService failed"; return; }
            capture = cap;

            var startHr = client.Start();
            if (startHr < 0) { Status = $"Start failed 0x{startHr:X8}"; return; }
            Status = "Capturing";

            while (running)
            {
                var gotAudio = false;
                if (WaitForSingleObject(eventHandle, 100) == 0)
                {
                    while (running && capture.GetNextPacketSize(out var packetFrames) >= 0 && packetFrames > 0)
                    {
                        if (capture.GetBuffer(out var dataPtr, out var numFrames, out var flags, out _, out _) < 0)
                            break;

                        try
                        {
                            var silent = (flags & 2) != 0;
                            if (silent || dataPtr == IntPtr.Zero)
                            {
                                for (uint f = 0; f < numFrames; f++)
                                {
                                    ring[ringPos] = 0f;
                                    ringPos = (ringPos + 1) & (FftSize - 1);
                                }
                            }
                            else if (isFloat && bits == 32)
                            {
                                gotAudio = true;
                                var stride = channels * 4;
                                var frameCount = (int)numFrames;
                                var samples = new float[frameCount * channels];
                                Marshal.Copy(dataPtr, samples, 0, frameCount * channels);
                                for (var f = 0; f < frameCount; f++)
                                {
                                    float sum = 0;
                                    for (var c = 0; c < channels; c++)
                                        sum += samples[f * channels + c];
                                    ring[ringPos] = sum / channels;
                                    ringPos = (ringPos + 1) & (FftSize - 1);
                                }
                            }
                            else if (bits == 16)
                            {
                                gotAudio = true;
                                var stride = channels * 2;
                                for (uint f = 0; f < numFrames; f++)
                                {
                                    float sum = 0;
                                    var framePtr = IntPtr.Add(dataPtr, (int)f * stride);
                                    for (var c = 0; c < channels; c++)
                                        sum += Marshal.ReadInt16(framePtr, c * 2) / 32768f;
                                    ring[ringPos] = sum / channels;
                                    ringPos = (ringPos + 1) & (FftSize - 1);
                                }
                            }
                        }
                        finally
                        {
                            capture.ReleaseBuffer(numFrames);
                        }
                    }
                }

                if (gotAudio) ComputeBands();
                else DecayBands();
            }

            client.Stop();
        }
        catch
        {
            DecayBands();
        }
        finally
        {
            if (eventHandle != IntPtr.Zero) CloseHandle(eventHandle);
            if (mixFormatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFormatPtr);
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    // Activates an audio client that captures only the target process tree.
    private static IAudioClient? ActivateProcessLoopbackClient(int processId)
    {
        var activationParams = new AudioclientActivationParams
        {
            ActivationType = 1, // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            TargetProcessId = (uint)processId,
            ProcessLoopbackMode = 0, // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
        };

        var size = Marshal.SizeOf<AudioclientActivationParams>();
        var paramsPtr = Marshal.AllocCoTaskMem(size);
        var propPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<PropVariant>());
        var handler = new ActivateCompletionHandler();
        IActivateAudioInterfaceAsyncOperation? operation = null;
        try
        {
            Marshal.StructureToPtr(activationParams, paramsPtr, false);

            var prop = new PropVariant { vt = 65, blobSize = (uint)size, blobData = paramsPtr }; // VT_BLOB
            Marshal.StructureToPtr(prop, propPtr, false);

            var iidClient = IidIAudioClient;
            var hr = ActivateAudioInterfaceAsync(VirtualDeviceProcessLoopback, ref iidClient, propPtr, handler, out operation);
            if (hr < 0 || operation == null) return null;

            if (!handler.Completed.Wait(5000)) return null;
            if (handler.ActivateResult < 0 || handler.Client == null) return null;
            return handler.Client;
        }
        finally
        {
            if (operation != null) Marshal.ReleaseComObject(operation);
            Marshal.FreeCoTaskMem(propPtr);
            Marshal.FreeCoTaskMem(paramsPtr);
        }
    }

    private void ComputeBands()
    {
        var pos = ringPos;
        for (var i = 0; i < FftSize; i++)
        {
            real[i] = ring[(pos + i) & (FftSize - 1)] * window[i];
            imag[i] = 0.0;
        }

        AudioSpectrumCapture.Fft(real, imag);

        var binHz = (double)sampleRate / FftSize;
        var half = FftSize / 2;

        lock (gate)
        {
            for (var b = 0; b < 9; b++)
            {
                var center = (double)BandFrequencies[b];
                var lowHz = center / 1.41421356237;
                var highHz = center * 1.41421356237;
                var startBin = Math.Clamp((int)Math.Floor(lowHz / binHz), 1, half - 1);
                var endBin = Math.Clamp((int)Math.Ceiling(highHz / binHz), startBin, half - 1);

                double peak = 0;
                for (var bin = startBin; bin <= endBin; bin++)
                {
                    var mag = Math.Sqrt(real[bin] * real[bin] + imag[bin] * imag[bin]) / (FftSize * 0.25);
                    if (mag > peak) peak = mag;
                }

                var db = 20.0 * Math.Log10(Math.Max(peak, 1e-5));
                var normalized = Math.Clamp((db + 54.0) / 48.0, 0.0, 1.0);
                var current = smoothedLevels[b];
                smoothedLevels[b] = normalized > current
                    ? current + (normalized - current) * 0.65
                    : Math.Max(0.0, current - 0.045);
            }
        }
    }

    private void DecayBands()
    {
        lock (gate)
        {
            for (var b = 0; b < 9; b++)
                smoothedLevels[b] = Math.Max(0.0, smoothedLevels[b] - 0.045);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        int dwClsContext,
        in Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);

    [DllImport("mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        ref Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation? activationOperation);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateEventW(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioclientActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    // Minimal PROPVARIANT layout for VT_BLOB values.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public uint blobSize;
        [FieldOffset(16)] public IntPtr blobData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? ppEndpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice? ppDevice);
        int RegisterEndpointNotificationCallback(IntPtr pClient);
        int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
        int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        int GetState(out int pdwState);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out int pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        int ReleaseBuffer(uint NumFramesRead);
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object? activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig]
        int ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject
    {
    }

    // Managed completion handler. Implementing IAgileObject lets the callback run on a worker thread.
    private sealed class ActivateCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Completed = new(false);
        public int ActivateResult = -1;
        public IAudioClient? Client;

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            try
            {
                var hr = activateOperation.GetActivateResult(out var result, out var activated);
                ActivateResult = hr < 0 ? hr : result;
                if (ActivateResult >= 0 && activated is IAudioClient client)
                    Client = client;
            }
            catch (Exception ex)
            {
                ActivateResult = Marshal.GetHRForException(ex);
            }
            finally
            {
                Completed.Set();
            }
            return 0;
        }
    }
}
