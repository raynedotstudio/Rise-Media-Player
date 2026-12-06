using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Rise.App.Player;
using Rise.App.Player.Extensions;
using Rise.App.Player.Services;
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

    internal static IntPtr CurrentWindowHandle =>
        Current is App app && app.window != null ? WinRT.Interop.WindowNative.GetWindowHandle(app.window) : IntPtr.Zero;
    private Window? standaloneAmmWindow;

    // The equaliser shares state through the publisher cache folder when Windows provides one, otherwise the app storage root.
    private static string ResolvePublisherCacheFolder()
    {
        try
        {
            return ApplicationData.Current.GetPublisherCacheFolder("RiseEqualiser").Path;
        }
        catch
        {
            return AppStorage.Root;
        }
    }

    public App()
    {
        LocalSettingsStore.Register(new ApplicationDataSettings());
        ExternalLauncher.Register(new WindowsExternalLauncher());
        PackagePicker.Register(new WindowsPackagePicker(() => CurrentWindowHandle));
        FileSelector.Register(new WindowsFileSelector(() => CurrentWindowHandle));
        ShellIntegration.Register(new WindowsShellIntegration());
        HoverAnimation.RegisterAnimationsEnabled(() => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled);
        ShellPlatform.Register(
            filePicker: handle => new WindowsFilePicker(handle),
            folderPicker: handle => new WindowsFolderPicker(handle),
            dispatcher: queue => new UiDispatcher((Microsoft.UI.Dispatching.DispatcherQueue)queue),
            mediaControls: handle => new WindowsMediaControls(handle),
            propertyStorage: handle => new WindowsMediaPropertyStorage(handle));
        PlatformServiceStore.Register(
            share: new WindowsShareService(() => CurrentWindowHandle),
            clipboard: new WindowsClipboardService(),
            cast: new WindowsCastService(() => window?.Content as FrameworkElement, () => window?.ViewModel));
        AppStorage.SetRoot(ApplicationData.Current.LocalFolder.Path);
        EqualiserBridge.SetSharedStateFolder(ResolvePublisherCacheFolder());
        EqualiserBridge.IsEnabled = () => PlayerSettings.IsComponentEnabled("Equaliser");
        var resources = new Microsoft.Windows.ApplicationModel.Resources.ResourceLoader();
        Strings.SetProvider(resources.GetString);
        AppUpdateService.SetCurrentVersionProvider(() =>
        {
            var v = Windows.ApplicationModel.Package.Current.Id.Version;
            return new Version(v.Major, v.Minor, v.Build, v.Revision);
        });
        // Must be set before any XAML or resources are loaded, otherwise the new language only applies after a second launch.
        Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = PlayerSettings.LoadLanguage();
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
                if (e.Exception is ArgumentOutOfRangeException) ProbeNegativeLayout(path);
            }
            catch { }
        };
    }

    // TEMP DIAGNOSTIC: remove once the sidebar crash is fixed.
    private static void ProbeNegativeLayout(string logPath)
    {
        var root = PlayerPage.DiagnosticInstance;
        if (root == null) return;
        // Runs on the first-chance thread; the walk is read-only and any failure is swallowed.
        try { WalkForProbe(root, logPath); } catch { }
    }

    private static void WalkForProbe(DependencyObject root, string logPath)
    {
        void Walk(DependencyObject node, int depth)
        {
            int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i);
                if (child is FrameworkElement fe)
                {
                    var m = fe.Margin;
                    var p = fe is Control c ? c.Padding : fe is Border b ? b.Padding : default(Thickness);
                    bool badMargin = m.Left < 0 || m.Top < 0 || m.Right < 0 || m.Bottom < 0;
                    bool badPadding = p.Left < 0 || p.Top < 0 || p.Right < 0 || p.Bottom < 0;
                    bool badWidth = double.IsNaN(fe.Width) || fe.Width < 0;
                    if (badMargin || badPadding || badWidth || fe.ActualWidth < 0)
                        File.AppendAllText(logPath, $"PROBE {fe.GetType().Name} name={fe.Name} w={fe.Width} actualW={fe.ActualWidth} margin={m} padding={p}\n");
                }
                Walk(child, depth + 1);
            }
        }
        Walk(root, 0);
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        MidiPlayer.RegisterBackend(() => new WindowsMidiBackend());
        _ = System.Threading.Tasks.Task.Run(WindowsShellVerbs.RegisterCdDvdVerbs);
        _ = System.Threading.Tasks.Task.Run(ShellContextMenuRegistrar.Register);

        var cmdArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var launchArgs = args.Arguments ?? string.Empty;
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var protoUri = activation.Kind == ExtendedActivationKind.Protocol && activation.Data is IProtocolActivatedEventArgs p
            ? p.Uri.AbsoluteUri : string.Empty;
        bool isSelfTest = cmdArgs.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)) ||
                          launchArgs.Contains("--self-test", StringComparison.OrdinalIgnoreCase) ||
                          protoUri.Contains("--self-test", StringComparison.OrdinalIgnoreCase);

        var risexFiles = GetRisexActivationPaths(activation);
        if (risexFiles.Count > 0)
        {
            foreach (var risex in risexFiles)
            {
                try { ExtensionStore.Install(risex); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
        }

        ExtensionStore.InstallBundled();

        // Load before handling AMM launches: a cold start from Explorer needs AmmExtensionHost.Provider.
        ExtensionStore.LoadInstalled();

        if (!isSelfTest && TryHandleAmmLaunch(cmdArgs)) return;
        if (!isSelfTest && await TryHandleSettingsLaunchAsync(cmdArgs)) return;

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
        // Create mpv in the background so an open-with launch does not pay for libmpv init on the first file.
        if (!isSelfTest) window.ViewModel.WarmPlayback();
        // Lyrics load off the startup path; the lyrics UI appears once it finishes.
        if (!isSelfTest) window.ViewModel.LoadLyricsExtensionsInBackground();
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
            window.ViewModel.Error = $"Unable to open the requested media: {ex.Message}";
        }

        window.CompleteStartup();
        if (opening == null) return;
        try
        {
            await opening;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            window.ViewModel.Error = $"Unable to open the requested media: {ex.Message}";
        }
    }

    private static List<string> GetRisexActivationPaths(AppActivationArguments activation)
    {
        var paths = new List<string>();
        if (activation.Kind == ExtendedActivationKind.File && activation.Data is IFileActivatedEventArgs files)
        {
            foreach (var file in files.Files.OfType<StorageFile>())
                if (string.Equals(Path.GetExtension(file.Path), ".risex", StringComparison.OrdinalIgnoreCase))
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

    private static bool TryHandleAmmLaunch(string[] cmdArgs)
    {
        if (cmdArgs.Length < 2) return false;
        var mode = cmdArgs[0];
        var target = cmdArgs[1];
        if (!File.Exists(target)) return false;

        var amm = Rise.App.Player.Extensions.AmmExtensionHost.Provider;
        if (amm == null) return false;
        // The lyrics section of the properties dialog needs the lyrics provider, which is otherwise loaded after startup.
        if (Rise.App.Player.Extensions.LyricsExtensionHost.Provider == null)
            Rise.App.Player.Extensions.ExtensionStore.LoadLyricsInstalled();

        if (string.Equals(mode, "--amm-properties", StringComparison.OrdinalIgnoreCase))
        {
            var art = EmbeddedArtwork.Read(target);
            var isVideo = art.IsVideo ?? false;
            var info = new FileInfo(target);
            var input = new Rise.Amm.MediaTagInput(
                target,
                Path.GetFileNameWithoutExtension(target),
                "", "", info.Length, isVideo, false,
                art.Data, $"{info.Length:N0} bytes", "", Array.Empty<Rise.Amm.MediaTrackSummary>());
            var data = amm.Read(input);
            amm.ShowProperties(
                data,
                handle => new WindowsMediaPropertyStorage(handle),
                async update =>
                {
                    try { await amm.SaveAsync(update); return (true, null); }
                    catch (Exception ex) { return (false, ex.Message); }
                },
                Rise.App.Player.Extensions.LyricsExtensionHost.Provider);
            return true;
        }

        if (string.Equals(mode, "--amm-convert", StringComparison.OrdinalIgnoreCase))
        {
            var art = EmbeddedArtwork.Read(target);
            var isVideo = art.IsVideo ?? false;
            amm.ShowConvert(
                target,
                isVideo,
                handle => new WindowsMediaPropertyStorage(handle),
                new MpvMediaConverter());
            return true;
        }

        return false;
    }
}
