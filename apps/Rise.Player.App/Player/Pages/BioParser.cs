using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;

namespace Rise.App.Player;

// Turns an Apple Music biography into a paragraph. Supports <b>, <i> and <br> tags; other tags are dropped.
internal static partial class BioParser
{
    [GeneratedRegex("<(/?)(b|i|br)\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex TagPattern();

    public static Paragraph ToParagraph(string bio)
    {
        var paragraph = new Paragraph();
        var bold = false;
        var italic = false;
        var position = 0;

        foreach (Match match in TagPattern().Matches(bio))
        {
            AddRun(paragraph, bio[position..match.Index], bold, italic);
            position = match.Index + match.Length;

            var closing = match.Groups[1].Value == "/";
            switch (match.Groups[2].Value.ToLowerInvariant())
            {
                case "b": bold = !closing; break;
                case "i": italic = !closing; break;
                case "br": paragraph.Inlines.Add(new LineBreak()); break;
            }
        }

        AddRun(paragraph, bio[position..], bold, italic);
        return paragraph;
    }

    private static void AddRun(Paragraph paragraph, string text, bool bold, bool italic)
    {
        if (text.Length == 0) return;
        paragraph.Inlines.Add(new Run
        {
            Text = System.Net.WebUtility.HtmlDecode(text),
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
        });
    }
}
