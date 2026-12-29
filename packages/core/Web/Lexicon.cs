namespace NtePlanner.Core.Web;

/// <summary>What a heading or label announces.</summary>
public enum Topic
{
    /// <summary>Says nothing we know.</summary>
    None,
    /// <summary>Lists everything that exists or fits ("compatible arcs", "related builds"), so it recommends nothing.</summary>
    Ignore,
    Arc, Set, MainStat, SubStat, StatGoal, Skill, Awakening, Team, Tier, Role,
}

/// <summary>The few English words guides are built from. Words about the language, not about the game's content.</summary>
public static class Lexicon
{
    static readonly HashSet<string> Filler = [.. "best recommended recommendation recommendations suggested priority priorities order top good great optimal ideal choice choices option options pick picks ranking rankings ranked build builds nte neverness to everness alternative alternatives alternate alt other weapon weapons armor list for the a an in of and s node nodes upgrade upgrades leveling levelling level investment preferred desired overall character guide endgame how your version update updated".Split(' ')];
    static readonly HashSet<string> Catalogue = [.. "compatible related similar all faq material materials reaction reactions cycle cycles featured what which why who when where is are does do substitute substitutes rotation rotations synergy synergies works obtain farm farming calculator changelog history comment comments latest news video videos resonance resonances ascension explained cost costs next more".Split(' ')];
    // Enough on their own to end what came before, also where they are no real heading.
    static readonly HashSet<string> CatalogueLabels = [.. "compatible related reaction reactions material materials substitute substitutes rotation rotations synergy synergies faq featured resonance resonances ascension".Split(' ')];
    static readonly HashSet<string> Ordered = [.. "priority priorities order upgrade upgrades leveling levelling ranking".Split(' ')];

    static readonly Dictionary<string, Topic> Words1 = new()
    {
        ["arc"] = Topic.Arc, ["arcs"] = Topic.Arc, ["weapon"] = Topic.Arc, ["weapons"] = Topic.Arc,
        ["cartridge"] = Topic.Set, ["cartridges"] = Topic.Set, ["module"] = Topic.Set, ["modules"] = Topic.Set, ["set"] = Topic.Set, ["sets"] = Topic.Set, ["console"] = Topic.Set, ["core"] = Topic.Set, ["equipment"] = Topic.Set, ["gear"] = Topic.Set,
        ["skill"] = Topic.Skill, ["skills"] = Topic.Skill, ["talent"] = Topic.Skill, ["talents"] = Topic.Skill, ["ability"] = Topic.Skill, ["abilities"] = Topic.Skill,
        ["awakening"] = Topic.Awakening, ["awaken"] = Topic.Awakening,
        ["team"] = Topic.Team, ["teams"] = Topic.Team, ["comp"] = Topic.Team, ["comps"] = Topic.Team, ["composition"] = Topic.Team, ["compositions"] = Topic.Team, ["party"] = Topic.Team, ["lineup"] = Topic.Team,
        ["tier"] = Topic.Tier, ["rating"] = Topic.Tier, ["ratings"] = Topic.Tier, ["position"] = Topic.Tier,
        ["role"] = Topic.Role, ["roles"] = Topic.Role,
    };

    // Longer ones first: "sub dps" is not also "dps".
    static readonly (string[] Words, string Role)[] Roles =
    [
        .. new[] { "main dps", "sub dps", "burst dps", "hyper carry", "crowd control", "quick swap", "main carry" }.Select(r => (r.Split(' '), r == "hyper carry" ? "hypercarry" : r)),
        .. new[] { "dps", "hypercarry", "carry", "support", "buffer", "debuffer", "healer", "shielder", "tank", "battery", "breaker", "enabler", "driver", "flex", "defender" }.Select(r => (new[] { r }, r)),
        (["break"], "break"), (["healing"], "healer"), (["heal"], "healer"), (["shield"], "shielder"), (["buff"], "buffer"), (["supporter"], "support"), (["damage"], "dps"),
    ];

    static readonly (string[] Words, string Note)[] Notes =
    [
        (["free", "to", "play"], "free to play"), (["f2p"], "free to play"), (["free"], "free to play"),
        (["battle", "pass"], "battle pass"), (["battlepass"], "battle pass"), (["signature"], "signature"), (["budget"], "budget"),
        (["best", "in", "slot"], "best"), (["best"], "best"), (["alternative"], ""), (["alternate"], ""), (["alt"], ""), (["also", "viable"], ""), (["option"], ""),
    ];

    static readonly HashSet<string> NoteFiller = [.. "s a b rank ranked star stars tier the option choice pick set core piece pieces pc r1 r2 r3 r4 r5 e1 e2 e3 e4 e5 m1 m2 m3 m4 m5 s1 s2 s3 s4 s5 arc or overall new cartridge module weapon standard limited".Split(' ')];

