using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace RiseMS.Equaliser;

// Lists running apps that own a visible window. Audio-session enumeration can't attribute
// sessions to a process on every machine (sessions report PID 0), so the app list is built from processes instead.
internal static class AudioSessionScanner
{
    // Windows shell and developer tools that own a window but don't play media.
    private static readonly HashSet<string> ExcludedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SystemSettings", "ApplicationFrameHost", "devenv", "explorer", "ShellExperienceHost",
        "StartMenuExperienceHost", "SearchHost", "TextInputHost", "LockApp", "WindowsTerminal",
        "msedgewebview2", "msedge", "Taskmgr", "mmc", "regedit", "notepad", "ScreenClippingHost",
        "RuntimeBroker", "dwm", "Code", "cmd", "powershell", "pwsh", "conhost", "prl_cc",
    };

    // The core app's own process. Its controls live on the Rise Media Player page, not in the Volume Mixer.
    internal const string CoreAppProcessName = "Rise Media Player";

    private enum EDataFlow { Render = 0 }

    private enum ERole { Multimedia = 1 }

    internal static string LastDiagnostic { get; private set; } = "Not scanned yet";

    internal static string LastMuteDiagnostic { get; private set; } = "No mute attempted yet";

    internal static int? FindProcessId(string processName)
    {
        try
        {
            var procs = Process.GetProcessesByName(processName);
            try
            {
                foreach (var p in procs)
                {
                    if (p.MainWindowHandle != IntPtr.Zero) return p.Id;
                }
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }
        }
        catch
        {
        }
        return null;
    }
    internal static List<(int Pid, string Name)> GetActiveAudioProcesses()
    {
        var self = Environment.ProcessId;
        var result = new List<(int Pid, string Name)>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.ProcessName)) continue;
                    if (ExcludedProcessNames.Contains(p.ProcessName)) continue;
                    if (string.Equals(p.ProcessName, CoreAppProcessName, StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add((p.Id, p.ProcessName));
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }
            result = result.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            LastDiagnostic = $"{result.Count} app window(s)";
        }
        catch (Exception ex)
        {
            LastDiagnostic = $"Scan threw: {ex.GetType().Name}: {ex.Message}";
        }
        return result;
    }

    // Mutes every audio session belonging to the process on the default render device.
    internal static bool SetProcessMute(int processId, bool mute)
    {
        return ApplyToProcessSessions(processId, "mute", volume =>
        {
            var nullGuid = Guid.Empty;
            volume.SetMute(mute, ref nullGuid);
        });
    }

    // Sets the per-session volume (0.0 to 1.0) for every audio session belonging to the process.
    internal static bool SetProcessVolume(int processId, float level)
    {
        return ApplyToProcessSessions(processId, "volume", volume =>
        {
            var nullGuid = Guid.Empty;
            volume.SetMasterVolume(Math.Clamp(level, 0f, 1f), ref nullGuid);
        });
    }

    private static bool ApplyToProcessSessions(int processId, string label, Action<ISimpleAudioVolume> apply)
    {
        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(MMDeviceEnumeratorClsid)
                ?? throw new InvalidOperationException("MMDeviceEnumerator class is not registered.");
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumeratorType)!;
            enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var device);
            var iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, 0x17, IntPtr.Zero, out var manager);
            var sessionManager = (IAudioSessionManager2)manager;
            sessionManager.GetSessionEnumerator(out var sessions);
            sessions.GetCount(out var count);

            // Browsers and other multi-process apps play audio from child processes that share the exe name.
            var ownerPids = OwnerProcessIds(processId);
            var matched = false;
            var seenPids = new List<uint>();
            for (var i = 0; i < count; i++)
            {
                sessions.GetSession(i, out var control);
                var control2 = (IAudioSessionControl2)control;
                control2.GetProcessId(out var pid);
                seenPids.Add(pid);
                if (!ownerPids.Contains((int)pid)) continue;
                apply((ISimpleAudioVolume)control);
                matched = true;
            }
            LastMuteDiagnostic = $"{label} {processId}: {count} session(s), pids [{string.Join(",", seenPids)}], matched {matched}";
            return matched;
        }
        catch (Exception ex)
        {
            LastMuteDiagnostic = $"{label} {processId} threw: {ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }
    private static HashSet<int> OwnerProcessIds(int processId)
    {
        var ids = new HashSet<int> { processId };
        try
        {
            var name = Process.GetProcessById(processId).ProcessName;
            foreach (var p in Process.GetProcessesByName(name))
            {
                ids.Add(p.Id);
                p.Dispose();
            }
        }
        catch
        {
        }
        return ids;
    }

    private static readonly Guid MMDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out object devices);
        void GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void NotImpl1();
        void NotImpl2();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int sessionCount);
        void GetSession(int sessionIndex, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl base methods, in vtable order.
        void GetState(out int state);
        void GetDisplayName(out IntPtr name);
        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        void GetIconPath(out IntPtr path);
        void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        void GetGroupingParam(out Guid param);
        void SetGroupingParam(ref Guid param, ref Guid eventContext);
        void RegisterAudioSessionNotification(IntPtr client);
        void UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2 methods.
        void GetSessionIdentifier(out IntPtr id);
        void GetSessionInstanceIdentifier(out IntPtr id);
        void GetProcessId(out uint processId);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, ref Guid eventContext);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
