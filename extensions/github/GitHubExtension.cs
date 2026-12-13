using System.Text.Json;
using System.Threading.Tasks;
using Rise.Player.Extensions;

[assembly: RiseExtension(typeof(Rise.GitHub.GitHubExtension))]

namespace Rise.GitHub;

public sealed class GitHubExtension : IRiseExtension
{
    private const string FeedbackUri = "https://github.com/raynedotstudio/rise-media-player/issues/new/choose";

    public void Initialize(IExtensionHost host)
    {
        host.Handle("github.feedbackUri", _ =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(FeedbackUri)));

        // Describes the feedback menu item and its keyboard shortcut. The host builds both from this, so it has no GitHub details of its own.
        host.Handle("github.feedbackMenu", _ =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                glyph = "\uED15",
                key = "G",
                ctrl = true,
                shift = false,
            })));
    }
}
