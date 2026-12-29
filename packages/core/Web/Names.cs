using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

public enum NameKind { Character, Arc, Set, Stat, Skill, Awakening }

/// <summary>A name found in a text: words <see cref="From"/> up to <see cref="To"/> (not included).</summary>
public readonly record struct Hit(NameKind Kind, string Id, int From, int To);

/// <summary>
/// Finds the game's names in English texts. Everything it knows comes from the catalog; short forms and
/// spelling mistakes are handled by rules, never by a list.
/// </summary>
public sealed class Names
{
    sealed record Entry(string[] Words, string Id);

    static readonly string[] StatTails = ["bonus", "up", "increase", "boost"];
    static readonly string[] AnyElement = ["universal", "general", "all"];

    readonly Catalog catalog;
    /// <summary>A value as a page prints it, in the unit of the game data: 70 % is 0.7 there.</summary>
    public double Value(string statId, double printed) => catalog.Stats.GetValueOrDefault(statId)?.Percent == true ? Math.Round(printed / 100, 6) : printed;
    readonly Dictionary<NameKind, List<Entry>> entries = [];
    readonly Dictionary<string, List<Stat>> stats = [];
    readonly HashSet<string> usedStats;
    readonly HashSet<string> elements;

    public Names(Catalog catalog)
    {
        this.catalog = catalog;
        elements = catalog.Elements.Values.Select(e => Words.Key(e.Name.En)).Where(k => k.Length > 0).ToHashSet();
        usedStats = new(catalog.Gear.Values.SelectMany(g => g.MainStats.Keys).Concat(catalog.GameBuilds.SelectMany(b => b.MainStats.Concat(b.SubStats.SelectMany(s => s)))), StringComparer.OrdinalIgnoreCase);
        // The same name twice (a story copy of a character): the first released one stands for all.
        Fill(NameKind.Character, catalog.Characters.Values.OrderByDescending(c => c.Released).ThenBy(c => c.Id, StringComparer.Ordinal).Select(c => (c.Id, c.Name.En)), Shorten.FirstWord);
        Fill(NameKind.Arc, catalog.Arcs.Values.Select(a => (a.Id, a.Name.En)), Shorten.Parts);
        Fill(NameKind.Set, catalog.Sets.Values.Select(s => (s.Id, s.Name.En)), Shorten.Parts);
        foreach (var stat in catalog.Stats.Values)
        {
            var key = StatKey(Words.Of(stat.Name.En).Select(w => w.Text));
            if (key.Length > 0) (stats.TryGetValue(key, out var same) ? same : stats[key] = []).Add(stat);
        }
        foreach (var (key, same) in stats.ToList())
        {
            var words = key.Split(' ');
            if (words is [_, "dmg"] && AnyElement.Contains(words[0])) stats.TryAdd("dmg", same);
            // "Break" for "Break Intensity", as long as only one stat begins with it.
            if (words.Length > 1 && words[^1] is not ("dmg" or "rate") && stats.Keys.Count(k => k.Split(' ')[0] == words[0]) == 1) stats.TryAdd(words[0], same);
        }
    }

    /// <summary>Teaches names the catalog does not have yet, so a brand new character is shown by its name.</summary>
    public void AddCharacter(string name) => Add(NameKind.Character, Words.Of(name), name);

    public bool IsElement(string text) => elements.Contains(Words.Key(text));
    public bool IsElementWord(string word) => elements.Contains(word);

    public bool IsName(NameKind kind, string text) => Words.Of(text) is var words && Find(kind, words) is [var hit] && hit.From == 0 && hit.To == words.Count;

    public Names For(Character? character) => character is null ? this : new(this, character);

    Names(Names all, Character character)
    {
        (catalog, stats, usedStats, elements) = (all.catalog, all.stats, all.usedStats, all.elements);
        foreach (var (kind, list) in all.entries) entries[kind] = list;
        Fill(NameKind.Skill, character.Skills.Where(s => s.Kind == SkillKind.Active).Select(s => (s.Id, s.Name.En)), Shorten.Parts);
        Fill(NameKind.Awakening, character.Awakenings.Select(a => ($"{a.Order}", a.Name.En)), Shorten.No);
        if (character.ElementId.Length > 0 && catalog.Elements.TryGetValue(character.ElementId, out var element) && stats.TryGetValue(StatKey(Words.Of(element.Name.En + " dmg").Select(w => w.Text)), out var own))
            stats = new(stats) { ["element dmg"] = own, ["elemental dmg"] = own, ["attribute dmg"] = own };
    }

    enum Shorten { No, FirstWord, Parts }

