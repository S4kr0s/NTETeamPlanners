using System.Text.RegularExpressions;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

public sealed record FoundTiers(TierListKind Kind, string? Mode, List<Tier> Tiers, List<FoundTeam> Teams, List<string> Unknown);

/// <summary>
/// Reads tier lists out of a page: tier labels in a row ("T0", "T0.5" or "S", "A") with names of the game between them.
/// A label that comes again starts the next list, so explanations of the scale and second layouts of the same list fall apart into lists of their own.
/// </summary>
sealed partial class TierReader(Names names, Func<string, string?> characterOfLink, Func<FoundTeam, string> teamId)
{
    const int LeastEntries = 3, LeastTiers = 2;
    /// <summary>Two lists on one page that agree on this share are one list shown twice.</summary>
    const double SameShare = 0.8;

    [GeneratedRegex(@"^(?:(?<word>tier\s+)(?<n>\d(?:\.\d)?|[SABCDEF]{1,3}[+-]?)|(?<n>T\d(?:\.\d)?|S{1,3}[+-]?|[A-F][+-]?)(?<word>[\s-]*tier)?)(?:\s*[:(–—-]\s*(?<more>[^.!?]{1,40}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TierLabel();

    [GeneratedRegex(@"^[A-Z]\d{1,2}$")]
    private static partial Regex LevelLabel();

    sealed record Row(string Label, List<Block> Blocks);
    sealed record Run(string? Heading, List<Row> Rows);

    /// <summary>The tier a text stands for, as printed, or null.</summary>
    public static string? LabelOf(Block block)
    {
        if (block.Link is not null || block.Text.Length > 60) return null;
        var m = TierLabel().Match(block.Text.Trim());
        if (!m.Success) return null;
        var label = m.Groups["n"].Value;
        var said = m.Groups["word"].Success;
        // "A: ..." is a tier only where the text says so or the label is no everyday letter. Pictures need the word too.
        if (!said && (block.Kind == BlockKind.Image || label.Length == 1 && m.Groups["more"].Success && block.Kind != BlockKind.Heading || char.IsLower(label[0]))) return null;
        return char.IsDigit(label[0]) ? $"{m.Groups["word"].Value.Trim()} {label}" : label;
    }

    public List<FoundTiers> Read(Outline page)
    {
        var aboutTeams = page.Blocks.Where(b => b.Level == 1).Select(b => b.Text).Append(page.Title).Any(t => Words.Of(t).Any(w => w.Text is "team" or "teams" or "comps"));
        var found = new List<FoundTiers>();
        foreach (var run in Runs(page.Blocks))
        {
            // Without entries in several tiers it only explains the scale.
            var lists = aboutTeams && Teams(run) is { } teams ? [teams]
                : new[] { (TierListKind.Characters, NameKind.Character), (TierListKind.Arcs, NameKind.Arc), (TierListKind.Sets, NameKind.Set) }.Select(k => Entries(run, k.Item1, k.Item2)).ToList();
            var best = lists.MaxBy(l => Known(l));
            if (best is not null && Known(best) >= LeastEntries && best.Tiers.Count(t => t.Entries.Count > 0) >= LeastTiers) found.Add(best);
        }
        var result = new List<FoundTiers>();
        foreach (var list in found)
        {
            var twin = result.FindIndex(r => r.Kind == list.Kind && Same(r, list) >= SameShare);
            if (twin < 0) result.Add(list);
            else if (Detail(list) > Detail(result[twin])) result[twin] = list with { Mode = result[twin].Mode ?? list.Mode };
        }
        return [.. result.Select(r => result.Count(o => o.Kind == r.Kind) > 1 ? r : r with { Mode = null })];
    }

    static int Known(FoundTiers list) => list.Tiers.SelectMany(t => t.Entries).Select(e => e.Id).Where(id => !list.Unknown.Contains(id)).Distinct().Count();
    static int Detail(FoundTiers list) => list.Tiers.Sum(t => t.Entries.Sum(e => 4 + (e.Role is null ? 0 : 2) + (e.Note is null ? 0 : 1)));

    static double Same(FoundTiers a, FoundTiers b)
    {
        var (x, y) = (Places(a), Places(b));
        return (double)x.Intersect(y).Count() / Math.Max(1, Math.Max(x.Count, y.Count));
        static HashSet<(string, string)> Places(FoundTiers l) => [.. l.Tiers.SelectMany(t => t.Entries.Select(e => (t.Label, e.Id)))];
    }

    List<Run> Runs(List<Block> blocks)
    {
        var runs = new List<Run>();
        Run? run = null;
        string? heading = null;
        var inside = 0;
        foreach (var block in blocks)
        {
            if (LabelOf(block) is { } label)
            {
                var last = run?.Rows[^1];
                // The label twice in a row, as a sign and as a text.
                if (last is not null && last.Label == label && last.Blocks.Count == 0) continue;
                if (run is null || run.Rows.Any(r => r.Label == label))
                {
                    runs.Add(run = new(heading, []));
                    inside = 0;
                }
                run.Rows.Add(new(label, []));
                continue;
            }
            if (block.Kind == BlockKind.Heading)
            {
                // Inside a list stand names and roles. Everything else, or a bigger heading than those, begins something new.
                var topic = Lexicon.TopicOf(block.Text, false);
                var goesOn = run is not null && topic is Topic.None or Topic.Team && (inside == 0 ? block.Level > 2 : block.Level >= inside) && !block.Text.EndsWith('?');
                if (goesOn && inside == 0) inside = block.Level;
                if (!goesOn)
                {
                    run = null;
                    if (block.Level > 1) heading = block.Text;
                    continue;
                }
            }
            run?.Rows[^1].Blocks.Add(block);
        }
        return runs;
    }

    FoundTiers? Teams(Run run)
    {
        var teams = new List<FoundTeam>();
        var tiers = new List<Tier>();
        foreach (var row in run.Rows)
        {
            var here = TeamReader.Read([new(Topic.Team, "", row.Blocks)], names, characterOfLink).Select(t => t with { Tier = row.Label }).ToList();
            teams.AddRange(here);
            tiers.Add(new(row.Label, [.. here.Select(t => new TierEntry(teamId(t))).DistinctBy(e => e.Id)]));
        }
        return teams.Count >= LeastEntries ? new(TierListKind.Teams, run.Heading, tiers, teams, []) : null;
    }

    sealed class Draft(string id)
    {
        public readonly string Id = id;
        public string? Link, Group;
        public bool Pictured, Named;
        public readonly List<string> Notes = [];
    }

    FoundTiers Entries(Run run, TierListKind kind, NameKind nameKind)
    {
        var all = run.Rows.SelectMany(r => r.Blocks).ToList();
        // Where known names are links, a link to a neighbouring address is a name too, even if the catalog does not know it.
        var folders = all.Where(b => b.Link is not null && OfLink(b.Link, nameKind) is not null).Select(b => Folder(b.Link!)).GroupBy(f => f).Where(g => g.Count() >= LeastEntries).Select(g => g.Key).ToHashSet();
        var unknown = new List<string>();
        var rows = new List<(string Label, List<Draft> Entries)>();
        foreach (var row in run.Rows)
        {
            var entries = new List<Draft>();
            string? group = null;
            var fresh = false;
            foreach (var block in row.Blocks)
            {
                var id = block.Link is null ? null : OfLink(block.Link, nameKind);
                if (id is null && block.Link is not null && folders.Contains(Folder(block.Link)) && NameOf(block.Link) is { } stranger) unknown.Add(id = stranger);
                if (id is not null)
                {
                    var last = entries.LastOrDefault();
                    var picture = block.Kind == BlockKind.Image && names.Find(nameKind, Words.Of(block.Text)).Any(h => h.Id == id);
                    if (last is null || last.Id != id || last.Link != block.Link || picture && last.Named || fresh) entries.Add(last = new(id) { Link = block.Link, Group = group });
                    last.Named |= last.Pictured && block.Kind != BlockKind.Image;
                    last.Pictured |= picture;
                    fresh = false;
                    if (block.Kind != BlockKind.Image && NoteOf(block.Text, nameKind) is { } note && Words.Key(note) != Words.Key(id) && !last.Notes.Contains(note)) last.Notes.Add(note);
                    continue;
                }
                if (block.Link is not null) continue;
                var listed = Listed(block, nameKind, folders.Count > 0, unknown);
                if (listed.Count > 0)
                {
                    foreach (var (name, note) in listed)
                    {
                        var last = entries.LastOrDefault();
                        if (last is null || last.Id != name || listed.Count > 1 || fresh) entries.Add(last = new(name) { Group = group });
                        if (note is not null) last.Notes.Add(note);
                    }
                    fresh = false;
                }
                else if (LevelLabel().IsMatch(block.Text) && entries.Count > 0 && !fresh) entries[^1].Notes.Add(block.Text);
                else if (block.Kind != BlockKind.Image && Words.Of(block.Text) is { Count: > 0 and <= 4 } words && block.Text.Length <= 24 && !words.All(w => names.IsElementWord(w.Text)))
                {
                    group = words is [{ Text: "none" or "empty" }] ? null : block.Text;
                    fresh = true;
                }
            }
            rows.Add((row.Label, entries));
        }
        // A role, or a label that comes back in other tiers, is a column. A label seen once describes its tier ("Meta").
        var groups = rows.SelectMany(r => r.Entries.Select(e => (r.Label, e.Group))).Where(g => g.Group is not null).Distinct().GroupBy(g => g.Group!).ToDictionary(g => g.Key, g => g.Count());
        string? RoleOf(string? group) => group is not null && (groups[group] > 1 || Lexicon.RoleOf(Words.Of(group)).Count > 0) ? group : null;
        return new(kind, run.Heading, [.. rows.Select(r => new Tier(r.Label, [.. r.Entries.Select(e => new TierEntry(e.Id, RoleOf(e.Group), e.Notes.Count > 0 ? string.Join(" · ", e.Notes) : null)).Distinct()]))], [], [.. unknown.Distinct()]);
    }

    /// <summary>Names in a text that is nothing but names: "Mira Vale, Corvin (A6) · Juno".</summary>
    List<(string Id, string? Note)> Listed(Block block, NameKind kind, bool linked, List<string> unknown)
    {
        var parts = block.Text.Split([',', '·', '•', '|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // A name with a comma in it.
        if (parts.Length > 1 && names.IsName(kind, block.Text)) parts = [block.Text];
        var result = new List<(string, string?)>();
        var strangers = new List<string>();
        foreach (var part in parts)
        {
            var open = part.IndexOf('(');
            var name = (open > 0 ? part[..open] : part).Trim();
            var note = open > 0 ? part[(open + 1)..].Trim(' ', ')') : null;
            var words = Words.Of(name);
            // "Chaos" alone in a text is the element of the entry before it, unless it is a picture or one of several names.
            if (parts.Length == 1 && names.IsElement(name) && (block.Kind != BlockKind.Image || linked)) return [];
            var hits = names.Find(kind, words);
            if (hits is [{ From: 0 } hit] && (hit.To == words.Count || block.Kind == BlockKind.Image && words.Skip(hit.To).All(w => Lexicon.IsNoise(w.Text) || w.Text is "portrait" or "image"))) result.Add((hit.Id, note is { Length: > 0 and <= 16 } ? note : null));
            else
            {
                strangers.Add(name);
                result.Add((name, null));
            }
        }
        if (result.Count == strangers.Count || strangers.Count > 0 && (result.Count <= 2 * strangers.Count || strangers.Any(s => s.Length > 40 || Words.Of(s).Count > 7))) return [];
        unknown.AddRange(strangers);
        return result;
    }

    /// <summary>A short label next to a name. The name itself, its element and sentences are none.</summary>
    string? NoteOf(string text, NameKind kind)
    {
        var words = Words.Of(text);
        return words.Count is 0 or > 2 || text.Length > 16 || names.Find(kind, words).Count > 0 || words.All(w => names.IsElementWord(w.Text)) || LabelOf(new(BlockKind.Text, text)) is not null ? null : text;
    }

    string? OfLink(string link, NameKind kind)
    {
        if (kind == NameKind.Character) return characterOfLink(link);
        if (Slug(link) is not { } slug) return null;
        var words = Words.Of(slug);
        return names.Find(kind, words) is [{ From: 0 } hit] && hit.To == words.Count ? hit.Id : null;
    }

    static string? Slug(string link) => Uri.TryCreate(link, UriKind.Absolute, out var url) && url.AbsolutePath.Trim('/').Split('/')[^1] is { Length: > 0 } slug ? Uri.UnescapeDataString(slug) : null;
    static string Folder(string link) => Uri.TryCreate(link, UriKind.Absolute, out var url) ? url.Host + url.AbsolutePath.TrimEnd('/')[..(url.AbsolutePath.TrimEnd('/').LastIndexOf('/') + 1)] : "";
    static string? NameOf(string link) => Slug(link) is { } slug && Words.Of(slug) is { Count: > 0 and <= 7 } all && !all.Any(w => w.Text is "tier" or "list") && all.Where(w => w.Text is not ("profile" or "skills" or "guide" or "build" or "builds")).ToList() is { Count: > 0 } words ? string.Join(' ', words.Select(w => char.ToUpperInvariant(w.Text[0]) + w.Text[1..])) : null;
}
