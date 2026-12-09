using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.Library;

namespace Rise.Tests;

[TestClass]
public sealed class LibraryIndexerTests
{
    private string _root = "";

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "rise-library-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "media", "nested"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [TestMethod]
    public async Task RefreshAsync_FindsSupportedFilesRecursively()
    {
        var mediaFolder = Path.Combine(_root, "media");
        File.WriteAllText(Path.Combine(mediaFolder, "song.mp3"), "");
        File.WriteAllText(Path.Combine(mediaFolder, "nested", "clip.MKV"), "");
        File.WriteAllText(Path.Combine(mediaFolder, "notes.txt"), "");

        var indexer = CreateIndexer();
        await indexer.RefreshAsync([mediaFolder]);

        CollectionAssert.AreEquivalent(
            new[] { "clip.MKV", "song.mp3" },
            indexer.Items.Select(item => item.Name).ToArray());
        Assert.IsNotNull(indexer.LastIndexed);
    }

    [TestMethod]
    public async Task RefreshAsync_IgnoresMissingFolders()
    {
        var indexer = CreateIndexer();
        await indexer.RefreshAsync([Path.Combine(_root, "does-not-exist")]);

        Assert.AreEqual(0, indexer.Items.Count);
    }

    [TestMethod]
    public async Task LoadAsync_RestoresCachedIndex()
    {
        var mediaFolder = Path.Combine(_root, "media");
        File.WriteAllText(Path.Combine(mediaFolder, "song.mp3"), "");

        await CreateIndexer().RefreshAsync([mediaFolder]);

        var reloaded = CreateIndexer();
        await reloaded.LoadAsync();

        Assert.AreEqual(1, reloaded.Items.Count);
        Assert.AreEqual("song.mp3", reloaded.Items[0].Name);
    }

    [TestMethod]
    public async Task RefreshAsync_SkipsFilesTagLibCannotRead()
    {
        var mediaFolder = Path.Combine(_root, "media");
        File.WriteAllText(Path.Combine(mediaFolder, "astro.config.ts"), "export default {};");

        var indexer = new LibraryIndexer(
            Path.Combine(_root, "cache", "library-index.json"),
            [".ts"]);
        await indexer.RefreshAsync([mediaFolder]);

        Assert.AreEqual(0, indexer.Items.Count);
    }

    [TestMethod]
    public async Task RefreshAsync_DeduplicatesOverlappingFolders()
    {
        var mediaFolder = Path.Combine(_root, "media");
        File.WriteAllText(Path.Combine(mediaFolder, "nested", "song.mp3"), "");

        var indexer = CreateIndexer();
        await indexer.RefreshAsync([mediaFolder, Path.Combine(mediaFolder, "nested")]);

        Assert.AreEqual(1, indexer.Items.Count);
    }

    private LibraryIndexer CreateIndexer() => new(
        Path.Combine(_root, "cache", "library-index.json"),
        [".mp3", ".mkv"]);
}
