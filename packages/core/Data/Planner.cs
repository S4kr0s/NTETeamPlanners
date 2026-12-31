using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>What to reach. Everything that is not set means "as high as the game allows"; awakenings, refinement
/// and life skills only count when asked for, because they need copies or are not about fighting.</summary>
public sealed record Target
{
    public static readonly Target Max = new();

    public int? Level { get; init; }
    /// <summary>Default: what <see cref="Level"/> and the skills need.</summary>
    public int? Ascension { get; init; }
    /// <summary>For all skills without an entry in <see cref="Skills"/>.</summary>
    public int? SkillLevel { get; init; }
    public Dictionary<string, int> Skills { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int? Awakening { get; init; }
    public bool CityAbilities { get; init; }
    public int? ArcLevel { get; init; }
    public int? Refinement { get; init; }
    public int? GearLevel { get; init; }
    /// <summary>Plan for a character, an arc or gear the player does not own yet: from the very start.</summary>
    public string? CharacterId { get; init; }
    public string? ArcId { get; init; }
    public List<string> GearIds { get; init; } = [];
}

public enum PartKind { Level, Ascension, Skill, Awakening, CityAbility, ArcLevel, ArcAscension, Refinement, Gear }

/// <summary>
/// Cost of one part. <see cref="Exp"/> is not in <see cref="Cost"/>: which items give it, and so the coins for
/// using them, is decided in <see cref="Needs.Exp"/>.
/// </summary>
public sealed record NeedPart(PartKind Kind, string Id, Text Name, int From, int To, List<Cost> Cost, long Exp = 0, ItemCategory ExpCategory = ItemCategory.Other);

public sealed record ItemNeed(string ItemId, long Need, long Have)
{
    public long Missing => Math.Max(0, Need - Have);
}

/// <summary>Experience of one kind and the items to use for it. <see cref="Surplus"/> is what the last item of each part gives too much.</summary>
public sealed record ExpNeed(ItemCategory Category, long Exp, List<Cost> Items, List<Cost> UseCost, long Surplus)
{
    /// <summary>What each part takes of it. Empty for a single part.</summary>
    public List<(NeedPart Part, ExpNeed Need)> Each { get; init; } = [];
}

/// <summary>So many of a missing item can be made from lower tiers that nothing else in the plan needs.</summary>
public sealed record Craftable(string ItemId, long Count, List<Cost> From)
{
    /// <summary>What is crafted for it, lowest tier first: the tiers in between, then the item itself.</summary>
    public List<Cost> Steps { get; init; } = [];
}

public sealed record Needs
{
    public List<NeedPart> Parts { get; init; } = [];
    /// <summary>Sum of everything, experience items and coins included.</summary>
    public List<ItemNeed> Items { get; init; } = [];
    public List<ExpNeed> Exp { get; init; } = [];
    public List<Craftable> Craftable { get; init; } = [];
    /// <summary>What was left out because its current level is not known. Never counted as level 0.</summary>
    public List<Text> NotRead { get; init; } = [];
    public bool Done => Parts.Count == 0 && NotRead.Count == 0;
}

/// <summary>
/// Works out materials from owned levels to a target. Levels count as just reached: the experience already
/// collected towards the next level is not known, so the plan can be up to one level's experience too high.
/// </summary>
public static class Planner
{
    public static Needs For(OwnedCharacter? character, OwnedArc? arc, IEnumerable<OwnedGear> gear, Catalog catalog, Target target,
        IReadOnlyDictionary<string, long>? inventory = null)
    {
        var parts = new List<NeedPart>();
        var notRead = new List<Text>();
        AddCharacter(character, catalog, target, parts, notRead);
        AddArc(arc, catalog, target, parts, notRead);
        foreach (var piece in gear) AddGear(piece.Id, piece.Level, catalog, target, parts, notRead);
        foreach (var id in target.GearIds) AddGear(id, 0, catalog, target, parts, notRead);
        return Sum(parts, notRead, catalog, inventory);
    }

