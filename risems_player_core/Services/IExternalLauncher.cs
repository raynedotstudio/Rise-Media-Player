using System;
using System.Threading.Tasks;

namespace Rise.App.Player;

/// <summary>Opens a URI in the user's default handler (browser, mail client, etc.).</summary>
public interface IExternalLauncher
{
    Task<bool> LaunchUriAsync(Uri uri);

    /// <summary>Returns true when a registered handler exists for the URI scheme.</summary>
    Task<bool> CanLaunchUriAsync(Uri uri);
}

public static class ExternalLauncher
{
    private static IExternalLauncher? current;

    public static IExternalLauncher Current => current ?? throw new InvalidOperationException("No IExternalLauncher registered.");

    public static void Register(IExternalLauncher launcher) => current = launcher;

    public static Task<bool> LaunchUriAsync(Uri uri) => Current.LaunchUriAsync(uri);

    public static Task<bool> CanLaunchUriAsync(Uri uri) => Current.CanLaunchUriAsync(uri);
}
