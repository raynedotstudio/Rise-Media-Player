using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RiseMS.Equaliser;

// Read-only list of the active playback devices, used by the Output device dropdown.
internal static class OutputDeviceList
{
    private const uint DeviceStateActive = 0x1;
    private const int VtLpwstr = 31;
    private static readonly Guid MMDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly PropertyKey FriendlyNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    internal sealed record Device(string Id, string Name);

    // Returns the active render devices. The default device comes first.
    internal static List<Device> GetRenderDevices()
    {
        var devices = new List<Device>();
        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(MMDeviceEnumeratorClsid)
                ?? throw new InvalidOperationException("MMDeviceEnumerator class is not registered.");
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumeratorType)!;

            enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var defaultDevice);
            var defaultId = GetId(defaultDevice);

            enumerator.EnumAudioEndpoints(0 /* eRender */, DeviceStateActive, out var collection);
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                collection.Item(i, out var device);
                var id = GetId(device);
                devices.Add(new Device(id, GetFriendlyName(device)));
            }

            devices.Sort((a, b) =>
                a.Id == defaultId ? -1 : b.Id == defaultId ? 1 : string.CompareOrdinal(a.Name, b.Name));
        }
        catch
        {
            // Leave the list empty so the dropdown falls back to "Default".
        }
        return devices;
    }

    private static string GetId(IMMDevice device)
    {
        device.GetId(out var id);
        return id;
    }

    private static string GetFriendlyName(IMMDevice device)
    {
        device.OpenPropertyStore(0 /* STGM_READ */, out var store);
        var key = FriendlyNameKey;
        var value = new PropVariant();
        try
        {
            store.GetValue(ref key, out value);
            return value.vt == VtLpwstr && value.pwszVal != IntPtr.Zero
                ? Marshal.PtrToStringUni(value.pwszVal) ?? string.Empty
                : string.Empty;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;

        public PropertyKey(Guid fmtid, uint pid)
        {
            this.fmtid = fmtid;
            this.pid = pid;
        }
    }

    // PROPVARIANT with VT_LPWSTR at offset 8 on both x86-64 and ARM64.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pwszVal;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        void OpenPropertyStore(uint access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out uint state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }
}
