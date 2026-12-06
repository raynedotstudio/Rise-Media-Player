using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.App.Player;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class WindowsMidiBackend : IMidiBackend
{
    private const string Alias = "rise_midi";
    private readonly BlockingCollection<Action> commands = new();
    private readonly Thread thread;
    private bool opened;
    private bool disposed;
    private string? stagedPath;

    public bool IsSupported => true;

    public WindowsMidiBackend()
    {
        // MCI devices belong to the thread that opens them.
        thread = new Thread(() =>
        {
            foreach (var command in commands.GetConsumingEnumerable()) command();
        }) { IsBackground = true, Name = "Rise MIDI" };
        thread.Start();
    }

    public void Open(string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (opened) throw new InvalidOperationException("A MIDI file is already open.");
        // The Windows sequencer cannot open long filenames, even when quoted.
        stagedPath = Path.Combine(Path.GetTempPath(), $"rise-{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            File.Copy(path, stagedPath);
            Command($"open \"{stagedPath}\" type sequencer alias {Alias}");
            opened = true;
            Command($"set {Alias} time format milliseconds");
            Command($"play {Alias} from 0");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public PlaybackState GetState()
    {
        if (!opened) return default;
        return new(Command($"status {Alias} mode") == "playing", true,
            long.Parse(Command($"status {Alias} position"), CultureInfo.InvariantCulture),
            long.Parse(Command($"status {Alias} length"), CultureInfo.InvariantCulture));
    }

    public void TogglePause()
    {
        var mode = Command($"status {Alias} mode");
        if (mode == "playing") Command($"pause {Alias}");
        else if (mode == "paused") Command($"resume {Alias}");
        else Command($"play {Alias} from 0");
    }

    public void Stop()
    {
        Command($"stop {Alias}");
        Command($"seek {Alias} to start");
    }

    public void Seek(long milliseconds)
    {
        var playing = GetState().IsPlaying;
        Command($"seek {Alias} to {milliseconds.ToString(CultureInfo.InvariantCulture)}");
        if (playing) Command($"play {Alias}");
    }

    private string Command(string command)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        commands.Add(() =>
        {
            try { completion.SetResult(ExecuteCommand(command)); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        return completion.Task.GetAwaiter().GetResult();
    }

    private static string ExecuteCommand(string command)
    {
        var result = new StringBuilder(512);
        var code = MciSendString(command, result, result.Capacity, IntPtr.Zero);
        if (code != 0)
        {
            var message = new StringBuilder(512);
            MciGetErrorString(code, message, message.Capacity);
            throw new InvalidOperationException($"MIDI playback: {message} (error {code}).");
        }
        return result.ToString();
    }

    public void Dispose()
    {
        if (disposed) return;
        try
        {
            if (opened) Command($"close {Alias}");
        }
        finally
        {
            opened = false;
            disposed = true;
            commands.CompleteAdding();
            thread.Join();
            commands.Dispose();
            if (stagedPath != null)
            {
                File.Delete(stagedPath);
                stagedPath = null;
            }
        }
    }

    [DllImport("winmm.dll", EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode)]
    private static extern uint MciSendString(string command, StringBuilder result, int length, IntPtr callback);

    [DllImport("winmm.dll", EntryPoint = "mciGetErrorStringW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MciGetErrorString(uint error, StringBuilder text, int length);
}
