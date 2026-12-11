using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Rise.App.Player;

// mpv hands YouTube links to yt-dlp. Without it on PATH those links cannot play.
internal static class YtDlp
{
    private static readonly Lazy<bool> installed = new(FindOnPath);

    internal static bool IsInstalled() => installed.Value;

    // Returns a regular https://www.youtube.com/watch?v= URL for the top search hit, or null on failure.
    internal static async Task<string?> ResolveSearchAsync(string query)
    {
        if (!IsInstalled() || string.IsNullOrWhiteSpace(query)) return null;

        try
        {
            var psi = new ProcessStartInfo("yt-dlp")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--get-id");
            psi.ArgumentList.Add("--default-search");
            psi.ArgumentList.Add("ytsearch1");
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(query);

            using var process = Process.Start(psi);
            if (process is null) return null;

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) return null;

            var id = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            return string.IsNullOrWhiteSpace(id) ? null : $"https://www.youtube.com/watch?v={id}";
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool FindOnPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir.Trim('"'), "yt-dlp.exe"))) return true;
            }
            catch (ArgumentException) { }
        }
        return false;
    }
}
