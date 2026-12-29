using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

/// <summary>Reads the single parts of a build out of the sections that announce them.</summary>
sealed class Fields(Names names, Character character, IReadOnlySet<string> own)
{
    const int DefaultAwakenings = 6;

    bool IsNoise(Word w) => Lexicon.IsNoise(w.Text) || own.Contains(w.Text);

    /// <summary>
    /// The names a text recommends: all of them if it is little more than names, the leading ones if it
    /// starts with a name, none if names only come up in a sentence.
    /// </summary>
    List<Hit> Named(List<Word> words, List<Hit> hits, out bool sentence)
    {
        sentence = false;
        if (hits.Count == 0) return hits;
        var taken = new List<Hit>();
        var at = 0;
        foreach (var hit in hits)
        {
            for (; at < hit.From; at++)
                if (!IsNoise(words[at]))
                {
                    sentence = taken.Count == 0;
                    return taken;
                }
            taken.Add(hit);
            at = hit.To;
        }
        return taken;
    }

    static List<string> Rest(List<Word> words, List<Hit> hits) => [.. words.Where((_, i) => !hits.Any(h => i >= h.From && i < h.To)).Select(w => w.Text)];

    public List<Pick> Picks(NameKind kind, IEnumerable<Section> sections)
    {
        var events = new List<(string? Id, string? Note)>();
        var sentences = new List<string>();
        var blocks = sections.SelectMany(s => s.Content).ToList();
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];
            var words = Words.Of(block.Text);
            var hits = names.Find(kind, words);
            var named = Named(words, hits, out var sentence);
            if (sentence) sentences.Add(hits[0].Id);
            else if (named.Count == 0)
            {
                var fresh = block.Kind == BlockKind.Image ? Enumerable.Range(at + 1, Math.Min(4, blocks.Count - at - 1)).FirstOrDefault(i => IsNew(blocks, i, at), -1) : IsNew(blocks, at) ? at : -1;
                if (fresh >= 0) events.Add((blocks[fresh].Text.Trim(), null));
                else if (block.Kind != BlockKind.Image && words.Count <= 5 && Lexicon.NoteOf(words.Select(w => w.Text)) is { } note) events.Add((null, note));
            }
            else foreach (var hit in named) events.Add((hit.Id, block.Kind == BlockKind.Image || named.Count > 1 ? null : Lexicon.NoteOf(Rest(words, hits))));
        }
        var picks = new List<Pick>();
        var before = events.Count > 0 && events[0].Id is null;
        string? waiting = null;
        var current = -1;
        foreach (var (id, note) in events)
        {
            if (id is null)
            {
                if (before) waiting = note;
                else if (current >= 0 && picks[current].Note is null) picks[current] = picks[current] with { Note = note };
                continue;
            }
            current = picks.FindIndex(p => p.Id == id);
            if (current < 0)
            {
                picks.Add(new(id));
                current = picks.Count - 1;
            }
            if (picks[current].Note is null && (note ?? waiting) is { } mine) picks[current] = picks[current] with { Note = mine };
            waiting = null;
        }
        // Only a sentence names something: take its first name.
        if (picks.Count == 0 && sentences.Count > 0) picks.Add(new(sentences[0]));
        return [.. picks.Select(p => p.Note == "" ? p with { Note = null } : p)];
    }

    /// <summary>
    /// A name the game data does not have yet: a short text that is also the name of a picture nearby and
    /// carries a mark like "best". It is kept as its own id, so the first choice of a new character is not lost.
    /// </summary>
    bool IsNew(List<Block> blocks, int at, int? picture = null)
    {
        var words = Words.Of(blocks[at].Text);
        var text = blocks[at].Text.Trim();
        if (blocks[at].Kind == BlockKind.Image || words.Count is 0 or > 7 || words.All(IsNoise) || words.All(w => names.IsElementWord(w.Text)) || names.FindStats(words, false).Count > 0) return false;
        var near = blocks.Skip(Math.Max(0, at - 4)).Take(at - Math.Max(0, at - 4)).ToList();
        return (picture is { } p ? [blocks[p]] : near).Any(b => b.Kind == BlockKind.Image && b.Text.StartsWith(text, StringComparison.OrdinalIgnoreCase) && (b.Text.Length == text.Length || b.Text[text.Length] is ',' or '|' or ' '))
            && near.Any(b => b.Kind != BlockKind.Image && Lexicon.NoteOf(Words.Of(b.Text).Select(w => w.Text)) is not null);
    }

    public List<List<string>> Stats(IEnumerable<Section> sections, bool main)
    {
        var groups = new List<List<string>>();
        var join = false;
        foreach (var block in sections.SelectMany(s => s.Content))
        {
            if (block.Text is "/" or "=" or "or")
            {
                join = groups.Count > 0;
                continue;
            }
            var words = Words.Of(block.Text);
            var hits = Named(words, names.FindStats(words, main), out _);
            for (var i = 0; i < hits.Count; i++)
            {
                if (i > 0)
                {
                    var between = words.Skip(hits[i - 1].To).Take(hits[i].From - hits[i - 1].To + 1).ToList();
                    join = between.Any(w => w.Gap.IndexOfAny(['/', '=', '≈', '&']) >= 0) && !between.Any(w => w.Gap.Contains('>'))
                        || between.SkipLast(1).Any(w => w.Text is "or" or "and");
                }
                if (!groups.Any(g => g.Contains(hits[i].Id, StringComparer.OrdinalIgnoreCase)))
                {
                    if (join) groups[^1].Add(hits[i].Id);
                    else groups.Add([hits[i].Id]);
                }
                join = false;
            }
        }
        return groups;
    }

    public List<StatValue> Goals(IEnumerable<Section> sections)
    {
        var goals = new List<StatValue>();
        string? waiting = null;
        foreach (var block in sections.SelectMany(s => s.Content))
        {
            var words = Words.Of(block.Text);
            var hits = names.FindStats(words, false);
            if (words.Count > 14) continue;
            for (var i = 0; i < hits.Count; i++)
            {
                var number = Number(words.Skip(hits[i].To).Take((i + 1 < hits.Count ? hits[i + 1].From : words.Count) - hits[i].To));
                if (number is { } value) Set(hits[i].Id, value);
                waiting = number is null ? hits[i].Id : null;
            }
            if (hits.Count == 0 && waiting is not null && Number(words) is { } alone)
            {
                Set(waiting, alone);
                waiting = null;
            }
        }
        return goals;

        void Set(string id, double value)
        {
            if (!goals.Any(g => g.StatId == id)) goals.Add(new(id, names.Value(id, value)));
        }

        // "2,400" arrives as two words.
        static double? Number(IEnumerable<Word> words)
        {
            var list = words.SkipWhile(w => !char.IsDigit(w.Text[0])).TakeWhile((w, i) => i == 0 || w.Gap == "," && w.Text.Length == 3 && w.Text.All(char.IsDigit)).Select(w => w.Text).ToList();
            return list.Count > 0 && double.TryParse(string.Concat(list), System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        }
    }

    // How guides call the four skills when they do not use their names.
    static readonly (string[] Words, string Slot)[] SkillWords =
    [
        (["basic", "atk"], "basic"), (["normal", "atk"], "basic"), (["support", "skill"], "support"), (["redirect", "skill"], "skill"), (["esper", "skill"], "skill"), (["ultimate", "skill"], "ultimate"),
        (["basic"], "basic"), (["qte"], "support"), (["assist"], "support"), (["ultimate"], "ultimate"), (["burst"], "ultimate"), (["skill"], "skill"),
    ];

    Dictionary<string, string> SkillSlots()
    {
        var active = character.Skills.Where(s => s.Kind == SkillKind.Active).OrderBy(s => s.Order).ToList();
        var slots = new Dictionary<string, string>();
        foreach (var skill in active)
        {
            // The game's skill ids say what they are: GA_Name_Melee, _Skill, _UltraSkill, _QTE.
            var tail = skill.Id[(skill.Id.LastIndexOf('_') + 1)..].ToLowerInvariant();
            var slot = tail.StartsWith("melee") ? "basic" : tail.StartsWith("ult") ? "ultimate" : tail.StartsWith("qte") ? "support" : tail.StartsWith("skill") ? "skill" : null;
            if (slot is not null) slots.TryAdd(slot, skill.Id);
        }
        if (slots.Count < 4 && active.Count == 4) slots = new() { ["basic"] = active[0].Id, ["skill"] = active[1].Id, ["ultimate"] = active[2].Id, ["support"] = active[3].Id };
        return slots;
    }

    public List<string> Skills(IEnumerable<Section> sections)
    {
        var slots = SkillSlots();
        var order = new List<string>();
        foreach (var block in sections.SelectMany(s => s.Content))
        {
            var words = Words.Of(block.Text);
            var hits = names.Find(NameKind.Skill, words);
            if (hits.Count == 0 && block.Kind != BlockKind.Image)
                for (var i = 0; i < words.Count; i++)
                    foreach (var (name, slot) in SkillWords)
                        if (i + name.Length <= words.Count && name.Select((n, k) => words[i + k].Text == n && (k == 0 || words[i + k].Gap == "")).All(x => x))
                        {
                            if (slots.TryGetValue(slot, out var id)) hits.Add(new(NameKind.Skill, id, i, i + name.Length));
                            i += name.Length - 1;
                            break;
                        }
            foreach (var hit in Named(words, hits, out _))
                if (!order.Contains(hit.Id)) order.Add(hit.Id);
        }
        return order;
    }

    public List<int> Awakenings(IEnumerable<Section> sections)
    {
        var all = character.Awakenings.Count > 0 ? character.Awakenings.Count : DefaultAwakenings;
        foreach (var section in sections)
        {
            var single = new List<int>();
            // Where the page numbers its nodes the numbers count, names only help where it does not.
            var numbered = section.Content.Any(b => b.Kind != BlockKind.Image && Words.Of(b.Text) is { Count: > 0 } w && Node(w, 0) is not null);
            foreach (var block in section.Content)
            {
                var words = Words.Of(block.Text);
                var named = (numbered ? block.Kind == BlockKind.Image ? [] : Numbers(words) : Named(words, names.Find(NameKind.Awakening, words), out _).Select(h => int.Parse(h.Id)))
                    .Where(n => n <= all).Distinct().ToList();
                if (named.Count > 0 && section.Inline && block == section.Content[0]) return named;
                if (named.Count > 1 && named.Count < all && single.Count < 2) return named;
                if (named.Count == 1 && !single.Contains(named[0])) single.Add(named[0]);
            }
            // All of them in their natural order is the list of what exists, not advice.
            if (single.Count > 0 && (single.Count < all || !single.SequenceEqual(single.Order()))) return single;
        }
        return [];

        // "A1 Clock Out · A5 Tempered Glass": a row of numbers, each with its name behind it.
        IEnumerable<int> Numbers(List<Word> words)
        {
            var at = Enumerable.Range(0, words.Count).Where(i => Node(words, i) is not null).ToList();
            if (words.Any(w => w.Text is "is" or "are" or "if" or "but" or "without" or "take")) return [];
            if (at.Count == 0 || words.Take(at[0]).Any(w => !IsNoise(w)) || at.Append(words.Count).Zip(at.Skip(1).Append(words.Count), (a, b) => b - a).Any(n => n > 9)) return [];
            return at.Select(i => Node(words, i)!.Value);
        }

        static int? Node(List<Word> words, int i)
        {
            var w = words[i].Text;
            if (w.Length == 2 && w[0] is 'a' && char.IsDigit(w[1]) && w[1] != '0') return w[1] - '0';
            return w.Length == 1 && w[0] is >= '1' and <= '9' && i > 0 && words[i - 1].Text is "awakening" or "node" ? w[0] - '0' : null;
        }
    }

    public static string? Tier(IEnumerable<Section> sections, params string[] titles)
    {
        foreach (var block in sections.SelectMany(s => s.Content).Where(b => b.Kind != BlockKind.Image))
        {
            var words = Words.Of(block.Text);
            if (words.Count > 4) continue;
            if (TierWord(words) is { } tier) return tier;
            if (words.Count == 1 && words[0].Text is "ss" or "s" or "a" or "b" or "c" or "d") return block.Text.Trim().ToUpperInvariant();
        }
        return titles.Where(t => t.Length < 90).Select(t => TierWord(Words.Of(t))).FirstOrDefault(t => t is not null);
    }

    /// <summary>"T0.5" and the like.</summary>
    public static string? TierWord(List<Word> words) => words.Select(w => w.Text).FirstOrDefault(w => w.Length is 2 or 4 && w[0] == 't' && char.IsDigit(w[1]) && (w.Length == 2 || w[2] == '.'))?.ToUpperInvariant();

    public static List<string> Roles(IEnumerable<Section> sections) =>
        sections.SelectMany(s => s.Content).Where(b => b.Text.Length < 80).Select(b => Lexicon.RoleOf(Words.Of(b.Text))).FirstOrDefault(r => r.Count > 0) ?? [];
}
