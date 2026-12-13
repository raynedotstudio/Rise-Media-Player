using System.Globalization;

namespace Rise.App.Player;

// Builds the mpv video filter string from the user's colour and deinterlace settings.
public static class VideoFilterChain
{
    // Adjustments are sent as an eq filter, skipping any that are zero. Deinterlacing is appended as yadif.
    public static string Build(IReadOnlyDictionary<string, double> adjustments, bool deinterlace)
    {
        var filters = new List<string>();
        var eq = string.Join(":", adjustments
            .Where(pair => pair.Value != 0)
            .Select(pair => $"{pair.Key}={pair.Value.ToString("0.00", CultureInfo.InvariantCulture)}"));
        if (eq.Length > 0) filters.Add($"eq={eq}");
        if (deinterlace) filters.Add("yadif");
        return string.Join(",", filters);
    }
}
