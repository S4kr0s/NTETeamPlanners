using System.Globalization;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.Core.Data;

/// <param name="Label">As the site prints it, or "T0.5" where several sites were averaged.</param>
/// <param name="Value">0 is the best tier, 1 the next full one.</param>
/// <param name="Averaged">The source has no tier of its own, so this is what the guides say on average.</param>
public sealed record Rank(string Label, double Value, bool Averaged)
{
    /// <summary>The step to filter by, the same for "S" and "T0".</summary>
    public string Step => Ranking.Step(Value);
}

/// <summary>Puts the tiers of all sites on one scale, for sorting and filtering.</summary>
public static class Ranking
{
    /// <summary>"T0.5" is 0.5, "S" 0, "A" 1, "A+" 0.5. Null for anything else.</summary>
    public static double? Value(string? label)
    {
        var text = label?.Trim().ToUpperInvariant() ?? "";
        if (text.StartsWith("TIER ", StringComparison.Ordinal)) text = text[5..].Trim();
        else if (text.Length > 1 && text[0] == 'T') text = text[1..];
        if (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return number;
        var shift = text.EndsWith('+') ? -0.5 : text.EndsWith('-') ? 0.5 : 0;
        text = text.TrimEnd('+', '-');
        if (text.Length > 0 && text.All(c => c == 'S')) return Math.Max(0, shift);
        return text is [>= 'A' and <= 'F'] ? text[0] - 'A' + 1 + shift : null;
    }

    public static string Step(double value) => "T" + (Math.Round(value * 2) / 2).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The site's own word on the build, else its best place for the character, else the average of the other sites.</summary>
    public static Rank? Of(Build build, IEnumerable<TierList> lists, Func<string, string, bool> same)
    {
        if (Value(build.Tier) is { } own) return new(build.Tier!, own, false);
        var places = lists.Where(l => l.Kind == TierListKind.Characters)
            .SelectMany(l => l.Tiers.Where(t => t.Entries.Any(e => same(e.Id, build.CharacterId))).Select(t => (l.Source, t.Label, Value: Value(t.Label))))
            .Where(p => p.Value is not null).GroupBy(p => p.Source).Select(g => g.MinBy(p => p.Value)).ToList();
        if (places.FirstOrDefault(p => p.Source == build.Source) is { Value: { } here } site) return new(site.Label, here, false);
        if (places.Count == 0) return null;
        var mean = places.Average(p => p.Value!.Value);
        return new(Step(mean), Math.Round(mean * 2) / 2, true);
    }
}