    public static HeadKind Head(string text) => RoleOf(Web.Words.Of(text)) is { Count: > 0 } ? HeadKind.Role
        : TopicOf(text, strict: true) is Topic.Arc or Topic.Set or Topic.MainStat or Topic.SubStat or Topic.Skill or Topic.Awakening ? HeadKind.Field : HeadKind.Other;

    /// <param name="strict">For labels that are no real heading: every word has to be known.</param>
    /// <param name="own">Words of the page's character, which say nothing about the topic.</param>
    public static Topic TopicOf(string text, bool strict, IReadOnlySet<string>? own = null)
    {
        if (text.Length > 110 || strict && text.Length > 48) return Topic.None;
        var words = Web.Words.Of(text).Select(w => w.Text).Where(w => own is null || !own.Contains(w) && !(w.EndsWith('s') && own.Contains(w[..^1]))).ToList();
        if (words.Count == 0) return Topic.None;
        var topic = Topic.None;
        var unknown = 0;
        var catalogue = text.TrimEnd().EndsWith('?');
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var next = i + 1 < words.Count ? words[i + 1] : "";
            if (w is "main" or "sub" or "secondary" or "primary" && next is "stat" or "attribute" or "attributes")
            {
                topic = w is "main" or "primary" ? Topic.MainStat : Topic.SubStat;
                i++;
            }
            else if (w is "stat" && (next is "goal" or "goals" or "target" or "targets") || w is "target" or "goal" or "recommended" or "endgame" && next == "stat")
            {
                topic = Topic.StatGoal;
                i++;
            }
            else if (Words1.TryGetValue(w, out var t))
            {
                // "Team tier list" is about teams, "module sub stats" about sub stats.
                if (topic is Topic.None or Topic.Tier or Topic.Set) topic = t is Topic.Tier && topic != Topic.None ? topic : t;
            }
            else if (Catalogue.Contains(w)) catalogue = true;
            else if (!Filler.Contains(w) && !char.IsDigit(w[0])) unknown++;
        }
        if (topic == Topic.None) return catalogue && (!strict || unknown == 0 && words.Count <= 3 && words.Any(CatalogueLabels.Contains)) ? Topic.Ignore : Topic.None;
        if (words.Contains("other") && topic is Topic.Set or Topic.Arc && !words.Any(w => w is "option" or "options" or "choice" or "choices")) catalogue = true;
        if (catalogue) return Topic.Ignore;
        if (unknown > (strict ? 0 : 2)) return Topic.None;
        // A bare "Skill" is one of the four skills, a bare "Skills" lists them all.
        if (topic == Topic.Skill && !words.Any(Ordered.Contains)) return strict ? Topic.None : Topic.Ignore;
        return topic;
    }

    /// <summary>"Priority", "Upgrade order" and the like, without saying of what.</summary>
    public static bool IsPriority(string text) => text.Length < 40 && Web.Words.Of(text).Select(w => w.Text).ToList() is { Count: > 0 } words && words.Any(Ordered.Contains) && words.All(Filler.Contains);

    public static List<string> RoleOf(List<Word> words) => [.. RoleHits(words).Select(r => r.Role).Distinct()];

    public static List<(string Role, int From, int To)> RoleHits(List<Word> words)
    {
        var found = new List<(string, int, int)>();
        for (var i = 0; i < words.Count; i++)
            foreach (var (name, role) in Roles)
                if (i + name.Length <= words.Count && name.Select((n, k) => words[i + k].Text == n).All(x => x))
                {
                    found.Add((role, i, i + name.Length));
                    i += name.Length - 1;
                    break;
                }
        return found;
    }

    /// <summary>Our own short remark if the text is nothing but such a remark, "" for "alternative", null if it is something else.</summary>
    public static string? NoteOf(IEnumerable<string> words)
    {
        var list = words.ToList();
        string? note = null;
        for (var i = 0; i < list.Count; i++)
        {
            var hit = Notes.FirstOrDefault(n => i + n.Words.Length <= list.Count && n.Words.Select((w, k) => list[i + k] == w).All(x => x));
            if (hit.Words is null)
            {
                if (!NoteFiller.Contains(list[i]) && !char.IsDigit(list[i][0])) return null;
                continue;
            }
            if (string.IsNullOrEmpty(note)) note = hit.Note;
            i += hit.Words.Length - 1;
        }
        return note;
    }

    /// <summary>True for words that may stand around a name without making the text a sentence.</summary>
    public static bool IsNoise(string word) => NoteFiller.Contains(word) || Filler.Contains(word) || char.IsDigit(word[0]) || word is "%" or "then" or "until" or "cap" or "with" or "free" or "play" or "f2p" or "signature" or "budget" or "battle" or "pass" or "battlepass" or "bonus" or "flat" or "icon" or "only" or "also" or "viable";
}
