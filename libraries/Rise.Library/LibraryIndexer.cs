using System.Text.Json;

namespace Rise.Library;

/// <summary>
/// Scans library folders for supported media files and caches the results on disk.
/// Has no dependency on the host application so it can be used by content hub extensions.
/// </summary>
public sealed class LibraryIndexer
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _cachePath;
    private readonly IReadOnlySet<string> _extensions;

    public LibraryIndexer(string cachePath, IEnumerable<string> extensions)
    {
        _cachePath = cachePath;
        _extensions = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<IndexedMediaItem> Items { get; private set; } = Array.Empty<IndexedMediaItem>();

    public DateTimeOffset? LastIndexed { get; private set; }

    public event EventHandler? IndexChanged;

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
    public async Task RefreshAsync(IEnumerable<string> folders, CancellationToken cancellationToken = default)
    {
        var folderList = folders.ToArray();
        var items = await Task.Run(() => Scan(folderList, cancellationToken), cancellationToken);

        Items = items;
        LastIndexed = DateTimeOffset.Now;
        await SaveAsync(cancellationToken);
        IndexChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<IndexedMediaItem> Scan(IEnumerable<string> folders, CancellationToken cancellationToken)
    {
        var results = new List<IndexedMediaItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false
            };

            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var extension = Path.GetExtension(file);
                if (!_extensions.Contains(extension) || !seen.Add(file)) continue;

                var item = ReadItem(new FileInfo(file));
                if (item is not null) results.Add(item);
            }
        }

        results.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return results;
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
                Duration: file.Properties?.Duration ?? TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One unreadable file (permissions, network share, bad metadata) must not abort the whole scan.
            return null;
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var cache = new IndexCache(LastIndexed, Items);
        await using var stream = File.Create(_cachePath);
        await JsonSerializer.SerializeAsync(stream, cache, JsonOptions, cancellationToken);
    }

    private sealed record IndexCache(DateTimeOffset? LastIndexed, IReadOnlyList<IndexedMediaItem> Items);
}
