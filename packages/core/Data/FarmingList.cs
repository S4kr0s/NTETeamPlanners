using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>How much of something one character needs.</summary>
public sealed record Share(string CharacterId, long Count);

public sealed record FarmingItem(string ItemId, long Need, long Have)
{
    /// <summary>Made from lower tiers for this item's own need. What is made only to go into a higher tier is in <see cref="FarmingFamily.Crafts"/>.</summary>
    public long Craftable { get; init; }
    public long FromBoxes { get; init; }
    /// <summary>Part of <see cref="Need"/>: what the suggested crafts cost. No character asks for it.</summary>
    public long Fees { get; init; }
    public long Left => Math.Max(0, Need - Have - FromBoxes - Craftable);
    public List<Share> By { get; init; } = [];
}

/// <summary>The tiers of one material, highest first, or a single item without a recipe.</summary>
public sealed record FarmingFamily(ItemCategory Category, List<FarmingItem> Items)
{
    /// <summary>What to craft, lowest tier first.</summary>
    public List<Cost> Crafts { get; init; } = [];
    public List<Cost> Fees { get; init; } = [];
    public bool Done => Items.All(i => i.Left == 0);
}

/// <summary>Experience of one kind by its value, whichever items give it.</summary>
public sealed record FarmingExp(ItemCategory Category, long Need, long Have)
{
    public long FromBoxes { get; init; }
    public long Left => Math.Max(0, Need - Have - FromBoxes);
    public List<Share> By { get; init; } = [];
    /// <summary>The items that give it, largest first, with how many are owned.</summary>
    public List<Cost> Items { get; init; } = [];
}

public sealed record BoxUse(string ItemId, long Boxes, long Count);

/// <summary>An owned box with a choice. <see cref="Choices"/> is empty if its contents are not known.</summary>
public sealed record FarmingBox(string ItemId, long Count, List<Cost> Choices)
{
    /// <summary>Which of the choices help with what is short.</summary>
    public List<string> Useful { get; init; } = [];
    public List<BoxUse> Used { get; init; } = [];
}

public sealed record FarmingPlan
{
    public List<FarmingFamily> Families { get; init; } = [];
    public List<FarmingExp> Experience { get; init; } = [];
    public List<FarmingItem> Currencies { get; init; } = [];
    /// <summary>Owned boxes that can help, and those nobody knows the contents of.</summary>
    public List<FarmingBox> Boxes { get; init; } = [];
    /// <summary>What was left out because the scan did not read it. Never counted as finished.</summary>
    public List<Text> NotRead { get; init; } = [];
    public bool NothingLeft => Families.All(f => f.Done) && Experience.All(e => e.Left == 0) && Currencies.All(c => c.Left == 0);
}

/// <summary>
/// What several characters together still need to their maximum, against one inventory. The costs come from
/// <see cref="Planner"/>; this adds who needs what, experience by value, the price of crafting and selection boxes.
/// </summary>
public static class FarmingList
{
    /// <summary>The chosen characters by their main id, each once, in the order of the account.</summary>
    public static List<string> Selected(FarmingChoice choice, IEnumerable<Build> goals, Account account, Catalog catalog) =>
        [.. (choice.Pick switch
        {
            // A character newer than the catalog counts as one of the highest rank, as everywhere in the app.
            FarmingPick.TopRank => account.Characters.Where(c => (catalog.Find(c.Id)?.Rarity ?? Rarity.Orange) == Rarity.Orange).Select(c => c.Id),
            FarmingPick.Owned => account.Characters.Select(c => c.Id),
            FarmingPick.Goals => goals.Select(b => b.CharacterId),
            _ => choice.Characters,
        }).Select(catalog.MainId).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The same choice with one character more or less.</summary>
    public static FarmingChoice Toggle(FarmingChoice choice, string characterId, IEnumerable<Build> goals, Account account, Catalog catalog)
    {
        var id = catalog.MainId(characterId);
        var chosen = Selected(choice, goals, account, catalog);
        if (chosen.RemoveAll(c => c.Equals(id, StringComparison.OrdinalIgnoreCase)) == 0) chosen.Add(id);
        return choice with { Pick = FarmingPick.Own, Characters = chosen };
    }

    public static FarmingPlan For(IEnumerable<string> characterIds, Account account, Catalog catalog, NeedScope scope, bool useBoxes = false)
    {
        var plans = new List<(string Who, Needs Needs)>();
        foreach (var id in characterIds)
        {
            var owned = BuildCompare.Owned(id, account, catalog);
            bool Wears(string? wearer) => wearer is not null && catalog.MainId(wearer).Equals(catalog.MainId(id), StringComparison.OrdinalIgnoreCase);
            plans.Add((id, Planner.ToMaximum(owned?.Id ?? id, owned, account.Arcs.FirstOrDefault(a => Wears(a.CharacterId)), account.Gear.Where(g => Wears(g.CharacterId)), catalog, scope)));
        }

        var stock = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (item, count) in account.Items) stock[item] = stock.GetValueOrDefault(item) + count;
        Needs Total(Dictionary<string, long> with) => Planner.Combine(plans.Select(p => p.Needs), catalog, with);

        var needs = Total(stock);
        var boxes = new Boxes(catalog, needs, stock);
        if (useBoxes) needs = Total(boxes.Open(Total));
        return Result(plans, needs, account, catalog, boxes);
    }

