using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

public enum DifferenceKind { NotOwned, Level, Arc, ArcLevel, Set, Module, MainStat, SubStats, GearLevel, Skill, Awakening, StatGoal, Requirement }

/// <param name="Ok">Null when the scan does not tell.</param>
/// <param name="Id">What it is about: an arc, set, gear, stat, skill or item.</param>
public sealed record Difference(DifferenceKind Kind, bool? Ok, Text Text, string? Id = null, double? Have = null, double? Want = null);

/// <param name="Wanted">Sub stats the build asks for that this piece has, most important first.</param>
/// <param name="MainStatOk">Null for modules, their main stats are fixed.</param>
public sealed record GearReport(OwnedGear Gear, double Score, List<string> Wanted, List<string> Unwanted, bool? MainStatOk);

/// <param name="WornBy">Set if another character would have to give it up.</param>
/// <param name="Instead">The worn piece it replaces, null for an empty place.</param>
public sealed record BetterGear(OwnedGear Gear, OwnedGear? Instead, double Score, double OldScore, string? WornBy);

public sealed record Comparison
{
    public List<Difference> Differences { get; init; } = [];
    public List<GearReport> Gear { get; init; } = [];
    public List<BetterGear> Better { get; init; } = [];
    public double Score { get; init; }
    public int Open => Differences.Count(d => d.Ok == false);
}

/// <summary>Holds a recommended build against what the player owns.</summary>
public static class BuildCompare
{
    /// <summary>A replacement must be this much better, or levelling it is not worth it.</summary>
    const double Margin = 1.05;

    public static Comparison Compare(Build build, Account account, Catalog catalog, string? characterId = null)
    {
        var owned = Owned(characterId ?? build.CharacterId, account, catalog);
        var id = owned?.Id ?? characterId ?? build.CharacterId;
        var character = catalog.Find(id);
        var name = character?.Name ?? new Text(id);
        var result = new List<Difference>();

        if (owned is null) result.Add(new(DifferenceKind.NotOwned, false, new($"{name.En} is not owned", $"{name.In("de")} fehlt"), id));
        else
        {
            if (build.Level is { } level) result.Add(new(DifferenceKind.Level, owned.Level <= 0 ? null : owned.Level >= level, new("Level", "Level"), id, owned.Level, level));
            foreach (var order in build.Awakenings.Order())
                result.Add(new(DifferenceKind.Awakening, owned.Awakening >= order, new($"Awakening {order}", $"Erwachen {order}"), id, owned.Awakening, order));
            CompareSkills(build, owned, character, catalog, result);
            foreach (var goal in build.StatGoals)
                result.Add(new(DifferenceKind.StatGoal, owned.Stats.TryGetValue(goal.StatId, out var value) ? value >= goal.Value : null, StatName(goal.StatId, catalog), goal.StatId,
                    owned.Stats.TryGetValue(goal.StatId, out var have) ? have : null, goal.Value));
        }

        var arc = account.Arcs.FirstOrDefault(a => a.CharacterId is not null && Same(a.CharacterId, id));
        CompareArc(build, account, arc, catalog, result);
        CompareRequirements(build, owned, account, arc, character, catalog, result);

        var worn = account.Gear.Where(g => g.CharacterId is not null && Same(g.CharacterId, id)).ToList();
        var weights = Weights(build);
        CompareSet(build, worn, catalog, result);
        CompareLayout(build, worn, catalog, result);
        var reports = worn.Select(g => Report(g, build, weights, catalog)).OrderBy(r => Kind(r.Gear, catalog)).ThenByDescending(r => r.Score).ToList();
        foreach (var r in reports)
        {
            var item = catalog.Gear.GetValueOrDefault(r.Gear.Id);
            var gearName = item?.Name ?? new Text(r.Gear.Id);
            if (r.MainStatOk is { } ok && build.MainStats.Count > 0)
                result.Add(new(DifferenceKind.MainStat, ok, Join(gearName, r.Gear.MainStats, catalog), r.Gear.InstanceId));
            if (weights.Count > 0)
                result.Add(new(DifferenceKind.SubStats, r.Wanted.Count > 0, Join(gearName, r.Wanted, catalog), r.Gear.InstanceId, r.Wanted.Count, r.Gear.SubStats.Count));
            if (build.GearLevel is { } goal)
                result.Add(new(DifferenceKind.GearLevel, r.Gear.Level >= Math.Min(goal, item?.MaxLevel ?? goal), gearName, r.Gear.InstanceId, r.Gear.Level, Math.Min(goal, item?.MaxLevel ?? goal)));
        }
        return new Comparison { Differences = result, Gear = reports, Better = Better(build, account, worn, weights, id, catalog), Score = Math.Round(reports.Sum(r => r.Score), 2) };
    }

