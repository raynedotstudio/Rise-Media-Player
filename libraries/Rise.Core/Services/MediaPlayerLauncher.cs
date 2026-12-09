using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Screenbox.Core.Contexts;

namespace Screenbox.Core.Services;

public sealed class MediaPlayerLauncher : IMediaPlayerLauncher
{
    private readonly GeneralSettingsContext _settings;

    public MediaPlayerLauncher(GeneralSettingsContext settings)
    {
        _settings = settings;
    }

    public bool HasCustomPlayer => !string.IsNullOrEmpty(_settings.MediaPlayerPath) && File.Exists(_settings.MediaPlayerPath);

    public void Open(IEnumerable<string> paths, bool showOpenWithDialog = false)
    {
        string[] files = paths.Where(p => !string.IsNullOrEmpty(p)).ToArray();
        if (files.Length == 0) return;

        if (HasCustomPlayer)
        {
            var info = new ProcessStartInfo
            {
                FileName = _settings.MediaPlayerPath,
                UseShellExecute = false,
            };
            foreach (string file in files)
            {
                info.ArgumentList.Add(file);
            }

            Process.Start(info);
            return;
        }

        var single = new ProcessStartInfo
        {
            FileName = files[0],
            UseShellExecute = true,
        };
        if (showOpenWithDialog)
        {
            single.Verb = "openas";
        }

        Process.Start(single);
    }
}
