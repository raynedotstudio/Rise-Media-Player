using System;
using System.Runtime.InteropServices;

namespace RiseMS.Flyouts;

// Reads and sets the master volume of the default render endpoint.
internal sealed class VolumeService
{
    private static readonly Guid MMDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid EndpointVolumeIid = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private readonly IAudioEndpointVolume? endpoint;

    public VolumeService()
    {
        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(MMDeviceEnumeratorClsid)
                ?? throw new InvalidOperationException("MMDeviceEnumerator class is not registered.");
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumeratorType)!;
            enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var device);
            var iid = EndpointVolumeIid;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var iface);
            endpoint = (IAudioEndpointVolume)iface;
        }
        catch
        {
            endpoint = null;
        }
    }

    public bool IsAvailable => endpoint is not null;

    // Volume as 0..100.
    public int Volume
    {
        get
        {
            if (endpoint is null) return 0;
            endpoint.GetMasterVolumeLevelScalar(out var level);
            return (int)Math.Round(level * 100f);
        }
        set
        {
            if (endpoint is null) return;
            var clamped = Math.Clamp(value, 0, 100) / 100f;
            var ctx = Guid.Empty;
            endpoint.SetMasterVolumeLevelScalar(clamped, ref ctx);
        }
    }

    public bool Muted
    {
        get
        {
            if (endpoint is null) return false;
            endpoint.GetMute(out var mute);
            return mute;
        }
        set
        {
            if (endpoint is null) return;
            var ctx = Guid.Empty;
            endpoint.SetMute(value, ref ctx);
        }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr pNotify);
        void UnregisterControlChangeNotify(IntPtr pNotify);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        void SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        void GetMasterVolumeLevel(out float levelDb);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
        void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        void GetChannelVolumeLevel(uint channel, out float levelDb);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
