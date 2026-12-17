using System.Text.Json;

namespace Rise.Library;

/// <summary>
/// Scans library folders for supported media files and caches the results on disk.
/// Has no dependency on the host application so it can be used by content hub extensions.
/// </summary>
public sealed class LibraryIndexer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // Extensions TagLib# can open. Files outside this set are filtered before TagLib is called, so no UnsupportedFormatException is raised.
    private static readonly IReadOnlySet<string> TagLibExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".aac", ".aif", ".aiff", ".ape", ".asf", ".wma", ".wmv", ".flac", ".m4a", ".m4b", ".m4v", ".mp4",
        ".mp3", ".mpc", ".mpeg", ".mpg", ".mp2", ".mpa", ".mp1", ".ogg", ".oga", ".ogv", ".opus", ".spx",
        ".wav", ".w64", ".wv", ".3g2", ".3gp"
    };

    private static readonly TimeSpan WatchDebounce = TimeSpan.FromSeconds(2);

    private readonly string _cachePath;
    private readonly IReadOnlySet<string> _extensions;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private IReadOnlyList<SkippedFile> skipped = Array.Empty<SkippedFile>();
    private readonly object _watchLock = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private CancellationTokenSource? _debounce;
    private string[] _watchedFolders = Array.Empty<string>();

    public LibraryIndexer(string cachePath, IEnumerable<string> extensions)
    {
        _cachePath = cachePath;
        _extensions = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Watches the folders and rescans only after a file in them is created, changed, renamed or deleted.
    /// Nothing is scanned while the folders stay unchanged.
    /// </summary>
    public void StartWatching(IEnumerable<string> folders)
    {
        lock (_watchLock)
        {
            StopWatchingLocked();
            _watchedFolders = folders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var folder in _watchedFolders)
            {
                if (!Directory.Exists(folder)) continue;

                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.DirectoryName,
                    EnableRaisingEvents = false,
                };
                watcher.Created += OnFileSystemChanged;
                watcher.Changed += OnFileSystemChanged;
                watcher.Deleted += OnFileSystemChanged;
                watcher.Renamed += OnFileSystemChanged;
                watcher.Error += (_, _) => ScheduleRefresh();
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
        }
    }

    /// <summary>
    /// Stops watching the folders and cancels any pending refresh.
    /// </summary>
    public void StopWatching()
    {
        lock (_watchLock) StopWatchingLocked();
    }

    private void StopWatchingLocked()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
        _debounce?.Cancel();
        _debounce?.Dispose();
        _debounce = null;
    }

    private void OnFileSystemChanged(object sender, FileSystemEventArgs e) => ScheduleRefresh();

    // Coalesces bursts of file events (copying an album fires many) into one rescan after things settle.
    private void ScheduleRefresh()
    {
        CancellationToken token;
        lock (_watchLock)
        {
            _debounce?.Cancel();
            _debounce?.Dispose();
            _debounce = new CancellationTokenSource();
            token = _debounce.Token;
        }

        _ = DebouncedRefreshAsync(token);
    }

    private async Task DebouncedRefreshAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(WatchDebounce, token);
            string[] folders;
            lock (_watchLock) folders = _watchedFolders;
            await RefreshAsync(folders);
        }
        catch (OperationCanceledException)
        {
            // A newer change arrived before the delay ended, so that one will refresh instead.
        }
        catch (Exception ex)
        {
            // The last good index is kept; the failure is reported so the user can see it.
            IndexingFailed?.Invoke(this, ex);
        }
    }

    public IReadOnlyList<IndexedMediaItem> Items { get; private set; } = Array.Empty<IndexedMediaItem>();

    public DateTimeOffset? LastIndexed { get; private set; }

    public bool IsIndexing { get; private set; }

    // Raised whenever the items change, and also after a refresh that found no changes, so open pages can re-render.
    public event EventHandler? IndexChanged;

    // Raised when a refresh starts, so pages can show a busy state.
    public event EventHandler? IndexingStarted;

    // Raised when a refresh completes, whether or not any file changed.
    public event EventHandler? IndexingFinished;

    // Raised when a background rescan fails. The last good index is kept.
    public event EventHandler<Exception>? IndexingFailed;

    /// <summary>
    /// Loads the previously cached index, if one exists.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_cachePath)) return;

        try
        {
            await using var stream = File.OpenRead(_cachePath);
            var cache = await JsonSerializer.DeserializeAsync<IndexCache>(stream, cancellationToken: cancellationToken);
            if (cache is null) return;

            Items = cache.Items;
            skipped = cache.Skipped ?? Array.Empty<SkippedFile>();
            LastIndexed = cache.LastIndexed;
            IndexChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (JsonException)
        {
            // A corrupt cache is ignored and rebuilt on the next refresh.
        }
    }

    /// <summary>
    /// Rescans the given folders and replaces the cached index.
    /// </summary>
    // Rescans the folders. Files whose size and modified time match the cached index are reused,
    // so only new or changed files are read with TagLib. The cache is saved only when something changed.
    public async Task RefreshAsync(IEnumerable<string> folders, CancellationToken cancellationToken = default)
    {
        var folderList = folders.ToArray();
        await _refreshGate.WaitAsync(cancellationToken);
        IsIndexing = true;
        IndexingStarted?.Invoke(this, EventArgs.Empty);
        try
        {
            var previous = Items.ToDictionary(i => i.Path, StringComparer.OrdinalIgnoreCase);
            var previousSkipped = skipped.ToDictionary(s => s.Path, StringComparer.OrdinalIgnoreCase);
            var result = await Task.Run(() => Scan(folderList, previous, previousSkipped, cancellationToken), cancellationToken);

            var changed = result.Changed;
            Items = result.Items;
            skipped = result.Skipped;
            if (changed)
            {
                LastIndexed = DateTimeOffset.Now;
                await SaveAsync(cancellationToken);
            }

            IndexChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsIndexing = false;
            _refreshGate.Release();
            IndexingFinished?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => StopWatching();

    private readonly record struct ScanResult(List<IndexedMediaItem> Items, List<SkippedFile> Skipped, bool Changed);

    private ScanResult Scan(
        IEnumerable<string> folders,
        IReadOnlyDictionary<string, IndexedMediaItem> previous,
        IReadOnlyDictionary<string, SkippedFile> previousSkipped,
        CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<FileInfo>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false
        };

        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var extension = Path.GetExtension(file);
                if (!_extensions.Contains(extension) || !TagLibExtensions.Contains(extension) || !seen.Add(file)) continue;
                files.Add(new FileInfo(file));
            }
        }

        var results = new System.Collections.Concurrent.ConcurrentBag<IndexedMediaItem>();
        var skippedNow = new System.Collections.Concurrent.ConcurrentBag<SkippedFile>();
        var changed = 0;
        var degree = Math.Clamp(Environment.ProcessorCount, 2, 8);
        Parallel.ForEach(files, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = degree }, info =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (previous.TryGetValue(info.FullName, out var cached) &&
                cached.SizeBytes == info.Length &&
                cached.Modified == info.LastWriteTimeUtc)
            {
                results.Add(cached);
                return;
            }

            if (previousSkipped.TryGetValue(info.FullName, out var skip) &&
                skip.SizeBytes == info.Length &&
                skip.Modified == info.LastWriteTimeUtc)
            {
                skippedNow.Add(skip);
                return;
            }

            Interlocked.Exchange(ref changed, 1);
            var item = ReadItem(info);
            if (item is not null) results.Add(item);
            else skippedNow.Add(new SkippedFile(info.FullName, info.Length, info.LastWriteTimeUtc));
        });

        var resultItems = results.ToList();
        var skippedList = skippedNow.ToList();
        // A file that disappeared or left the folders counts as a change.
        var hasChanges = changed == 1 || (resultItems.Count + skippedList.Count) != (previous.Count + previousSkipped.Count);

        resultItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        skippedList.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        return new ScanResult(resultItems, skippedList, hasChanges);
    }

    // Returns null for files TagLib cannot read, so they are left out of the library.
    private static IndexedMediaItem? ReadItem(FileInfo info)
    {
        try
        {
            using var file = TagLib.File.Create(info.FullName);
            var tag = file.Tag;
            return new IndexedMediaItem(
                info.FullName,
                info.Name,
                info.Extension,
                info.Length,
                info.LastWriteTimeUtc,
                Title: NullIfEmpty(tag.Title),
                Album: NullIfEmpty(tag.Album),
                Artist: NullIfEmpty(tag.FirstPerformer),
                Genre: NullIfEmpty(tag.FirstGenre),
                Year: tag.Year,
                Duration: file.Properties?.Duration ?? TimeSpan.Zero,
                Created: info.CreationTimeUtc,
                Rating: ReadRating(file),
                TrackNumber: tag.Track);
        }
        catch (TagLib.CorruptFileException)
        {
            // Malformed container or tag data is expected in a user library. Skip the file, keep scanning.
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One unreadable file (permissions, network share) must not abort the whole scan.
            return null;
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    // Ratings are stored as 0-255 (ID3v2 POPM, ASF). Returns stars from 0 to 5, or null when the file has no rating.
    private static double? ReadRating(TagLib.File file)
    {
        byte? raw = null;

        if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
        {
            var popm = TagLib.Id3v2.PopularimeterFrame.Get(id3, string.Empty, create: false);
            if (popm is not null && popm.Rating > 0) raw = popm.Rating;
        }

        if (raw is null && file.GetTag(TagLib.TagTypes.Asf) is TagLib.Asf.Tag asf)
        {
            var ratingText = asf.GetDescriptorString("WM/SharedUserRating");
            if (ratingText is not null && byte.TryParse(ratingText, out var asfRating) && asfRating > 0) raw = asfRating;
        }

        return raw is null ? null : Math.Round(raw.Value / 255d * 5d, 1);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        // Write to a temp file first, so an interrupted save never leaves a truncated cache behind.
        var tempPath = _cachePath + ".tmp";
        var cache = new IndexCache(LastIndexed, Items, skipped);
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, cache, JsonOptions, cancellationToken);
        }

        File.Move(tempPath, _cachePath, overwrite: true);
    }

    private sealed record IndexCache(DateTimeOffset? LastIndexed, IReadOnlyList<IndexedMediaItem> Items, IReadOnlyList<SkippedFile>? Skipped);

    // A file TagLib could not read. Kept so an unchanged file is not re-read on every rescan.
    private sealed record SkippedFile(string Path, long SizeBytes, DateTimeOffset Modified);
}
