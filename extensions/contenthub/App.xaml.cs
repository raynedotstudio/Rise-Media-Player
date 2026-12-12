using System;
using System.IO;
using Microsoft.UI.Xaml;

namespace Rise.ContentHub;

public partial class App : Application
{
    private ContentHubWindow? window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            window = new ContentHubWindow();
            window.Activate();
        }
        catch (Exception ex)
        {
            Log(ex);
            throw;
        }
    }

    private static void Log(Exception ex)
    {
        var path = Path.Combine(Path.GetTempPath(), "risems-contenthub-crash.log");
        File.WriteAllText(path, ex.ToString());
    }
}