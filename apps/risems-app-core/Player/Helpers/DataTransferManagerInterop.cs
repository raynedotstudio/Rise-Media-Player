using System;
using System.Runtime.InteropServices;

namespace Rise.App.Player;

// Window-scoped share UI for WinUI 3 (the UWP GetForCurrentView/ShowShareUI APIs are unavailable).
internal static class DataTransferManagerInterop
{
    private static readonly Guid DataTransferManagerIid = new("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");

    [ComImport]
    [Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow([In] IntPtr appWindow);
    }

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    public static void ShowShareUi(IntPtr hwnd, Action<Windows.ApplicationModel.DataTransfer.DataTransferManager> onDataRequested)
    {
        const string className = "Windows.ApplicationModel.DataTransfer.DataTransferManager";
        WindowsCreateString(className, className.Length, out var hstr);
        try
        {
            var factoryIid = typeof(IDataTransferManagerInterop).GUID;
            RoGetActivationFactory(hstr, ref factoryIid, out var factoryPtr);
            try
            {
                var interop = (IDataTransferManagerInterop)Marshal.GetObjectForIUnknown(factoryPtr);
                var dtiid = DataTransferManagerIid;
                var dtmPtr = interop.GetForWindow(hwnd, ref dtiid);
                try
                {
                    var dtm = WinRT.MarshalInterface<Windows.ApplicationModel.DataTransfer.DataTransferManager>.FromAbi(dtmPtr);
                    onDataRequested(dtm);
                }
                finally
                {
                    Marshal.Release(dtmPtr);
                }
                interop.ShowShareUIForWindow(hwnd);
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }
}
