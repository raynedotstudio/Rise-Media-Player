namespace Rise.App.Player.Extensions;

// A package offered by the catalogue repo.
internal sealed record CatalogEntry(string FileName, string DownloadUrl, string Id, string Name, string Version, string? Glyph, string? IconPath);