    static FarmingPlan Result(List<(string Who, Needs Needs)> plans, Needs needs, Account account, Catalog catalog, Boxes boxes)
    {
        // Who asks for what: the parts are the same objects in the single plans and in the sum.
        var shares = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
        void Add(string what, string who, long count)
        {
            if (count == 0) return;
            if (!shares.TryGetValue(what, out var by)) shares[what] = by = [];
            by[who] = by.GetValueOrDefault(who) + count;
        }
        List<Share> By(string what) => shares.TryGetValue(what, out var by) ? [.. by.Select(s => new Share(s.Key, s.Value)).OrderByDescending(s => s.Count)] : [];
        var owner = new Dictionary<NeedPart, string>(ReferenceEqualityComparer.Instance);
        foreach (var (who, plan) in plans)
            foreach (var part in plan.Parts)
            {
                owner[part] = who;
                foreach (var cost in part.Cost) Add(cost.ItemId, who, cost.Count);
            }
        foreach (var exp in needs.Exp)
            foreach (var (part, need) in exp.Each)
            {
                Add("exp " + exp.Category, owner[part], part.Exp);
                foreach (var cost in need.UseCost) Add(cost.ItemId, owner[part], cost.Count);
            }

        var craft = needs.Craftable.ToDictionary(c => c.ItemId, StringComparer.OrdinalIgnoreCase);
        var fees = needs.Craftable.SelectMany(c => c.From).Where(c => IsCurrency(c.ItemId, catalog)).GroupBy(c => c.ItemId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.Count), StringComparer.OrdinalIgnoreCase);
        var asked = needs.Items.ToDictionary(n => n.ItemId, n => n.Need, StringComparer.OrdinalIgnoreCase);

        FarmingItem Item(string id) => new(id, asked.GetValueOrDefault(id) + fees.GetValueOrDefault(id), account.Items.GetValueOrDefault(id))
            { Craftable = craft.GetValueOrDefault(id)?.Count ?? 0, FromBoxes = boxes.Given(id), Fees = fees.GetValueOrDefault(id), By = By(id) };

