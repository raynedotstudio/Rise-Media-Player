using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Screenbox.Core.Helpers;

/// <summary>
/// Provides simple, culture-independent character grouping labels used by library list views.
/// </summary>
public static class MediaGroupingHelpers
{
    public const string OtherGroupSymbol = "\u2026";

    private const string SymbolGroupLabel = "#";

    public static IReadOnlyList<string> CharacterGroupLabels { get; } = BuildLabels();

    public static int MaxGroupLabelLength { get; } = CharacterGroupLabels.Max(x => x.Length);

    public static string GetCharacterGroupLabel(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return OtherGroupSymbol;
        }

        char first = char.ToUpper(name.TrimStart()[0], CultureInfo.CurrentCulture);
        if (first is >= 'A' and <= 'Z')
        {
            return first.ToString();
        }

        return SymbolGroupLabel;
    }

    private static List<string> BuildLabels()
    {
        List<string> labels = new() { SymbolGroupLabel };
        for (char c = 'A'; c <= 'Z'; c++)
        {
            labels.Add(c.ToString());
        }

        labels.Add(OtherGroupSymbol);
        return labels;
    }
}
