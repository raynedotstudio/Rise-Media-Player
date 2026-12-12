using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Rise.App.Player;
using Rise.App.Player.Extensions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Rise.App.Player.Services;

namespace Rise.App;

public sealed partial class App : Application
{
    private ShellWindow? window;

    internal static IntPtr CurrentWindowHandle =>
        Current is App app && app.window != null ? WinRT.Interop.WindowNative.GetWindowHandle(app.window) : IntPtr.Zero;
    private Window? standaloneSettingsWindow;

    public App()
    {
        // Must be set before any XAML or resources are loaded, otherwise the new language only applies after a second launch.
        var appLanguage = PlayerSettingsStore.Instance.LoadLanguage();
        Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = appLanguage;
        // Language names (e.g. subtitle tracks) use the app language rather than the system culture.
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(appLanguage);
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
        }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        => _ = ErrorDialog.Guard(window?.Content?.XamlRoot, () => LaunchAsync(args));

    private async Task LaunchAsync(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _ = System.Threading.Tasks.Task.Run(DiscHelper.RegisterWindowsShellVerbs);
        ExtensionLifecycle.RefreshShellMenuInBackground();

        var cmdArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var launchArgs = args.Arguments ?? string.Empty;
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var protoUri = activation.Kind == ExtendedActivationKind.Protocol && activation.Data is IProtocolActivatedEventArgs p
            ? p.Uri.AbsoluteUri : string.Empty;
        bool isSelfTest = cmdArgs.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)) ||
                          launchArgs.Contains("--self-test", StringComparison.OrdinalIgnoreCase) ||
                          protoUri.Contains("--self-test", StringComparison.OrdinalIgnoreCase);

        var packageFiles = GetPackageActivationPaths(activation);
        if (packageFiles.Count > 0)
        {
            foreach (var package in packageFiles)
            {
                try { ExtensionStore.Install(package); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
        }

        ExtensionStore.InstallBundled();

        // Load before handling launch arguments: an extension may need to be loaded to take a cold-start request.
        ExtensionLoader.CaptureUiThread();
        ExtensionStore.LoadInstalled();

        // The window must exist before extension launches: extension dialogs take its handle as their owner.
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
        // Create mpv in the background so an open-with launch does not pay for libmpv init on the first file.
        if (!isSelfTest) window.ViewModel.WarmPlayback();
        // Lyrics load off the startup path; the lyrics UI appears once it finishes.
        if (!isSelfTest) window.ViewModel.LoadExtensionsInBackground();

        // A handled launch shows only the extension's own dialog, so the shell window is never activated.
        if (!isSelfTest && await TryHandleExtensionLaunchAsync(cmdArgs)) return;
        if (!isSelfTest && await TryHandleSettingsLaunchAsync(cmdArgs)) return;

        window.Activate();
        if (isSelfTest)
        {
            window.CompleteStartup();
            _ = RunSelfTestAsync(window);
            return;
        }

        // Start opening open-with media before completing startup, so the homepage is never shown first.
        System.Threading.Tasks.Task? opening = null;
        try
        {
            var targets = ExtractActivationTargets(AppInstance.GetCurrent().GetActivatedEventArgs(), cmdArgs);
            if (targets.Count > 0)
                opening = window.ViewModel.OpenAsync(targets.Distinct(StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            window.ViewModel.Error = Strings.Get("Ui_Open_Media_Failed.Text");
        }

        window.CompleteStartup();
        if (opening == null)
        {
            if (PlayerSettingsStore.Instance.LoadStartInContentHub()) window.OpenContentHubAtStartup();
            return;
        }
        try
        {
            await opening;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            window.ViewModel.Error = Strings.Get("Ui_Open_Media_Failed.Text");
        }
    }

    private static List<string> GetPackageActivationPaths(AppActivationArguments activation)
    {
        var paths = new List<string>();
        if (activation.Kind == ExtendedActivationKind.File && activation.Data is IFileActivatedEventArgs files)
        {
            foreach (var file in files.Files.OfType<StorageFile>())
                if (string.Equals(Path.GetExtension(file.Path), ".rmpx", StringComparison.OrdinalIgnoreCase))
                    paths.Add(file.Path);
        }
        return paths;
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
            var sw = new SettingsWindow(_ => shellWindow.ViewModel, _ => { });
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
        PlayerViewModel? vm = null;
        var settingsWin = new SettingsWindow(handle => vm = new PlayerViewModel(
            new MpvPlaybackService(),
            new WindowsFilePicker(handle),
            new WindowsFolderPicker(handle),
            new UiDispatcher(dispatcher),
            new WindowsClipboardImage()), _ => { });
        instance.Activated += (_, _) => dispatcher.TryEnqueue(() => settingsWin.Activate());
        settingsWin.Closed += (_, _) => vm?.Dispose();
        standaloneSettingsWindow = settingsWin;
        settingsWin.Activate();
        return true;
    }

    // Hands a file-launch argument (e.g. --amm-properties <path>) to the extension that owns it.
    // Returns true when an extension handled the launch, so the shell window is not opened.
    private static async Task<bool> TryHandleExtensionLaunchAsync(string[] cmdArgs)
    {
        if (cmdArgs.Length < 2) return false;
        var mode = cmdArgs[0];
        var target = cmdArgs[1];
        if (!File.Exists(target)) return false;

        var handled = await ExtensionRegistry.InvokeFirst(
            "launch.file",
            System.Text.Json.JsonSerializer.SerializeToElement(new { mode, path = target }));
        return handled is { ValueKind: System.Text.Json.JsonValueKind.True };
    }
}
