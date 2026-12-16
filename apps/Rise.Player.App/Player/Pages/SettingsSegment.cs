using Rise.App.Player.Services;

namespace Rise.App.Player;

// A settings page shown from the token bar. Page indexes match SettingsView.ShowPage.
internal sealed record SettingsSegment(int Page, string Glyph, string LabelKey)
{
    public string Label => Strings.Get(LabelKey);
}
