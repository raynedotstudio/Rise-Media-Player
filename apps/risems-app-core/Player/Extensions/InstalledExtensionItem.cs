namespace Rise.App.Player.Extensions;

// One row in the Settings extensions list.
public sealed record InstalledExtensionItem(string Id, string Name, string Version)
{
    public string VersionText => $"Version {Version}";
}
