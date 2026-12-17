using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rise.App.Player;

/// <summary>
/// Resolves Apple Music song and album links to the 30-second AAC previews published by the iTunes Lookup API.
/// Apple Music itself is DRM-protected, so previews are the only directly playable audio.
/// </summary>
internal static class AppleMusicResolver
{
    private const string LookupEndpoint = "https://itunes.apple.com/lookup";
    private const string SearchEndpoint = "https://itunes.apple.com/search";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    internal static async Task<AppleMusicResolution> ResolveAsync(string url)
    {
        if (!AppleMusicLinkParser.TryGetLookupId(url, out var lookupId))
            return AppleMusicResolution.Failure("Couldn't find a song or album ID in this Apple Music link.");

        try
        {
            using var response = await Http.GetAsync($"{LookupEndpoint}?id={lookupId}&entity=song&country=us").ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return AppleMusicResolution.Failure($"The Apple Music lookup returned HTTP {(int)response.StatusCode}.");

            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var tracks = AppleMusicLinkParser.ParseTracks(json);
            return tracks.Count == 0
                ? AppleMusicResolution.Failure("Apple Music returned no playable tracks for this link.")
                : AppleMusicResolution.Success(tracks);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return AppleMusicResolution.Failure("Couldn't reach Apple Music to look up this link.");
        }
    }

    // Finds the Apple Music song that best matches a stream's title and artist. Null when there is no match.
    internal static async Task<AppleMusicTrack?> FindTrackAsync(string title, string artist)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;

        var term = Uri.EscapeDataString($"{artist} {title}".Trim());
        try
        {
            using var response = await Http.GetAsync($"{SearchEndpoint}?term={term}&entity=song&limit=5").ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return AppleMusicLinkParser.ParseTracks(json)
                .FirstOrDefault(track => AppleMusicLinkParser.IsSameSong(track, title, artist));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }
}

internal readonly record struct AppleMusicResolution(IReadOnlyList<AppleMusicTrack> Tracks, string? Error)
{
    internal static AppleMusicResolution Success(IReadOnlyList<AppleMusicTrack> tracks) => new(tracks, null);

    internal static AppleMusicResolution Failure(string error) => new(Array.Empty<AppleMusicTrack>(), error);
}
