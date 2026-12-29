using System.Security.Cryptography;
using System.Text;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

/// <summary>Turns one page into builds and teams. Knows nothing about any site.</summary>
public sealed class PageReader(Catalog catalog, Names names)
{
    public const double LeastBuild = 0.35, LeastTeam = 0.5;

    public static HeadKind HeadKind(string text) => Lexicon.Head(text);

    /// <summary>The character a link leads to, if its last parts are nothing but a character's name and words like "build".</summary>
    public string? CharacterOfLink(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url)) return null;
        foreach (var part in url.AbsolutePath.Trim('/').Split('/').Reverse().Take(2))
        {
            var words = Words.Of(Uri.UnescapeDataString(part));
            var hits = names.Find(NameKind.Character, words);
            if (hits.Count == 1 && words.Where((_, i) => i < hits[0].From || i >= hits[0].To).All(w => Lexicon.IsNoise(w.Text) || w.Text is "guide" or "teams" or "team" or "profile" or "skills")) return hits[0].Id;
            if (words.Any(w => !Lexicon.IsNoise(w.Text))) return null;
        }
        return null;
    }

    public (List<Build> Builds, List<TeamBuild> Teams) Character(Outline page, string characterId, BuildSource source, DateTime now)
    {
        var builds = new List<Build>();
        var name = catalog.Characters.TryGetValue(characterId, out var known) ? known.Name.En : characterId;
        var own = Words.Of(name).Select(w => w.Text).ToHashSet();
        var about = names.Find(NameKind.Character, Words.Of(page.Title)).Concat(page.Blocks.Where(b => b.Level is 1 or 2).Take(3).SelectMany(b => names.Find(NameKind.Character, Words.Of(b.Text)))).Any(h => h.Id == characterId);
        var teams = Teams(page, Sections.Of(page.Blocks, own), source, now, name);
        var variants = Sections.Variants(page.Blocks, own);
        var character = known ?? new Character { Id = characterId, Name = new(characterId) };
        var mine = names.For(character);
        var fields = new Fields(mine, character, own);
        bool IsName(string text) => mine.IsName(NameKind.Skill, text);
        var shared = page.Blocks.Where((_, i) => !variants.Any(v => i >= v.From && i < v.To)).ToList();
        var all = variants.Count == 0
            ? [Read(fields, Sections.Of(page.Blocks, own, isName: IsName), null)]
            : variants.Select(v => Read(fields, Sections.Of(page.Blocks.Skip(v.From + 1).Take(v.To - v.From - 1).ToList(), own, isName: IsName), Sections.Of(shared, own, isName: IsName))).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            var variant = variants.Count > 0 ? Short(variants[i].Name) : null;
            var roles = all[i].Roles.Count > 0 ? all[i].Roles
                : variant is not null && Lexicon.RoleOf(Words.Of(variant)) is { Count: > 0 } named ? named
                : teams.SelectMany(t => t.Slots).Where(s => s.CharacterId == characterId && s.Role is not null).Select(s => s.Role!.Split(" / ").ToList()).FirstOrDefault() ?? [];
            var build = all[i] with
            {
                Id = $"{source}:{characterId}:{(variant is null ? "main" : Words.Key(variant).Replace(' ', '-'))}".ToLowerInvariant(),
                CharacterId = characterId,
                Source = source,
                Url = page.Url.ToString(),
                FetchedAt = now,
                UpdatedAt = page.Updated,
                Roles = roles,
                Name = new(variant ?? (roles.Count > 0 ? Capital(roles[0]) : "")),
                Tier = Fields.Tier(Sections.Of(page.Blocks, own).Where(s => s.Topic == Topic.Tier), [page.Title, .. page.Blocks.Where(b => b.Text.Length < 40 && names.Find(NameKind.Character, Words.Of(b.Text)).Any(h => h.Id == characterId)).Select(b => b.Text)]),
            };
            build = build with { Confidence = Math.Round(Sure(build) * (about ? 1 : 0.5), 2) };
            if (build.Confidence >= LeastBuild && !builds.Any(b => b.Id == build.Id)) builds.Add(build);
        }
        return (builds, teams);
    }

    /// <summary>A page that is about teams as a whole.</summary>
    public List<TeamBuild> Teams(Outline page, BuildSource source, DateTime now, string? about = null) =>
        Teams(page, Sections.Of(page.Blocks, about is null ? new HashSet<string>() : Words.Of(about).Select(w => w.Text).ToHashSet(), Topic.Team), source, now, about ?? page.Blocks.FirstOrDefault(b => b.Level == 1)?.Text, about is null);

    /// <summary>All tier lists on a page, the teams they rank, and names the catalog does not know.</summary>
    public (List<TierList> Lists, List<TeamBuild> Teams, List<string> Unknown) TierLists(Outline page, BuildSource source, DateTime now)
    {
        var found = new TierReader(names, CharacterOfLink, t => TeamId(source, t)).Read(page);
        var title = page.Blocks.FirstOrDefault(b => b.Level == 1)?.Text ?? page.Title;
        return (
            [.. found.Select(f => new TierList { Source = source, Url = page.Url.ToString(), Title = title, Kind = f.Kind, Mode = f.Mode, FetchedAt = now, UpdatedAt = page.Updated, Tiers = f.Tiers })],
            // An overview says less about a team than its own page, so it never wins against that.
            Merge(found.SelectMany(f => f.Teams).Select(t => new TeamBuild { Id = TeamId(source, t), Source = source, Url = page.Url.ToString(), FetchedAt = now, Name = new(t.Name ?? ""), Tier = t.Tier, Slots = t.Slots, Confidence = LeastTeam })),
            [.. found.SelectMany(f => f.Unknown).Concat(found.SelectMany(f => f.Tiers).SelectMany(t => t.Entries).Select(e => e.Id).Where(id => found.All(f => f.Kind == TierListKind.Characters) && !catalog.Characters.ContainsKey(id))).Distinct()]);
    }

    static string TeamId(BuildSource source, FoundTeam team)
    {
        var key = string.Join('+', team.Slots.Select(s => s.CharacterId).Order(StringComparer.OrdinalIgnoreCase));
        return $"{source}:team:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant())))[..12]}".ToLowerInvariant();
    }

    List<TeamBuild> Teams(Outline page, List<Section> sections, BuildSource source, DateTime now, string? fallback, bool teamPage = false)
    {
        var pageTier = teamPage ? Fields.Tier(sections.Where(s => s.Topic == Topic.Tier)) : null;
        var teams = new List<TeamBuild>();
        foreach (var team in TeamReader.Read(sections.Where(s => s.Topic == Topic.Team), names, CharacterOfLink))
        {
            var sure = Math.Round(0.5 + 0.35 * team.Slots.Count(s => s.Role is not null) / team.Slots.Count + (team.Name is null ? 0 : 0.15), 2);
            teams.Add(new()
            {
                Id = TeamId(source, team),
                Source = source,
                Url = page.Url.ToString(),
                FetchedAt = now,
                Name = new(TeamName(team.Name, fallback)),
                Tier = team.Tier ?? pageTier,
                Slots = team.Slots,
                Confidence = sure,
            });
        }
        return Merge(teams);
    }

    /// <summary>The same four characters are one team, wherever they are listed. The fullest entry wins, gaps are filled from the others.</summary>
    public static List<TeamBuild> Merge(IEnumerable<TeamBuild> teams) => [.. teams.GroupBy(t => t.Id).Select(same =>
    {
        var best = same.OrderByDescending(t => t.Tier is not null).ThenByDescending(t => t.Confidence).First();
        var slots = best.Slots.Select(s => s.Role is not null ? s : s with { Role = same.SelectMany(t => t.Slots).FirstOrDefault(o => o.CharacterId == s.CharacterId && o.Role is not null)?.Role }).ToList();
        return best with { Slots = slots };
    })];

    static Build Read(Fields fields, List<Section> first, List<Section>? shared)
    {
        T From<T>(Func<IEnumerable<Section>, T> read, Topic topic, Func<T, bool> empty)
        {
            var result = read(first.Where(s => s.Topic == topic));
            return empty(result) && shared is not null ? read(shared.Where(s => s.Topic == topic)) : result;
        }
        return new()
        {
            Id = "", CharacterId = "",
            Arcs = From(s => fields.Picks(NameKind.Arc, s), Topic.Arc, l => l.Count == 0),
            Sets = From(s => fields.Picks(NameKind.Set, s), Topic.Set, l => l.Count == 0),
            MainStats = [.. From(s => fields.Stats(s, true), Topic.MainStat, l => l.Count == 0).SelectMany(g => g)],
            SubStats = From(s => fields.Stats(s, false), Topic.SubStat, l => l.Count == 0),
            StatGoals = From(fields.Goals, Topic.StatGoal, l => l.Count == 0),
            SkillPriority = From(fields.Skills, Topic.Skill, l => l.Count == 0),
            Awakenings = From(fields.Awakenings, Topic.Awakening, l => l.Count == 0),
            Roles = From(Fields.Roles, Topic.Role, l => l.Count == 0),
        };
    }

    static double Sure(Build b) =>
        (b.Arcs.Count > 0 ? 0.3 : 0) + (b.Sets.Count > 0 ? 0.25 : 0) + (b.MainStats.Count > 0 ? 0.12 : 0) + (b.SubStats.Count > 1 ? 0.13 : 0)
        + (b.SkillPriority.Count > 1 ? 0.1 : 0) + (b.Awakenings.Count > 0 ? 0.1 : 0);

    /// <summary>"Temporal Nuke Team Guide — NTE" is called "Temporal Nuke". A name that says nothing ("Team 1") gets the character in front.</summary>
    string TeamName(string? name, string? about)
    {
        var own = about is null ? "" : Tidy(about);
        if (name is null || Tidy(name) is not { Length: > 0 } tidy) return Short(own);
        var words = Words.Of(tidy);
        if (own.Length > 0 && words.All(w => w.Text is "team" or "teams" or "comp" or "comps" or "composition" or "compositions" or "recommended" or "best" or "example" or "the" or "for" or "nte")) return Short(own);
        var says = words.Any(w => !Lexicon.IsNoise(w.Text) && w.Text is not ("team" or "teams" or "comp"));
        return Short(says || own.Length == 0 || own == tidy ? tidy : $"{own}: {tidy}");

        static string Tidy(string s)
        {
            s = s.Split(['—', '–', '|'])[0].Trim();
            foreach (var tail in new[] { " team guide", " guide", " team composition" })
                if (s.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) s = s[..^tail.Length].Trim();
            return s;
        }
    }

    // Names are names, not article text: a long one is cut.
    static string Short(string name) => name.Length <= 48 ? name.Trim() : name[..(name.LastIndexOf(' ', 47) is > 10 and var cut ? cut : 47)].Trim() + "…";

    static string Capital(string s) => string.Join(' ', s.Split(' ').Select(w => w is "dps" ? "DPS" : char.ToUpperInvariant(w[0]) + w[1..]));
}