    void Fill(NameKind kind, IEnumerable<(string Id, string Name)> names, Shorten shorten)
    {
        var list = names.Select(n => (n.Id, n.Name, Words: Words.Of(n.Name))).Where(n => n.Words.Count > 0).ToList();
        foreach (var n in list) Add(kind, n.Words, n.Id);
        var shorts = list.SelectMany(n => Shorts(n.Name, n.Words, shorten).Select(s => (Key: string.Join(' ', s), n.Id, Full: Words.Key(n.Name)))).ToList();
        foreach (var s in shorts.GroupBy(s => s.Key))
            if (s.Select(x => x.Full).Distinct().Count() == 1 && list.All(n => Words.Key(n.Name) == s.First().Full || Words.Key(n.Name) != s.Key))
                Add(kind, Words.Of(s.Key), s.First().Id);
    }

    static IEnumerable<IEnumerable<string>> Shorts(string name, List<Word> words, Shorten shorten)
    {
        if (shorten == Shorten.FirstWord && words.Count > 1) yield return [words[0].Text];
        if (shorten != Shorten.Parts) yield break;
        if (words.Count > 2 && words[0].Text is "the" or "a") yield return words.Skip(1).Select(w => w.Text);
        foreach (var part in name.Split(':', ',').Select(p => Words.Of(p)))
            if (part.Count > 1 && part.Count < words.Count) yield return part.Select(w => w.Text);
    }

    void Add(NameKind kind, List<Word> words, string id)
    {
        var list = entries.TryGetValue(kind, out var l) ? l : entries[kind] = [];
        if (words.Count > 0 && !list.Any(e => e.Words.SequenceEqual(words.Select(w => w.Text)))) list.Add(new([.. words.Select(w => w.Text)], id));
    }

    /// <summary>Names of one kind in reading order, the longest name wins.</summary>
    public List<Hit> Find(NameKind kind, List<Word> words)
    {
        var hits = new List<Hit>();
        if (!entries.TryGetValue(kind, out var list)) return hits;
        for (var i = 0; i < words.Count; i++)
        {
            Entry? best = null;
            foreach (var e in list)
                if (e.Words.Length > (best?.Words.Length ?? 0) && StartsAt(words, i, e.Words)) best = e;
            if (best is null)
            {
                // People are often misspelt inside a line ("Daffodil or Zero"); item names are too close to everyday words for that.
                if (kind == NameKind.Character && words[i].Text.Length >= 7 && Misspelt([.. list.Where(e => e.Words.Length == 1)], words[i].Text) is { } person) hits.Add(new(kind, person, i, i + 1));
                continue;
            }
            hits.Add(new(kind, best.Id, i, i + best.Words.Length));
            i += best.Words.Length - 1;
        }
        if (hits.Count == 0 && words.Count is > 0 and < 10 && Misspelt(list, string.Concat(words.Select(w => w.Text))) is { } id) hits.Add(new(kind, id, 0, words.Count));
        return hits;
    }

    static string? Misspelt(List<Entry> list, string text)
    {
        var limit = text.Length >= 14 ? 2 : text.Length >= 6 ? 1 : 0;
        if (limit == 0) return null;
        var near = list.Where(e => Words.Distance(string.Concat(e.Words), text, limit) <= limit).Select(e => e.Id).Distinct().Take(2).ToList();
        return near.Count == 1 ? near[0] : null;
    }

    static bool StartsAt(List<Word> words, int at, string[] name)
    {
        if (at + name.Length > words.Count) return false;
        for (var i = 0; i < name.Length; i++)
            if (words[at + i].Text != name[i]) return false;
        return true;
    }

    static string StatKey(IEnumerable<string> words)
    {
        var list = words.Where(w => w != "%").ToList();
        while (list.Count > 1 && StatTails.Contains(list[^1])) list.RemoveAt(list.Count - 1);
        return string.Join(' ', list);
    }

    /// <summary>Stats in reading order. "ATK%" and "ATK Bonus" mean the percent stat, "flat ATK" the plain one.</summary>
    public List<Hit> FindStats(List<Word> words, bool preferPercent)
    {
        var hits = new List<Hit>();
        var longest = stats.Keys.Count == 0 ? 0 : stats.Keys.Max(k => k.Count(c => c == ' ') + 1);
        for (var i = 0; i < words.Count; i++)
        {
            for (var n = Math.Min(longest, words.Count - i); n > 0; n--)
            {
                if (!stats.TryGetValue(string.Join(' ', words.Skip(i).Take(n).Select(w => w.Text)), out var same)) continue;
                var end = i + n;
                var percent = false;
                while (end < words.Count && words[end].Gap.Trim('(', ')') == "" && (words[end].Text == "%" || StatTails.Contains(words[end].Text)))
                {
                    percent = true;
                    end++;
                }
                var flat = i > 0 && words[i - 1].Text == "flat" || end < words.Count && words[end].Text == "flat";
                var wanted = percent || preferPercent && !flat;
                var stat = same.OrderByDescending(s => usedStats.Contains(s.Id)).ThenByDescending(s => s.Percent == wanted).ThenBy(s => s.Id.Length).ThenBy(s => s.Id, StringComparer.Ordinal).First();
                hits.Add(new(NameKind.Stat, stat.Id, i, end));
                i = end - 1;
                break;
            }
        }
        return hits;
    }
}
