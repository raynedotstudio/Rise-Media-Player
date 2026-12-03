using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RiseMS.Equaliser;

internal sealed class AudioSpectrumCapture : IDisposable
{
    private const int FftSize = 2048;
    private static readonly int[] BandFrequencies = { 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid SubFormatFloat = new("00000003-0000-0010-8000-00AA00389B71");

    private readonly object gate = new();
    private readonly double[] smoothedLevels = new double[9];
    private readonly float[] ring = new float[FftSize];
    private readonly double[] real = new double[FftSize];
    private readonly double[] imag = new double[FftSize];
    private readonly double[] window = new double[FftSize];
    private int ringPos;
    private int sampleRate = 48000;
    private volatile bool running;
    private Thread? thread;

    public AudioSpectrumCapture()
    {
        for (var i = 0; i < FftSize; i++)
            window[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
    }

    public void Start()
    {
        if (running) return;
        running = true;
        thread = new Thread(CaptureLoop) { IsBackground = true, Name = "EqualiserSpectrumCapture" };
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
        try { thread?.Join(500); } catch { }
        thread = null;
    }

    private void CaptureLoop()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        var mixFormatPtr = IntPtr.Zero;

        try
        {
            var hr = CoCreateInstance(ClsidMmDeviceEnumerator, IntPtr.Zero, 23, typeof(IMMDeviceEnumerator).GUID, out var enumObj);
            if (hr < 0 || enumObj is not IMMDeviceEnumerator mmEnum) return;
            enumerator = mmEnum;

            if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) < 0 || device == null) return;
            var iidClient = IidIAudioClient;
            if (device.Activate(ref iidClient, 23, IntPtr.Zero, out var clientObj) < 0 || clientObj is not IAudioClient ac) return;
            client = ac;

            if (client.GetMixFormat(out mixFormatPtr) < 0 || mixFormatPtr == IntPtr.Zero) return;
            var wf = Marshal.PtrToStructure<WaveFormatEx>(mixFormatPtr);
            sampleRate = Math.Max(8000, wf.nSamplesPerSec);
            var channels = Math.Max(1, (int)wf.nChannels);
            var bits = wf.wBitsPerSample;
            var isFloat = wf.wFormatTag == 3;
            if (wf.wFormatTag == 0xFFFE && wf.cbSize >= 22)
            {
                var subFormat = Marshal.PtrToStructure<Guid>(IntPtr.Add(mixFormatPtr, 24));
                isFloat = subFormat == SubFormatFloat;
            }

            const int AudclntStreamFlagsLoopback = 0x00020000;
            if (client.Initialize(0, AudclntStreamFlagsLoopback, 10_000_000, 0, mixFormatPtr, IntPtr.Zero) < 0) return;

            var iidCapture = IidIAudioCaptureClient;
            if (client.GetService(ref iidCapture, out var capObj) < 0 || capObj is not IAudioCaptureClient cap) return;
            capture = cap;

            if (client.Start() < 0) return;

            while (running)
            {
                var gotAudio = false;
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
                            for (uint f = 0; f < numFrames; f++)
                            {
                                float sum = 0;
                                var framePtr = IntPtr.Add(dataPtr, (int)f * stride);
                                for (var c = 0; c < channels; c++)
                                    sum += ReadFloat(IntPtr.Add(framePtr, c * 4));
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

                if (gotAudio)
                {
                    ComputeBands();
                }
                else
                {
                    DecayBands();
                }

                Thread.Sleep(16);
            }

            client.Stop();
        }
        catch
        {
            DecayBands();
        }
        finally
        {
            if (mixFormatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFormatPtr);
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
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

        Fft(real, imag);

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

    private static float ReadFloat(IntPtr ptr) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(ptr));

    internal static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2.0 * Math.PI / len;
            var wlenRe = Math.Cos(ang);
            var wlenIm = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double wRe = 1.0, wIm = 0.0;
                var half = len >> 1;
                for (var j = 0; j < half; j++)
                {
                    var uRe = re[i + j];
                    var uIm = im[i + j];
                    var vRe = re[i + j + half] * wRe - im[i + j + half] * wIm;
                    var vIm = re[i + j + half] * wIm + im[i + j + half] * wRe;
                    re[i + j] = uRe + vRe;
                    im[i + j] = uIm + vIm;
                    re[i + j + half] = uRe - vRe;
                    im[i + j + half] = uIm - vIm;
                    var nextRe = wRe * wlenRe - wIm * wlenIm;
                    wIm = wRe * wlenIm + wIm * wlenRe;
                    wRe = nextRe;
                }
            }
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        int dwClsContext,
        in Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);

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
}
