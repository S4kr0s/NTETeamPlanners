using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

public sealed record FoundTeam(string? Name, string? Tier, List<TeamSlot> Slots);

/// <summary>Reads teams out of a run of blocks: who stands next to whom, with which role, and who can replace them.</summary>
sealed class TeamReader(Names names, Func<string, string?> characterOfLink)
{
    const int Full = 4, Least = 3;

    sealed class Draft
    {
        public string? Name;
        public string? Tier;
        public bool Numbered;
        public readonly List<(string Id, List<string> Others)> Slots = [];
        /// <summary>Order of characters (slot number) and roles (-1), to see whether roles stand before or after their character.</summary>
        public readonly List<(int Slot, string Role)> Order = [];
        public int Current = -1;
        public int Find(string id) => Slots.FindIndex(s => s.Id == id || s.Others.Contains(id));
    }

    readonly List<FoundTeam> found = [];
    Draft draft = new();
    string? tier, heading, title;
    readonly List<string> nextRoles = [];
    bool number, or;

    public static List<FoundTeam> Read(IEnumerable<Section> sections, Names names, Func<string, string?> characterOfLink)
    {
        var reader = new TeamReader(names, characterOfLink);
        foreach (var section in sections)
        {
            reader.Section(section.Content);
            reader.Close();
            reader.heading = reader.title = null;
        }
        return reader.found;
    }

    void Section(List<Block> blocks)
    {
        // Where the page links or pictures its characters, a bare text with a name in it is a team name.
        var linked = blocks.Count(b => b.Link is not null && characterOfLink(b.Link) is not null || b.Kind == BlockKind.Image && Portrait(b) is not null) >= Least;
        foreach (var block in blocks) Read(block, linked);
    }

    string? Portrait(Block image)
    {
        if (names.IsElement(image.Text)) return null;
        var words = Words.Of(image.Text);
        var hits = names.Find(NameKind.Character, words);
        return hits.Count > 0 && hits[0].From == 0 && !(words.Count > 1 && names.IsElementWord(words[0].Text) && words[1].Text is "icon" or "element") ? hits[0].Id : null;
    }

    void Read(Block block, bool linked)
    {
        var words = Words.Of(block.Text);
        var owner = block.Link is null ? null : characterOfLink(block.Link);
        if (block.Kind == BlockKind.Image)
        {
            var hits = names.Find(NameKind.Character, words);
            // Inside a character's link an "Chaos" picture is the element of that character, not the character Chaos.
            if (owner is not null && hits.Any(h => h.Id == owner)) Character(owner, [], null);
            else if (owner is null && Portrait(block) is { } id) Character(id, [], null);
            return;
        }
        if (words.Count == 0) return;
        if (words.All(w => w.Text.All(char.IsDigit) || w.Text is "or") && words.Count <= 2)
        {
            number |= char.IsDigit(words[0].Text[0]);
            or = words[^1].Text == "or";
            return;
        }
        var people = names.Find(NameKind.Character, words);
        // "Chaos DPS" is a role with its element, also where a character is called like the element. "Chaos (DPS)" is the character.
        // Behind a full team whose last member has its role, it is the title of the next team.
        var isTitle = linked && draft.Slots.Count >= Least && draft.Order[^1].Slot == -1;
        var roleStarts = Lexicon.RoleHits(words).Select(r => r.From).ToHashSet();
        if (!isTitle) people.RemoveAll(p => p.Id != owner && p.To == p.From + 1 && names.IsElementWord(words[p.From].Text) && roleStarts.Contains(p.To) && words[p.To].Gap == "");
        if (people.Count == 0)
        {
            if (words.Count <= 5 && Fields.TierWord(words) is { } t)
            {
                tier = t;
                return;
            }
            var roles = words.Count <= 6 ? Lexicon.RoleOf(words) : [];
            if (roles.Count > 0 && block.Kind != BlockKind.Heading) Role(string.Join(" / ", roles));
            else if (!words.All(w => names.IsElementWord(w.Text)) && block.Link is null) Title(block, words);
            return;
        }
        var ids = people.Select(p => p.Id).Distinct().ToList();
        var bare = words.Where((_, i) => !people.Any(p => i >= p.From && i < p.To)).ToList();
        var roleWords = Lexicon.RoleHits(words).SelectMany(r => Enumerable.Range(r.From, r.To - r.From)).ToHashSet();
        var onlyNames = words.Select((w, i) => (w, i)).All(x => people.Any(p => x.i >= p.From && x.i < p.To) || roleWords.Contains(x.i) || Lexicon.IsNoise(x.w.Text) || names.IsElementWord(x.w.Text));
        var either = bare.Any(w => w.Text == "or") || people.Skip(1).Any(p => words[p.From].Gap.Contains('/'));
        if (onlyNames && ids.Count >= Least && Line(words, people)) return;
        var last = draft.Current >= 0 ? draft.Slots[draft.Current].Id : null;
        var isPerson = onlyNames && (owner is not null ? ids.Contains(owner) : !linked || ids[0] == last && roleWords.Count == 0 && ids.Count == 1 || ids[0] == last && either) && (block.Kind != BlockKind.Heading || bare.Count == 0);
        if (!isPerson)
        {
            if (owner is null) Title(block, words);
            return;
        }
        var role = Lexicon.RoleOf(bare) is { Count: > 0 } own ? string.Join(" / ", own) : null;
        if (ids.Count > 1 && !either) foreach (var id in ids) Character(id, [], null);
        else
        {
            var first = owner ?? ids[0];
            Character(first, ids.Where(i => i != first), role);
        }
    }