        return new FarmingPlan
        {
            Families = [.. Families(needs, catalog).Select(f =>
            {
                var made = f.Select(craft.GetValueOrDefault).OfType<Craftable>().ToList();
                return new FarmingFamily(CategoryOf(f[0], catalog), [.. f.Select(Item)])
                {
                    // Lowest tier first: a tier can be crafted for itself and again on the way to a higher one.
                    Crafts = [.. f.AsEnumerable().Reverse().Select(id => new Cost(id, made.SelectMany(c => c.Steps).Where(s => Same(s.ItemId, id)).Sum(s => s.Count))).Where(c => c.Count > 0)],
                    Fees = [.. made.SelectMany(c => c.From).Where(c => IsCurrency(c.ItemId, catalog)).GroupBy(c => c.ItemId, StringComparer.OrdinalIgnoreCase).Select(g => new Cost(g.Key, g.Sum(c => c.Count)))],
                };
            })],
            Experience = [.. needs.Exp.OrderBy(e => e.Category).Select(e =>
            {
                var items = Planner.ExpKinds(e.Category, catalog);
                return new FarmingExp(e.Category, e.Exp, items.Sum(i => account.Items.GetValueOrDefault(i.Id) * i.Exp))
                    { FromBoxes = items.Sum(i => boxes.Given(i.Id) * i.Exp), By = By("exp " + e.Category), Items = [.. items.Select(i => new Cost(i.Id, account.Items.GetValueOrDefault(i.Id)))] };
            })],
            Currencies = [.. needs.Items.Select(n => n.ItemId).Where(id => IsCurrency(id, catalog)).Union(fees.Keys, StringComparer.OrdinalIgnoreCase).Select(Item)],
            Boxes = boxes.Result(),
            NotRead = needs.NotRead,
        };
    }

    /// <summary>The needed materials with all tiers below them, highest first. Experience items and currencies are counted on their own.</summary>
    static List<List<string>> Families(Needs needs, Catalog catalog)
    {
        var exp = needs.Exp.SelectMany(e => e.Items).Select(i => i.ItemId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = needs.Items.Select(n => n.ItemId).Where(id => !exp.Contains(id) && !IsCurrency(id, catalog)).ToList();
        var chains = items.ToDictionary(id => id, id => Tiers(id, catalog), StringComparer.OrdinalIgnoreCase);
        var lower = chains.Values.SelectMany(c => c.Skip(1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. items.OrderBy(lower.Contains).Select(id => chains[id].Where(seen.Add).ToList()).Where(f => f.Count > 0)];
    }

    static List<string> Tiers(string item, Catalog catalog)
    {
        var tiers = new List<string>();
        void Add(string id)
        {
            if (tiers.Contains(id, StringComparer.OrdinalIgnoreCase)) return;
            tiers.Add(id);
            foreach (var part in Materials(id, catalog)) Add(part.ItemId);
        }
        Add(item);
        return tiers;
    }

    static IEnumerable<Cost> Materials(string item, Catalog catalog) =>
        catalog.Recipes.FirstOrDefault(r => Same(r.ItemId, item))?.From.Where(f => !IsCurrency(f.ItemId, catalog)) ?? [];

    static ItemCategory CategoryOf(string item, Catalog catalog) => catalog.Items.GetValueOrDefault(item)?.Category ?? ItemCategory.Other;
    static bool IsCurrency(string item, Catalog catalog) => CategoryOf(item, catalog) == ItemCategory.Currency;
    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Spends selection boxes on what is short after crafting. A box goes where most of its content is of use: straight
    /// into a shortage, or as lower tiers of which a missing one can be crafted. Boxes that would change nothing stay closed.
    /// </summary>
    sealed class Boxes
    {
        /// <summary>Things that can stand in for each other: the tiers of a material, all items for one kind of experience, or one currency.</summary>
        sealed class Pool
        {
            /// <summary>What one piece is worth, in the smallest unit: 1, 3 and 9 for three tiers, or the experience.</summary>
            public required Dictionary<string, long> Worth { get; init; }
            public required Func<Dictionary<string, long>, long> Shortage { get; init; }
            public long Short;
        }

        readonly Catalog catalog;
        readonly Dictionary<string, long> stock;
        readonly Dictionary<string, Pool> pools = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long> given = new(StringComparer.OrdinalIgnoreCase);
        readonly List<FarmingBox> boxes;

        public Boxes(Catalog catalog, Needs needs, Dictionary<string, long> stock)
        {
            this.catalog = catalog;
            this.stock = new(stock, StringComparer.OrdinalIgnoreCase);
            var asked = needs.Items.ToDictionary(n => n.ItemId, n => n.Need, StringComparer.OrdinalIgnoreCase);
            foreach (var family in Families(needs, catalog))
                Add(family.ToDictionary(id => id, id => Worth(id, []), StringComparer.OrdinalIgnoreCase), worth => with =>
                {
                    var items = family.Select(id => new ItemNeed(id, asked.GetValueOrDefault(id), with.GetValueOrDefault(id))).ToList();
                    var made = Planner.Craft(items, catalog, items.ToDictionary(i => i.ItemId, i => i.Have, StringComparer.OrdinalIgnoreCase)).ToDictionary(c => c.ItemId, c => c.Count, StringComparer.OrdinalIgnoreCase);
                    return items.Sum(i => (i.Missing - made.GetValueOrDefault(i.ItemId)) * worth[i.ItemId]);
                });
            foreach (var exp in needs.Exp)
                Add(Planner.ExpKinds(exp.Category, catalog).ToDictionary(i => i.Id, i => (long)i.Exp, StringComparer.OrdinalIgnoreCase), worth => with => Math.Max(0, exp.Exp - worth.Sum(w => w.Value * with.GetValueOrDefault(w.Key))));
            SetCurrencies(needs);
            boxes = [.. stock.Where(s => s.Value > 0).Select(s => (Item: catalog.Items.GetValueOrDefault(s.Key), Count: s.Value)).Where(b => b.Item?.Choices is not null)
                .Select(b => new FarmingBox(b.Item!.Id, b.Count, b.Item.Choices!) { Useful = [.. b.Item.Choices!.Where(c => Helps(c, long.MaxValue) is not null).Select(c => c.ItemId)] })
                .Where(b => b.Useful.Count > 0 || b.Choices.Count == 0)
                .OrderBy(b => b.Choices.Count == 0).ThenBy(b => catalog.Items[b.ItemId].SortOrder)];

            long Worth(string id, HashSet<string> above) => above.Add(id) && Materials(id, catalog).ToList() is { Count: > 0 } from ? from.Sum(f => f.Count * Worth(f.ItemId, above)) : 1;
        }

        void Add(Dictionary<string, long> worth, Func<Dictionary<string, long>, Func<Dictionary<string, long>, long>> shortage)
        {
            var pool = new Pool { Worth = worth, Shortage = shortage(worth) };
            pool.Short = pool.Shortage(stock);
            foreach (var id in worth.Keys) pools[id] = pool;
        }

        void SetCurrencies(Needs needs)
        {
            foreach (var id in needs.Items.Select(n => n.ItemId).Concat(needs.Craftable.SelectMany(c => c.From).Select(c => c.ItemId)).Where(id => IsCurrency(id, catalog)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                var need = (needs.Items.FirstOrDefault(n => Same(n.ItemId, id))?.Need ?? 0) + needs.Craftable.SelectMany(c => c.From).Where(c => Same(c.ItemId, id)).Sum(c => c.Count);
                Add(new(StringComparer.OrdinalIgnoreCase) { [id] = 1 }, _ => with => Math.Max(0, need - with.GetValueOrDefault(id)));
            }
        }

        public long Given(string item) => given.GetValueOrDefault(item);
        public List<FarmingBox> Result() => boxes;

        /// <summary>The fewest boxes with this choice that make a shortage smaller, and how much of their content that uses. Null if they do not help.</summary>
        (long Boxes, double Used)? Helps(Cost choice, long most)
        {
            if (!pools.TryGetValue(choice.ItemId, out var pool) || pool.Short == 0) return null;
            var worth = choice.Count * pool.Worth[choice.ItemId];
            var with = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in pool.Worth.Keys) with[id] = stock.GetValueOrDefault(id);
            // One piece of the highest tier is the most that can be needed to see a difference.
            var enough = (pool.Worth.Values.Max() + worth - 1) / worth;
            for (var n = 1L; n <= Math.Min(most, enough); n++)
            {
                with[choice.ItemId] += choice.Count;
                if (pool.Shortage(with) is var left && left < pool.Short) return (n, (double)(pool.Short - left) / (n * worth));
            }
            return null;
        }

        /// <summary>Assigns the boxes and returns the inventory with what they give.</summary>
        public Dictionary<string, long> Open(Func<Dictionary<string, long>, Needs> total)
        {
            // Boxes with the least choice first, they cannot help elsewhere. Coins last: what crafting costs is then known.
            var settled = false;
            foreach (var box in boxes.Where(b => b.Useful.Count > 0).OrderBy(b => b.Choices.Any(c => IsCurrency(c.ItemId, catalog))).ThenBy(b => b.Useful.Count).ToList())
            {
                if (!settled && box.Choices.Any(c => IsCurrency(c.ItemId, catalog))) { SetCurrencies(total(stock)); settled = true; }
                var used = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                for (var closed = box.Count; closed > 0;)
                {
                    var best = box.Choices.Select(c => (Choice: c, Help: Helps(c, closed))).Where(c => c.Help is not null)
                        .OrderByDescending(c => c.Help!.Value.Used).ThenBy(c => c.Help!.Value.Boxes)
                        // Then where the most of these boxes would be needed.
                        .ThenByDescending(c => (double)pools[c.Choice.ItemId].Short / (c.Choice.Count * pools[c.Choice.ItemId].Worth[c.Choice.ItemId])).FirstOrDefault();
                    if (best.Help is not { } help) break;
                    var id = best.Choice.ItemId;
                    closed -= help.Boxes;
                    used[id] = used.GetValueOrDefault(id) + help.Boxes;
                    given[id] = given.GetValueOrDefault(id) + help.Boxes * best.Choice.Count;
                    stock[id] = stock.GetValueOrDefault(id) + help.Boxes * best.Choice.Count;
                    pools[id].Short = pools[id].Shortage(stock);
                }
                boxes[boxes.IndexOf(box)] = box with { Used = [.. box.Choices.Where(c => used.ContainsKey(c.ItemId)).Select(c => new BoxUse(c.ItemId, used[c.ItemId], used[c.ItemId] * c.Count))] };
            }
            return stock;
        }
    }
}