    /// <summary>
    /// What a character needs to its maximum, with the arc and gear it wears. From the start if it is not owned or
    /// <paramref name="fromStart"/> asks for it.
    /// </summary>
    public static Needs ToMaximum(string characterId, OwnedCharacter? owned, OwnedArc? arc, IEnumerable<OwnedGear> gear, Catalog catalog,
        NeedScope scope, IReadOnlyDictionary<string, long>? inventory = null, bool fromStart = false)
    {
        if (!scope.Arc) arc = null;
        var worn = scope.Console ? gear.ToList() : [];
        var target = new Target { CharacterId = characterId, CityAbilities = scope.CityAbilities, Awakening = scope.Awakening ? catalog.Find(characterId)?.Awakenings.Count : null };
        return fromStart || owned is null
            ? For(null, null, [], catalog, target with { ArcId = arc?.Id, GearIds = [.. worn.Select(g => g.Id)] }, inventory)
            : For(owned, arc, worn, catalog, target, inventory);
    }

    /// <summary>
    /// What a build still needs: for the form of the character the player owns, with that form's skills, and for the
    /// arc and gear it wears. A character that is not owned is planned from the start.
    /// </summary>
    public static Needs ForBuild(Build build, Account account, Catalog catalog, string? characterId = null)
    {
        var owned = BuildCompare.Owned(characterId ?? build.CharacterId, account, catalog);
        var id = owned?.Id ?? characterId ?? build.CharacterId;
        var character = catalog.Find(id);
        var target = new Target
        {
            CharacterId = id, Level = build.Level, ArcLevel = build.ArcLevel, GearLevel = build.GearLevel,
            Awakening = build.Awakenings.Count == 0 ? null : build.Awakenings.Max(),
        };
        foreach (var (skill, level) in build.SkillLevels) target.Skills[BuildCompare.OwnSkill(skill, character, build, catalog)?.Id ?? skill] = level;
        return For(owned, account.Arcs.FirstOrDefault(a => Wears(a.CharacterId)), account.Gear.Where(g => Wears(g.CharacterId)), catalog, target, account.Items);

        bool Wears(string? wearer) => id.Equals(wearer, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One shopping list for several plans, for example a whole team.</summary>
    public static Needs Combine(IEnumerable<Needs> plans, Catalog catalog, IReadOnlyDictionary<string, long>? inventory = null)
    {
        var all = plans.ToList();
        return Sum([.. all.SelectMany(p => p.Parts)], [.. all.SelectMany(p => p.NotRead)], catalog, inventory);
    }

    static void AddCharacter(OwnedCharacter? owned, Catalog catalog, Target target, List<NeedPart> parts, List<Text> notRead)
    {
        var id = owned?.Id ?? target.CharacterId;
        if (id is null) return;
        if (catalog.Find(id) is not { } c) { notRead.Add(new Text(id)); return; }

        var skillSteps = new List<SkillStep>();
        foreach (var skill in c.Skills.Where(s => s.Steps.Count > 0))
        {
            var goal = Math.Min(target.Skills.TryGetValue(skill.Id, out var own) ? own : target.SkillLevel ?? skill.MaxLevel, skill.MaxLevel);
            var start = skill.Steps[0].ToLevel - 1;
            var level = start;
            if (owned?.LevelOf(skill) is { } known) level = known;
            else if (owned is not null)
            {
                if (goal > start) notRead.Add(Named(c.Name, skill.Name));
                continue;
            }
            var steps = skill.Steps.Where(s => s.ToLevel > level && s.ToLevel <= goal).ToList();
            if (steps.Count == 0) continue;
            skillSteps.AddRange(steps);
            parts.Add(new NeedPart(PartKind.Skill, skill.Id, skill.Name, level, goal, Total(steps.SelectMany(s => s.Cost))));
        }

        // Without its ascensions the highest level is not known, and the character would look finished.
        if (owned is { Level: <= 0 } || c.Ascensions.Count == 0) notRead.Add(Named(c.Name, new Text("Level")));
        else
        {
            var goal = Math.Min(target.Level ?? c.MaxLevel, c.MaxLevel);
            var level = owned?.Level ?? 1;
            AddLevels(PartKind.Level, c.Id, c.Name, level, goal, 1, c.LevelExpTable, ItemCategory.CharacterExp, catalog, parts, notRead);
            var stage = target.Ascension ?? Math.Max(StageFor(c.Ascensions, goal), skillSteps.Select(s => s.NeedsAscension).DefaultIfEmpty().Max());
            AddStages(PartKind.Ascension, c.Id, c.Name, c.Ascensions, owned?.Ascension ?? 0, stage, parts);
        }

        if (target.Awakening is { } awakening)
        {
            var steps = c.Awakenings.Where(a => a.Order > (owned?.Awakening ?? 0) && a.Order <= awakening).ToList();
            if (steps.Count > 0) parts.Add(new NeedPart(PartKind.Awakening, c.Id, c.Name, owned?.Awakening ?? 0, steps[^1].Order, Total(steps.SelectMany(a => a.Cost))));
        }

        if (!target.CityAbilities) return;
        foreach (var ability in c.CityAbilities.Where(a => a.Levels.Count > 0))
        {
            var level = 0;
            if (owned is not null && !owned.Skills.TryGetValue(ability.Id, out level)) { notRead.Add(Named(c.Name, ability.Name)); continue; }
            var steps = ability.Levels.Where(l => l.Level > level).ToList();
            if (steps.Count > 0) parts.Add(new NeedPart(PartKind.CityAbility, ability.Id, ability.Name, level, steps[^1].Level, Total(steps.SelectMany(s => s.Cost))));
        }
    }

    static void AddArc(OwnedArc? owned, Catalog catalog, Target target, List<NeedPart> parts, List<Text> notRead)
    {
        var id = owned?.Id ?? target.ArcId;
        if (id is null) return;
        if (!catalog.Arcs.TryGetValue(id, out var arc)) { notRead.Add(new Text(id)); return; }
        if (owned is { Level: <= 0 } || arc.Ascensions.Count == 0) notRead.Add(Named(arc.Name, new Text("Level")));
        else
        {
            var goal = Math.Min(target.ArcLevel ?? arc.MaxLevel, arc.MaxLevel);
            AddLevels(PartKind.ArcLevel, arc.Id, arc.Name, owned?.Level ?? 1, goal, 1, arc.LevelExpTable, ItemCategory.ArcExp, catalog, parts, notRead);
            AddStages(PartKind.ArcAscension, arc.Id, arc.Name, arc.Ascensions, owned?.Ascension ?? 0, StageFor(arc.Ascensions, goal), parts);
        }
        if (target.Refinement is not { } rank) return;
        if (owned is { Refinement: <= 0 }) { notRead.Add(Named(arc.Name, new Text("Refinement", "Verfeinerung"))); return; }
        var from = owned?.Refinement ?? 1;
        var ranks = arc.Refinements.Where(r => r.Rank > from && r.Rank <= rank).ToList();
        if (ranks.Count > 0) parts.Add(new NeedPart(PartKind.Refinement, arc.Id, arc.Name, from, ranks[^1].Rank, Total(ranks.SelectMany(r => r.Cost))));
    }

    static void AddGear(string id, int level, Catalog catalog, Target target, List<NeedPart> parts, List<Text> notRead)
    {
        if (!catalog.Gear.TryGetValue(id, out var item)) { notRead.Add(new Text(id)); return; }
        AddLevels(PartKind.Gear, item.Id, item.Name, level, Math.Min(target.GearLevel ?? item.MaxLevel, item.MaxLevel), 0, item.ExpTable, ItemCategory.GearExp, catalog, parts, notRead);
    }

    static void AddLevels(PartKind kind, string id, Text name, int from, int to, int first, string expTable, ItemCategory category, Catalog catalog, List<NeedPart> parts, List<Text> notRead)
    {
        if (from >= to) return;
        // A table that is missing or too short would make the plan too cheap without telling.
        if (!catalog.ExpTables.TryGetValue(expTable, out var steps) || steps.Length < to - first) { notRead.Add(Named(name, new Text("EXP", "EP"))); return; }
        parts.Add(new NeedPart(kind, id, name, from, to, [], steps[(from - first)..(to - first)].Sum(e => (long)e), category));
    }

    static void AddStages(PartKind kind, string id, Text name, List<Ascension> stages, int from, int to, List<NeedPart> parts)
    {
        var steps = stages.Where(a => a.Stage > from && a.Stage <= to).ToList();
        if (steps.Count > 0) parts.Add(new NeedPart(kind, id, name, from, steps[^1].Stage, Total(steps.SelectMany(a => a.Cost))));
    }

    static int StageFor(List<Ascension> stages, int level) => stages.Where(a => a.MaxLevel >= level).Select(a => a.Stage).DefaultIfEmpty(stages.Count == 0 ? 0 : stages.Max(a => a.Stage)).Min();

    static Text Named(Text owner, Text part) => new($"{owner.En}: {part.En}", $"{owner.In("de")}: {part.In("de")}");

    static List<Cost> Total(IEnumerable<Cost> costs) =>
        [.. costs.GroupBy(c => c.ItemId, StringComparer.OrdinalIgnoreCase).Select(g => new Cost(g.Key, g.Sum(c => c.Count)))];

    static Needs Sum(List<NeedPart> parts, List<Text> notRead, Catalog catalog, IReadOnlyDictionary<string, long>? inventory)
    {
        // The account's ids can come in another letter case than the catalog's.
        var have = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (item, count) in inventory ?? new Dictionary<string, long>()) have[item] = have.GetValueOrDefault(item) + count;

        var exp = parts.Where(p => p.Exp > 0).GroupBy(p => p.ExpCategory).Select(g => ExpOf(g.Key, g, catalog, have)).ToList();
        foreach (var e in exp.Where(e => e.Items.Count == 0))
            notRead.Add(new Text($"Items for {e.Exp:#,0} EXP", $"Gegenstände für {e.Exp:#,0} EP"));
        var items = Total(parts.SelectMany(p => p.Cost).Concat(exp.SelectMany(e => e.Items)).Concat(exp.SelectMany(e => e.UseCost)))
            .Select(c => new ItemNeed(c.ItemId, c.Count, have.GetValueOrDefault(c.ItemId)))
            .OrderBy(n => catalog.Items.GetValueOrDefault(n.ItemId)?.Category ?? ItemCategory.Other)
            .ThenBy(n => catalog.Items.GetValueOrDefault(n.ItemId)?.SortOrder ?? int.MaxValue).ToList();
        return new Needs { Parts = parts, Items = items, Exp = exp, NotRead = notRead, Craftable = Craft(items, catalog, have) };
    }

    /// <summary>What one character, arc or module gets too much is lost for the others, so each part gets whole items. They share the inventory.</summary>
    static ExpNeed ExpOf(ItemCategory category, IEnumerable<NeedPart> parts, Catalog catalog, Dictionary<string, long> have)
    {
        var kinds = ExpKinds(category, catalog);
        var left = new Dictionary<string, long>(have, StringComparer.OrdinalIgnoreCase);
        var each = new List<(NeedPart Part, ExpNeed Need)>();
        foreach (var part in parts)
        {
            var need = ExpItems(part.Exp, category, kinds, left);
            foreach (var item in need.Items) left[item.ItemId] = Math.Max(0, left.GetValueOrDefault(item.ItemId) - item.Count);
            each.Add((part, need));
        }
        return new ExpNeed(category, each.Sum(e => e.Need.Exp), Total(each.SelectMany(e => e.Need.Items)), Total(each.SelectMany(e => e.Need.UseCost)), each.Sum(e => e.Need.Surplus)) { Each = each };
    }

    internal static List<Item> ExpKinds(ItemCategory category, Catalog catalog) =>
        [.. catalog.Items.Values.Where(i => i.Category == category && i.Exp > 0).OrderByDescending(i => i.Exp)];

    /// <summary>
    /// Items for one character, arc or module. Owned ones first, so that as little as possible is wasted. Only when
    /// they are used up the rest comes from new ones: the largest kind, then smaller ones for what is left.
    /// </summary>
    public static ExpNeed ExpItems(long exp, ItemCategory category, Catalog catalog, IReadOnlyDictionary<string, long> have) =>
        ExpItems(exp, category, ExpKinds(category, catalog), have);

    static ExpNeed ExpItems(long exp, ItemCategory category, List<Item> kinds, IReadOnlyDictionary<string, long> have)
    {
        var use = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var rest = exp;
        if (kinds.Count > 0)
        {
            foreach (var kind in kinds) Take(kind, Math.Min(have.GetValueOrDefault(kind.Id), rest / kind.Exp));
            // One more owned item covers the rest: the smallest there is. It can make smaller ones needless.
            if (rest > 0 && kinds.LastOrDefault(k => have.GetValueOrDefault(k.Id) > use.GetValueOrDefault(k.Id)) is { } last)
            {
                Take(last, 1);
                foreach (var kind in kinds) Take(kind, -Math.Min(use.GetValueOrDefault(kind.Id), -rest / kind.Exp));
            }
            foreach (var kind in kinds) Take(kind, Math.Max(0, rest) / kind.Exp);
            if (rest > 0) Take(kinds[^1], 1);
        }
        var items = kinds.Where(k => use.GetValueOrDefault(k.Id) > 0).ToList();
        return new ExpNeed(category, exp, [.. items.Select(k => new Cost(k.Id, use[k.Id]))],
            Total(items.SelectMany(k => k.UseCost.Select(c => c with { Count = c.Count * use[k.Id] }))), Math.Max(0, -rest));

        void Take(Item kind, long count)
        {
            if (count == 0) return;
            use[kind.Id] = use.GetValueOrDefault(kind.Id) + count;
            rest -= count * kind.Exp;
        }
    }

    internal static List<Craftable> Craft(List<ItemNeed> items, Catalog catalog, Dictionary<string, long> have)
    {
        var spare = new Dictionary<string, long>(have, StringComparer.OrdinalIgnoreCase);
        foreach (var n in items) spare[n.ItemId] = n.Have - n.Need;
        var recipes = catalog.Recipes.DistinctBy(r => r.ItemId, StringComparer.OrdinalIgnoreCase).ToDictionary(r => r.ItemId, StringComparer.OrdinalIgnoreCase);
        var result = new List<Craftable>();
        // Lower tiers first, so that what they need is not given away to higher ones.
        foreach (var n in items.Where(n => n.Missing > 0 && recipes.ContainsKey(n.ItemId)).OrderBy(n => Depth(n.ItemId, [])))
        {
            // The largest number that can be made: all that is missing, or found by halving.
            var plan = Make(n.ItemId, n.Missing);
            var (made, tooMany) = plan is null ? (0, n.Missing) : (n.Missing, n.Missing + 1);
            while (tooMany - made > 1)
            {
                var middle = made + (tooMany - made) / 2;
                if (Make(n.ItemId, middle) is { } enough) (made, plan) = (middle, enough);
                else tooMany = middle;
            }
            if (made == 0 || plan is not { } p) continue;
            foreach (var (item, count) in p.Used.Where(u => !IsCurrency(u.Key))) spare[item] = spare.GetValueOrDefault(item) - count;
            result.Add(new Craftable(n.ItemId, made, [.. p.Used.Select(u => new Cost(u.Key, u.Value))]) { Steps = Total(p.Steps) });
        }
        return result;

        int Depth(string item, HashSet<string> seen) => seen.Add(item) && recipes.TryGetValue(item, out var r) ? 1 + r.From.Max(f => Depth(f.ItemId, seen)) : 0;
        // Coins are part of the price, but being short of them does not make the materials useless.
        bool IsCurrency(string item) => catalog.Items.GetValueOrDefault(item)?.Category == ItemCategory.Currency;

        // What making so many takes from the spare items and what is made on the way, null if they are not enough.
        (Dictionary<string, long> Used, List<Cost> Steps)? Make(string item, long count)
        {
            var steps = new List<Cost>();
            var used = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            return Add(item, count, []) ? (used, steps) : null;

            bool Add(string item, long count, HashSet<string> above)
            {
                if (!recipes.TryGetValue(item, out var recipe) || !above.Add(item)) return false;
                foreach (var part in recipe.From)
                {
                    var needed = part.Count * count;
                    var direct = IsCurrency(part.ItemId) ? needed : Math.Clamp(spare.GetValueOrDefault(part.ItemId) - used.GetValueOrDefault(part.ItemId), 0, needed);
                    if (direct > 0) used[part.ItemId] = used.GetValueOrDefault(part.ItemId) + direct;
                    if (needed > direct && !Add(part.ItemId, needed - direct, above)) return false;
                }
                above.Remove(item);
                steps.Add(new Cost(item, count));
                return true;
            }
        }
    }
}