    /// <summary>The player's character for a build. The build may be for the other form of the one they own.</summary>
    internal static OwnedCharacter? Owned(string characterId, Account account, Catalog catalog) =>
        account.Characters.FirstOrDefault(c => Same(c.Id, characterId)) ?? account.Characters.FirstOrDefault(c => Same(catalog.MainId(c.Id), catalog.MainId(characterId)));

    // --- score ---

    /// <summary>First sub stat of the build 1, then falling evenly: of four groups 1, 0.75, 0.5, 0.25.</summary>
    static Dictionary<string, double> Weights(Build build)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < build.SubStats.Count; i++)
            foreach (var stat in build.SubStats[i]) result.TryAdd(stat, (double)(build.SubStats.Count - i) / build.SubStats.Count);
        return result;
    }

    /// <summary>
    /// How well a piece fits: every wanted sub stat counts its points times its weight. A point is the amount the
    /// game itself counts as one when it rates gear (1 % CRIT Rate, 2 % CRIT DMG …), so different stats can be added.
    /// A cartridge also gets the points of its main stat at the highest level, if the build wants that main stat.
    /// </summary>
    public static double Score(OwnedGear gear, Build build, Catalog catalog) => Score(gear, build, Weights(build), catalog);

    static double Score(OwnedGear gear, Build build, Dictionary<string, double> weights, Catalog catalog)
    {
        var score = gear.SubStats.Sum(s => weights.GetValueOrDefault(s.StatId) * Points(s.StatId, s.Value, catalog));
        if (Kind(gear, catalog) == GearKind.Cartridge)
            foreach (var stat in gear.MainStats)
            {
                var rank = build.MainStats.FindIndex(m => Same(m, stat));
                if (rank < 0) continue;
                var value = catalog.Gear[gear.Id].MainStats.GetValueOrDefault(stat) is { Length: > 0 } values ? values[^1] : 0;
                score += Points(stat, value, catalog) * (build.MainStats.Count - rank) / build.MainStats.Count;
            }
        return Math.Round(score, 2);
    }

    /// <summary>A stat the game does not rate counts as one point, whatever its value.</summary>
    static double Points(string stat, double value, Catalog catalog) => catalog.Stats.GetValueOrDefault(stat)?.PointValue is > 0 and var unit && value > 0 ? value / unit : 1;

    static GearReport Report(OwnedGear gear, Build build, Dictionary<string, double> weights, Catalog catalog)
    {
        var split = gear.SubStats.Select(s => s.StatId).ToLookup(weights.ContainsKey);
        bool? mainOk = Kind(gear, catalog) == GearKind.Cartridge && gear.MainStats.Count > 0
            ? gear.MainStats.Any(m => build.MainStats.Any(w => Same(w, m))) : null;
        return new(gear, Score(gear, build, weights, catalog), [.. split[true].OrderByDescending(s => weights[s])], [.. split[false]], mainOk);
    }

    // --- parts ---

    static void CompareSkills(Build build, OwnedCharacter owned, Character? character, Catalog catalog, List<Difference> result)
    {
        foreach (var (skill, want) in build.SkillLevels)
        {
            var info = OwnSkill(skill, character, build, catalog);
            int? have = info is not null ? owned.LevelOf(info) : owned.Skills.TryGetValue(skill, out var level) ? level : null;
            result.Add(new(DifferenceKind.Skill, have is null ? null : have >= want, info?.Name ?? new Text(skill), info?.Id ?? skill, have, want));
        }
    }

    /// <summary>Both leads have the same skills under different ids. They match by their place.</summary>
    internal static Skill? OwnSkill(string id, Character? character, Build build, Catalog catalog)
    {
        if (character?.Skills.FirstOrDefault(s => Same(s.Id, id)) is { } own) return own;
        return catalog.Find(build.CharacterId)?.Skills.FirstOrDefault(s => Same(s.Id, id)) is { } other
            ? character?.Skills.FirstOrDefault(s => s.Order == other.Order) : null;
    }

    static void CompareArc(Build build, Account account, OwnedArc? arc, Catalog catalog, List<Difference> result)
    {
        if (build.Arcs.Count == 0) return;
        var rank = arc is null ? -1 : build.Arcs.FindIndex(a => Same(a.Id, arc.Id));
        // Everything better than the worn arc, or the whole list if none of it is worn.
        var better = rank < 0 ? build.Arcs : build.Arcs[..rank];
        var available = better.FirstOrDefault(p => account.Arcs.Any(a => Same(a.Id, p.Id)));
        if (rank >= 0)
            result.Add(new(DifferenceKind.Arc, rank == 0 || available is null, ArcName(arc!.Id), arc.Id, rank + 1, 1));
        if (available is not null)
        {
            var free = account.Arcs.Any(a => Same(a.Id, available.Id) && a.CharacterId is null);
            var n = ArcName(available.Id);
            result.Add(new(DifferenceKind.Arc, false, free ? new($"{n.En} is owned but not equipped", $"{n.In("de")} ist vorhanden, aber nicht angelegt")
                : new($"{n.En} is worn by another character", $"{n.In("de")} trägt ein anderer Charakter"), available.Id, null, 1));
        }
        else if (rank < 0)
        {
            var n = ArcName(build.Arcs[0].Id);
            result.Add(new(DifferenceKind.Arc, false, new($"{n.En} is not owned", $"{n.In("de")} fehlt"), build.Arcs[0].Id, null, 1));
        }
        if (arc is not null && build.ArcLevel is { } level) result.Add(new(DifferenceKind.ArcLevel, arc.Level <= 0 ? null : arc.Level >= level, ArcName(arc.Id), arc.Id, arc.Level, level));

        Text ArcName(string id) => catalog.Arcs.GetValueOrDefault(id)?.Name ?? new Text(id);
    }

    static void CompareSet(Build build, List<OwnedGear> worn, Catalog catalog, List<Difference> result)
    {
        if (build.Sets.Count == 0) return;
        var cartridge = worn.FirstOrDefault(g => Kind(g, catalog) == GearKind.Cartridge);
        var setId = cartridge is null ? null : catalog.Gear.GetValueOrDefault(cartridge.Id)?.SetId;
        var right = setId is not null && build.Sets.Any(s => Same(s.Id, setId));
        var set = catalog.Sets.GetValueOrDefault(right ? setId! : build.Sets[0].Id);
        var name = set?.Name ?? new Text(build.Sets[0].Id);
        // Modules of the set's shapes are its pieces; the cartridge decides which set it is.
        var pieces = right && set is not null ? SetPieces(set, worn, catalog) : 0;
        var full = set is { Bonuses.Count: > 0 } ? set.Bonuses.Max(b => b.Pieces) : 0;
        result.Add(new(DifferenceKind.Set, right && pieces >= full, name, set?.Id ?? build.Sets[0].Id, pieces, full));
    }

    /// <summary>Each of the set's shapes counts once.</summary>
    static int SetPieces(GearSet set, List<OwnedGear> worn, Catalog catalog) =>
        worn.Select(g => catalog.Gear.GetValueOrDefault(g.Id)?.ShapeId).Where(s => s is not null && set.ShapeIds.Contains(s, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    static void CompareLayout(Build build, List<OwnedGear> worn, Catalog catalog, List<Difference> result)
    {
        var have = worn.Where(g => Kind(g, catalog) == GearKind.Module).Select(g => Shape(g.Id, catalog)).ToList();
        foreach (var group in build.Layout.GroupBy(m => Shape(m.GearId, catalog), StringComparer.OrdinalIgnoreCase))
        {
            var count = have.Count(s => Same(s, group.Key));
            result.Add(new(DifferenceKind.Module, count >= group.Count(), catalog.Gear.GetValueOrDefault(group.First().GearId)?.Name ?? new Text(group.First().GearId), group.First().GearId, count, group.Count()));
        }
    }

    static void CompareRequirements(Build build, OwnedCharacter? owned, Account account, OwnedArc? arc, Character? character, Catalog catalog, List<Difference> result)
    {
        var arcId = arc?.Id ?? build.Arcs.FirstOrDefault()?.Id;
        var all = arcId is not null && catalog.Arcs.TryGetValue(arcId, out var info) ? info.Requirements.Select(r => (r, Id: info.Id, info.Name)).ToList() : [];
        if (character is not null)
        {
            all.AddRange(character.Skills.SelectMany(s => s.Requirements.Select(r => (r, s.Id, s.Name))));
            // Awakenings the player does not have cannot have open conditions.
            all.AddRange(character.Awakenings.Concat(character.Resonances).Where(a => a.Order <= (owned?.Awakening ?? 0)).SelectMany(a => a.Requirements.Select(r => (r, character.Id, a.Name))));
        }
        foreach (var (r, id, name) in all)
        {
            double? have = r.Kind switch
            {
                // An item that is not in the list of a scanned inventory is not owned.
                RequirementKind.HoldItem when r.ItemId is not null => account.Items.Count == 0 ? null : account.Items.GetValueOrDefault(r.ItemId),
                RequirementKind.Ascension => owned?.Ascension,
                RequirementKind.Awakening => owned?.Awakening,
                RequirementKind.Level => owned is { Level: > 0 } ? owned.Level : null,
                RequirementKind.Bond => owned?.Bond,
                RequirementKind.TycoonLevel => account.TycoonLevel,
                RequirementKind.HunterLevel => account.HunterLevel,
                _ => null,
            };
            result.Add(new(DifferenceKind.Requirement, have is null ? null : have >= r.Amount, new($"{name.En}: {r.Description.En}", $"{name.In("de")}: {r.Description.In("de")}"), r.ItemId ?? id, have, r.Amount));
        }
    }

    // --- better gear ---

    static List<BetterGear> Better(Build build, Account account, List<OwnedGear> worn, Dictionary<string, double> weights, string character, Catalog catalog)
    {
        var result = new List<BetterGear>();
        if (weights.Count == 0 && build.MainStats.Count == 0) return result;
        var others = account.Gear.Where(g => (g.CharacterId is null || !Same(g.CharacterId, character)) && catalog.Gear.ContainsKey(g.Id))
            .Select(g => (Gear: g, Score: Score(g, build, weights, catalog))).OrderByDescending(g => g.Score).ThenBy(g => g.Gear.CharacterId is null ? 0 : 1).ToList();
        var used = new HashSet<OwnedGear>(ReferenceEqualityComparer.Instance);

        // The cartridge: only of a wanted set, unless the build names none. A wanted set always beats another set.
        var cartridge = worn.FirstOrDefault(g => Kind(g, catalog) == GearKind.Cartridge);
        var cartridgeFits = cartridge is not null && InSet(cartridge);
        Offer(cartridge, cartridgeFits ? Score(cartridge!, build, weights, catalog) : 0, g => Kind(g, catalog) == GearKind.Cartridge && InSet(g));

        // Modules: one against one of the same shape, the weakest worn one first.
        var free = worn.Where(g => Kind(g, catalog) == GearKind.Module).Select(g => (Gear: g, Score: Score(g, build, weights, catalog))).OrderBy(g => g.Score).ToList();
        if (build.Layout.Count == 0)
            foreach (var (gear, score) in free) Offer(gear, score, g => IsShape(g, Shape(gear.Id, catalog)));
        else
            foreach (var place in build.Layout)
            {
                var shape = Shape(place.GearId, catalog);
                var i = free.FindIndex(f => Same(Shape(f.Gear.Id, catalog), shape));
                Offer(i < 0 ? null : free[i].Gear, i < 0 ? 0 : free[i].Score, g => IsShape(g, shape));
                if (i >= 0) free.RemoveAt(i);
            }
        return [.. result.OrderByDescending(b => b.Score - b.OldScore)];

        bool InSet(OwnedGear g) => build.Sets.Count == 0 || build.Sets.Any(s => Same(s.Id, catalog.Gear.GetValueOrDefault(g.Id)?.SetId ?? ""));
        bool IsShape(OwnedGear g, string shape) => Kind(g, catalog) == GearKind.Module && Same(Shape(g.Id, catalog), shape);
        void Offer(OwnedGear? old, double oldScore, Func<OwnedGear, bool> fits)
        {
            var best = others.FirstOrDefault(o => !used.Contains(o.Gear) && fits(o.Gear));
            if (best.Gear is null || best.Score <= oldScore * Margin) return;
            used.Add(best.Gear);
            result.Add(new(best.Gear, old, best.Score, oldScore, best.Gear.CharacterId));
        }
    }

    static GearKind? Kind(OwnedGear gear, Catalog catalog) => catalog.Gear.GetValueOrDefault(gear.Id)?.Kind;
    /// <summary>The shape counts, not the rarity: a purple module fills the same cells.</summary>
    static string Shape(string gearId, Catalog catalog) => catalog.Gear.GetValueOrDefault(gearId)?.ShapeId is { Length: > 0 } shape ? shape : gearId;
    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    static Text StatName(string id, Catalog catalog) => catalog.Stats.GetValueOrDefault(id)?.Name ?? new Text(id);
    static Text Join(Text name, List<string> stats, Catalog catalog)
    {
        var names = stats.Select(s => StatName(s, catalog)).ToList();
        return names.Count == 0 ? name : new($"{name.En}: {string.Join(", ", names.Select(n => n.En))}", $"{name.In("de")}: {string.Join(", ", names.Select(n => n.In("de")))}");
    }
}
