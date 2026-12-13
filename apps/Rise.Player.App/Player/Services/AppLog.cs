using System;
using System.IO;
using Windows.Storage;

namespace Rise.App.Player.Services;

// Appends timestamped lines to a log file in the app's local folder. Logging failures are ignored so they never mask the original error.
internal static class AppLog
{
    public static void Append(string fileName, string message)
    {
        try
        {
            var path = Path.Combine(ApplicationData.Current.LocalFolder.Path, fileName);
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {message}\n");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
