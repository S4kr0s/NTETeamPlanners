using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace NtePlanner.Core.Web;

static partial class Dates
{
    [GeneratedRegex(@"\b(?:\d{4}-\d{2}-\d{2}|[A-Z][a-z]{2,8}\.? \d{1,2}(?:st|nd|rd|th)?,? \d{4}|\d{1,2}[ /][A-Z][a-z]{2,8}\.?[ /]\d{4})\b")]
    private static partial Regex Date();

    [GeneratedRegex("\"dateModified\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex Modified();

    /// <summary>The date the page calls "updated", else the one in its structured data.</summary>
    public static DateTime? Updated(IDocument document, List<Block> blocks)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Text.Length > 120 || !blocks[i].Text.Contains("updated", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var near in blocks.Skip(i).Take(2))
                if (Read(near.Text) is { } date) return date;
        }
        foreach (var script in document.QuerySelectorAll("script[type='application/ld+json']"))
            if (Modified().Match(script.TextContent) is { Success: true } m && DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date))
                return Sane(date);
        return null;
    }

    public static DateTime? Read(string text)
    {
        var m = Date().Match(text);
        if (!m.Success) return null;
        var plain = Regex.Replace(m.Value, @"(?<=\d)(st|nd|rd|th)|\.", "").Replace('/', ' ');
        return DateTime.TryParse(plain, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? Sane(date) : null;
    }

    static DateTime? Sane(DateTime date) => date.Year >= 2020 && date <= DateTime.UtcNow.AddDays(2) ? date.Date : null;
}