    /// <summary>A whole team in one text: "A + B (Sub-DPS), C (Support)".</summary>
    bool Line(List<Word> words, List<Hit> people)
    {
        var slots = new List<TeamSlot>();
        for (var i = 0; i < people.Count; i++)
        {
            var id = people[i].Id;
            if (slots.Any(s => s.CharacterId == id || s.Alternatives.Contains(id))) continue;
            var after = words.Skip(people[i].To).Take((i + 1 < people.Count ? people[i + 1].From : words.Count) - people[i].To).ToList();
            var role = Lexicon.RoleOf(after) is { Count: > 0 } r ? string.Join(" / ", r) : null;
            var before = i == 0 ? [] : words.Skip(people[i - 1].To).Take(people[i].From - people[i - 1].To).ToList();
            if (i > 0 && (before is [{ Text: "or" }] || before.Count == 0 && words[people[i].From].Gap == "/"))
            {
                slots[^1].Alternatives.Add(id);
                if (role is not null) slots[^1] = slots[^1] with { Role = role };
            }
            else slots.Add(new(id, role, []));
        }
        if (slots.Count is < Least or > Full) return false;
        var name = heading ?? title;
        Close();
        found.Add(new(name, tier, slots));
        title = null;
        return true;
    }

    void Title(Block block, List<Word> words)
    {
        if (block.Kind == BlockKind.Heading) (heading, title) = (block.Text, null);
        else if (words.Count <= 8 && block.Text.Length <= 48 && block.Text[^1] is not ('.' or '!' or '…')) title = block.Text;
        number = or = false;
    }

    void Role(string role)
    {
        if (draft.Slots.Count >= Least && (heading ?? title) is not null) nextRoles.Add(role);
        else draft.Order.Add((-1, role));
    }

    void Character(string id, IEnumerable<string> others, string? role)
    {
        var known = draft.Find(id);
        var named = heading is not null || title is not null && (known >= 0 || draft.Slots.Count >= Full);
        var complete = draft.Slots.Count >= Least && (named || known == 0 && draft.Current != 0 && Assigned(draft).All(r => r is not null));
        if (complete || known < 0 && draft.Slots.Count >= Full && !or && !(draft.Numbered && !number))
        {
            Close();
            known = -1;
        }
        if (draft.Slots.Count == 0)
        {
            draft.Name = heading ?? title;
            draft.Numbered = number;
            draft.Order.AddRange(nextRoles.Select(r => (-1, r)));
            nextRoles.Clear();
        }
        draft.Tier = tier;
        heading = title = null;
        if (known < 0)
        {
            if (draft.Slots.Count > 0 && (or && !number || draft.Numbered && !number))
            {
                draft.Slots[^1].Others.Add(id);
                or = false;
                return;
            }
            draft.Slots.Add((id, []));
            known = draft.Slots.Count - 1;
        }
        number = or = false;
        var slot = draft.Slots[known];
        if (slot.Id == id)
        {
            foreach (var other in others)
                if (draft.Find(other) < 0) slot.Others.Add(other);
            if (known != draft.Current) draft.Order.Add((known, ""));
            draft.Current = known;
        }
        if (role is not null) draft.Order.Add((-2 - known, role));
    }

    static string?[] Assigned(Draft draft)
    {
        var roles = new string?[draft.Slots.Count];
        foreach (var (slot, role) in draft.Order.Where(o => o.Slot <= -2)) roles[-2 - slot] ??= role;
        var order = draft.Order.Where(o => o.Slot >= -1).ToList();
        // A role in front of the first character is that character's role, or a badge that repeats it.
        var given = order.Where(o => o.Slot == -1).Select(o => o.Role).ToList();
        var after = order.Count > 0 && (order[0].Slot >= 0 || order[^1].Slot == -1 || given.Count > 1 && given[0] == given[1]);
        var current = -1;
        string? waiting = null;
        foreach (var (slot, role) in order)
        {
            if (slot >= 0)
            {
                current = slot;
                if (!after && waiting is not null) roles[slot] ??= waiting;
                waiting = null;
            }
            else if (after && current >= 0) roles[current] ??= role;
            else waiting = role;
        }
        return roles;
    }

    void Close()
    {
        if (draft.Slots.Count is >= Least and <= Full)
        {
            var roles = Assigned(draft);
            found.Add(new(draft.Name, draft.Tier, [.. draft.Slots.Select((s, i) => new TeamSlot(s.Id, roles[i], s.Others))]));
        }
        draft = new();
        number = or = false;
    }
}
