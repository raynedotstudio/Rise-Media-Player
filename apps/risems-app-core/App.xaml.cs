using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Rise.Amm;
using Rise.App.Player;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace Rise.App;

public sealed partial class App : Application
{
    private ShellWindow? window;
    private Window? standaloneAmmWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash.log");
                File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {e.Message}\n{e.Exception}\n\n");
            }
            catch { }
        };
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "firstchance.log");
                File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss.fff}] {e.Exception.GetType().FullName}: {e.Exception.Message}\n{new System.Diagnostics.StackTrace(1, true)}\n\n");
            }
            catch { }
        };
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _ = System.Threading.Tasks.Task.Run(DiscHelper.RegisterWindowsShellVerbs);
        _ = System.Threading.Tasks.Task.Run(ShellContextMenuRegistrar.Register);

        var cmdArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var launchArgs = args.Arguments ?? string.Empty;
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var protoUri = activation.Kind == ExtendedActivationKind.Protocol && activation.Data is IProtocolActivatedEventArgs p
            ? p.Uri.AbsoluteUri : string.Empty;
        bool isSelfTest = cmdArgs.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)) ||
                          launchArgs.Contains("--self-test", StringComparison.OrdinalIgnoreCase) ||
                          protoUri.Contains("--self-test", StringComparison.OrdinalIgnoreCase);

        if (!isSelfTest && TryHandleAmmLaunch(cmdArgs)) return;
        if (!isSelfTest && await TryHandleSettingsLaunchAsync(cmdArgs)) return;

        if (!isSelfTest)
        {
            var mainInstance = AppInstance.FindOrRegisterForKey("RiseMediaPlayerMain");
            if (!mainInstance.IsCurrent)
            {
                try
                {
                    await mainInstance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex);
                }
                Exit();
                return;
            }

            mainInstance.Activated += OnMainInstanceActivated;
        }

        try
        {
            window = new ShellWindow();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash.log");
                File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] ShellWindow construction failed\n{ex}\n\n");
            }
            catch { }
            Exit();
            return;
        }
        window.Activate();
        if (isSelfTest)
        {
            _ = RunSelfTestAsync(window);
            return;
        }
        try
        {
            var targets = ExtractActivationTargets(AppInstance.GetCurrent().GetActivatedEventArgs(), cmdArgs);
            if (targets.Count > 0)
                await window.ViewModel.OpenAsync(targets.Distinct(StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            window.ViewModel.Error = $"Unable to open the requested media: {ex.Message}";
        }
    }

    private void OnMainInstanceActivated(object? sender, AppActivationArguments e)
    {
        if (window == null) return;
        window.DispatcherQueue.TryEnqueue(async () =>
        {
            window.Activate();
            try
            {
                var targets = ExtractActivationTargets(e, Array.Empty<string>());
                if (targets.Count > 0)
                    await window.ViewModel.OpenAsync(targets.Distinct(StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                window.ViewModel.Error = $"Unable to open the requested media: {ex.Message}";
            }
        });
    }

    private static List<string> ExtractActivationTargets(AppActivationArguments activation, string[] cmdArgs)
    {
        var targets = new List<string>();
        if (activation.Kind == ExtendedActivationKind.File && activation.Data is IFileActivatedEventArgs files)
        {
            foreach (var file in files.Files.OfType<StorageFile>())
            {
                var resolved = DiscHelper.TryResolveActivationTarget(file.Path);
                if (resolved != null) targets.Add(resolved);
            }
        }
        else if (activation.Kind == ExtendedActivationKind.Launch && activation.Data is ILaunchActivatedEventArgs launch &&
                 !string.IsNullOrWhiteSpace(launch.Arguments))
        {
            var resolved = DiscHelper.TryResolveActivationTarget(launch.Arguments);
            if (resolved != null) targets.Add(resolved);
        }

        if (targets.Count == 0)
        {
            foreach (var arg in cmdArgs)
            {
                var resolved = DiscHelper.TryResolveActivationTarget(arg);
                if (resolved != null) targets.Add(resolved);
            }
        }

        return targets;
    }

    private static async System.Threading.Tasks.Task RunSelfTestAsync(ShellWindow shellWindow)
    {
        var logPath = Path.Combine(ApplicationData.Current.LocalFolder.Path, "self-test.log");
        void Log(string msg)
        {
            try { File.AppendAllText(logPath, msg + "\n"); } catch { }
        }

        try { File.WriteAllText(logPath, "SelfTest start\n"); } catch { }
        Application.Current.UnhandledException += (_, e) => Log($"FAIL: UI UnhandledException: {e.Exception}");
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            if (e.Exception is Microsoft.UI.Xaml.Markup.XamlParseException or NotImplementedException)
                Log($"FirstChance {e.Exception.GetType().Name}: {e.Exception.Message}");
        };

        await System.Threading.Tasks.Task.Delay(1200);
        try { shellWindow.AppWindow.Resize(new Windows.Graphics.SizeInt32(900, 420)); } catch { }
        try
        {
            var sw = new SettingsWindow(shellWindow.ViewModel, _ => { });
            sw.Activate();
            await sw.RunSettingsSelfTestAsync(Log);
            sw.Close();
        }
        catch (Exception ex)
        {
            Log($"FAIL: SettingsWindow self-test -> {ex}");
        }

        Log("SelfTest complete");
        await System.Threading.Tasks.Task.Delay(300);
        Environment.Exit(0);
    }

    private async System.Threading.Tasks.Task<bool> TryHandleSettingsLaunchAsync(string[] cmdArgs)
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var isSettingsProtocol = activation.Kind == ExtendedActivationKind.Protocol
            && activation.Data is IProtocolActivatedEventArgs proto
            && string.Equals(proto.Uri.Scheme, "risems-settings", StringComparison.OrdinalIgnoreCase);
        var isSettingsArg = cmdArgs.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase));

        if (!isSettingsProtocol && !isSettingsArg) return false;

        var instance = AppInstance.FindOrRegisterForKey("RiseMediaSuiteSettings");
        if (!instance.IsCurrent)
        {
            await instance.RedirectActivationToAsync(activation);
            Environment.Exit(0);
            return true;
        }

        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var owner = IntPtr.Zero;
        var vm = new PlayerViewModel(
            new MpvPlaybackService(),
            new WindowsFilePicker(owner),
            new WindowsFolderPicker(owner),
            new UiDispatcher(dispatcher));

        var settingsWin = new SettingsWindow(vm, _ => { });
        instance.Activated += (_, _) => dispatcher.TryEnqueue(() => settingsWin.Activate());
        settingsWin.Closed += (_, _) => vm.Dispose();
        standaloneAmmWindow = settingsWin;
        settingsWin.Activate();
        return true;
    }

    private bool TryHandleAmmLaunch(string[] cmdArgs)
    {
        if (cmdArgs.Length < 2) return false;
        var mode = cmdArgs[0];
        var target = cmdArgs[1];
        if (!File.Exists(target)) return false;

        if (string.Equals(mode, "--amm-properties", StringComparison.OrdinalIgnoreCase))
        {
            var art = EmbeddedArtwork.Read(target);
            var isVideo = art.IsVideo ?? false;
            var info = new FileInfo(target);
            var input = new MediaTagInput(
                target,
                Path.GetFileNameWithoutExtension(target),
                "", "", info.Length, isVideo, false,
                art.Data, $"{info.Length:N0} bytes", "", Array.Empty<MediaTrackSummary>());
            var data = MediaTagService.Read(input);
            standaloneAmmWindow = new PropertiesWindow(
                data,
                handle => new WindowsMediaPropertyStorage(handle),
                async update =>
                {
                    try { await MediaTagService.SaveAsync(update); return (true, null); }
                    catch (Exception ex) { return (false, ex.Message); }
                });
            standaloneAmmWindow.Activate();
            return true;
        }

        if (string.Equals(mode, "--amm-convert", StringComparison.OrdinalIgnoreCase))
        {
            var art = EmbeddedArtwork.Read(target);
            var isVideo = art.IsVideo ?? false;
            standaloneAmmWindow = new ConvertWindow(
                target,
                isVideo,
                handle => new WindowsMediaPropertyStorage(handle),
                new MpvMediaConverter());
            standaloneAmmWindow.Activate();
            return true;
        }

        return false;
    }
}
