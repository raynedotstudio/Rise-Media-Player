using System;
using System.IO;
using Windows.Storage;

namespace Rise.App.Player;

// Appends renderer state to render.log in the app's local folder. Writes are best-effort and never throw.
internal static class RenderDiagnostics
{
    private static readonly object gate = new();

    internal static void Write(string message)
    {
        try
        {
            var line = $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}";
            lock (gate)
                File.AppendAllText(Path.Combine(ApplicationData.Current.LocalFolder.Path, "render.log"), line);
        }
        catch { }
    }
}
