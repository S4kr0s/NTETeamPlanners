using System.Globalization;
using System.Text.RegularExpressions;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>
/// Finds conditions in effect texts by their wording: "for every 100,000 Fons the wearer holds, up to 10 stacks",
/// "Increasing the Tycoon Level to 25 raises the cap". Reads the English text, whose wording is the most regular.
/// </summary>
static partial class Requirements
{
    static readonly CultureInfo English = CultureInfo.InvariantCulture, German = CultureInfo.GetCultureInfo("de-DE");

    public static IEnumerable<Requirement> FromText(string text, Catalog catalog)
    {
        foreach (var sentence in Sentence().Split(text))
        {
            if (HoldWord().IsMatch(sentence))
                foreach (Match m in PerItem().Matches(sentence))
                    if (ItemAt(m.Groups["rest"].Value, catalog) is { } item)
                    {
                        var each = Number(m.Groups["n"].Value);
                        var stacks = Stacks(sentence);
                        yield return Hold(item, stacks > 0 ? each * stacks : each, stacks > 0);
                    }
            foreach (Match m in HoldAtLeast().Matches(sentence))
                if (ItemAt(m.Groups["rest"].Value, catalog) is { } item)
                    yield return Hold(item, Number(m.Groups["n"].Value) + (m.Groups["above"].Success ? 1 : 0), false);

            foreach (Match m in LevelCondition().Matches(sentence))
            {
                var kind = m.Groups["what"].Value.ToLowerInvariant() switch
                {
                    "tycoon" => RequirementKind.TycoonLevel,
                    "hunter" => RequirementKind.HunterLevel,
                    "bond" => RequirementKind.Bond,
                    "awakening" => RequirementKind.Awakening,
                    "ascension" => RequirementKind.Ascension,
                    _ => RequirementKind.Level,
                };
                yield return Of(kind, Number(m.Groups["n"].Value), Improves().IsMatch(sentence));
            }
        }
    }

    /// <summary>How often the effect adds up: "up to 10 stacks", or "by 2.5% … up to 25%".</summary>
    static long Stacks(string sentence)
    {
        if (StackCap().Match(sentence) is { Success: true } cap) return Number(cap.Groups["n"].Value);
        var step = PercentStep().Match(sentence);
        var max = PercentCap().Match(sentence);
        return step.Success && max.Success && Decimal(step) is > 0 and var each ? (long)Math.Ceiling(Decimal(max) / each) : 0;

        static decimal Decimal(Match m) => decimal.Parse(m.Groups["n"].Value.Replace(",", ""), English);
    }

    static Item? ItemAt(string rest, Catalog catalog) => catalog.Items.Values
        .Where(i => i.Name.En.Length > 2 && rest.StartsWith(i.Name.En, StringComparison.OrdinalIgnoreCase)
            && NameEnd().IsMatch(rest[i.Name.En.Length..]))
        .OrderByDescending(i => i.Name.En.Length).ThenBy(i => i.Category == ItemCategory.Currency ? 0 : 1).FirstOrDefault();

    static long Number(string s) => (long)decimal.Parse(s.Replace(",", ""), English);

    static Requirement Hold(Item item, long amount, bool forMaximum) => new(
        new Text($"{amount.ToString("#,0", English)} {item.Name.En} held{(forMaximum ? " for the full effect" : "")}",
            $"{amount.ToString("#,0", German)} {item.Name.In("de")} im Besitz{(forMaximum ? " für die volle Wirkung" : "")}"),
        RequirementKind.HoldItem, item.Id, amount, forMaximum);

    public static Requirement Of(RequirementKind kind, long amount, bool forMaximum = false)
    {
        var (en, de) = kind switch
        {
            RequirementKind.Ascension => ("Ascension", "Aufstieg"),
            RequirementKind.Awakening => ("Awakening", "Erwachen"),
            RequirementKind.TycoonLevel => ("Tycoon Level", "Tycoon-Level"),
            RequirementKind.HunterLevel => ("Hunter Level", "Jäger-Level"),
            RequirementKind.Bond => ("Bond Level", "Bindungslevel"),
            _ => ("Level", "Level"),
        };
        return new Requirement(new Text($"{en} {amount}{(forMaximum ? " for the full effect" : "")}", $"{de} {amount}{(forMaximum ? " für die volle Wirkung" : "")}"), kind, null, amount, forMaximum);
    }

    /// <summary>One entry per condition, the highest amount wins.</summary>
    public static List<Requirement> Merge(IEnumerable<Requirement> requirements) =>
        [.. requirements.GroupBy(r => (r.Kind, r.ItemId?.ToUpperInvariant(), r.ForMaximum)).Select(g => g.MaxBy(r => r.Amount)!)];

    [GeneratedRegex(@"(?<=[.;!?])\s+|\n+")] private static partial Regex Sentence();
    [GeneratedRegex(@"^s?(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex NameEnd();
    [GeneratedRegex(@"\b(hold|holds|held|holding|own|owns|owned|possess|possesses|possessed|carry|carries|carried|have|has)\b", RegexOptions.IgnoreCase)] private static partial Regex HoldWord();
    [GeneratedRegex(@"\b(?:for\s+)?(?:every|each|per)\s+(?<n>\d[\d,]*)\s+(?<rest>.+)$", RegexOptions.IgnoreCase)] private static partial Regex PerItem();
    [GeneratedRegex(@"\b(?:holds?|holding|owns?|owning|possess(?:es|ing)?|carr(?:y|ies|ying)|has|have|having)\s+(?:at least|(?<above>more than|over))\s+(?<n>\d[\d,]*)\s+(?<rest>.+)$", RegexOptions.IgnoreCase)] private static partial Regex HoldAtLeast();
    [GeneratedRegex(@"\bup to\s+(?:a maximum of\s+)?(?<n>\d[\d,]*)\s+(?:stacks?|times)\b", RegexOptions.IgnoreCase)] private static partial Regex StackCap();
    [GeneratedRegex(@"\bby\s+(?<n>\d+(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase)] private static partial Regex PercentStep();
    [GeneratedRegex(@"\b(?:up to|maximum of|max(?:imum)?)\s+(?<n>\d+(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase)] private static partial Regex PercentCap();
    [GeneratedRegex(@"\b(?<what>Tycoon|Hunter|Bond|Awakening|Ascension|Character)\s+(?:Level|Lvl\.?|Lv\.?|Stage)\s+(?:is\s+|to\s+|reaches\s+|of\s+)?(?:at least\s+)?(?<n>\d+)(?!\d|\s+or\s+(?:below|lower|less))", RegexOptions.IgnoreCase)] private static partial Regex LevelCondition();
    [GeneratedRegex(@"\b(raises?|increas\w+|higher|extends?|unlocks? more)\b.*\b(cap|limit|maximum|up to|to)\b", RegexOptions.IgnoreCase)] private static partial Regex Improves();
}
