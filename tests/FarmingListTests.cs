using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

/// <summary>A game with nothing but materials: every character has one ability whose only step costs what the test says.</summary>
sealed class FarmingGame
{
    public Catalog Catalog { get; } = new();
    public Account Account { get; } = new() { ScannedAt = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc) };

    public FarmingGame()
    {
        Item("Gold", ItemCategory.Currency);
        foreach (var (kind, category) in (ReadOnlySpan<(string, ItemCategory)>)[("Char", ItemCategory.CharacterExp), ("Arc", ItemCategory.ArcExp), ("Gear", ItemCategory.GearExp)])
            foreach (var (tier, exp) in (ReadOnlySpan<(int, int)>)[(1, 1000), (2, 5000), (3, 20_000)])
                Catalog.Items[$"{kind}{tier}"] = new() { Id = $"{kind}{tier}", Name = new($"{kind}{tier}"), Category = category, Exp = exp, UseCost = [new("Gold", exp / 10)] };
    }

    public void Item(string id, ItemCategory category = ItemCategory.SkillMaterial, List<Cost>? choices = null) =>
        Catalog.Items[id] = new() { Id = id, Name = new(id), Category = category, Choices = choices, SortOrder = Catalog.Items.Count };

    /// <summary>Three tiers "name1" to "name3", three of one and 100 coins make the next.</summary>
    public void Family(string name)
    {
        for (var tier = 1; tier <= 3; tier++) Item(name + tier);
        for (var tier = 2; tier <= 3; tier++) Catalog.Recipes.Add(new(name + tier, [new(name + (tier - 1), 3), new("Gold", 100)]));
    }

    public void Character(string id, params Cost[] costs) => Character(id, 0, costs);
    public void Character(string id, int exp, params Cost[] costs)
    {
        Catalog.ExpTables["exp " + id] = [exp];
        Catalog.Characters[id] = new()
        {
            Id = id, Name = new(id), Rarity = Rarity.Orange, LevelExpTable = "exp " + id, Ascensions = [new(0, exp > 0 ? 2 : 1, 0, [])],
            Skills = [new() { Id = id + "_skill", Name = new("Ability"), MaxLevel = 2, Steps = [new(2, 0, 0, [.. costs])] }],
        };
        Account.Characters.Add(new() { Id = id, Level = 1, Skills = { [id + "_skill"] = 1 } });
    }

    public void Own(string item, long count) => Account.Items[item] = count;

    public FarmingPlan Plan(bool boxes = false, params string[] who) =>
        FarmingList.For(who.Length > 0 ? who : FarmingList.Selected(new(), [], Account, Catalog), Account, Catalog, new(), boxes);

    /// <summary>Need, stock, crafts and what is left, each from tier 3 down (crafts: to tier 2, to tier 3).</summary>
    public static void Check(FarmingPlan plan, string family, (long, long, long) need, (long, long, long) have, (long, long) crafts, (long, long, long) left)
    {
        var f = plan.Families.Single(f => f.Items.Any(i => i.ItemId == family + "3"));
        Assert.Equal([family + "3", family + "2", family + "1"], f.Items.Select(i => i.ItemId));
        Assert.Equal(need, Of(i => i.Need));
        Assert.Equal(have, Of(i => i.Have));
        Assert.Equal(crafts, (Crafts(family + "2"), Crafts(family + "3")));
        Assert.Equal(left, Of(i => i.Left));
        (long, long, long) Of(Func<FarmingItem, long> value) => (value(f.Items[0]), value(f.Items[1]), value(f.Items[2]));
        long Crafts(string id) => f.Crafts.SingleOrDefault(c => c.ItemId == id)?.Count ?? 0;
    }
}

public class FarmingListTests
{
    /// <summary>One made-up family per case: need, stock, crafts to tier 2 and 3, left. Tiers from 3 down.</summary>
    public static readonly (string Name, (long, long, long) Need, (long, long, long) Have, (long, long) Crafts, (long, long, long) Left)[] Families =
    [
        ("OnlyTier2IsSpare", (90, 20, 15), (1, 30, 17), (0, 3), (86, 0, 0)),
        ("Tier1ForMissingTier2", (70, 12, 0), (2, 3, 13), (4, 0), (68, 5, 0)),
        ("BothSpare", (50, 10, 0), (4, 20, 30), (8, 6), (40, 0, 0)),
        ("Tier1ThroughTier2", (40, 6, 0), (0, 8, 40), (13, 5), (35, 0, 0)),
        ("NothingToCraft", (60, 25, 12), (5, 4, 7), (0, 0), (55, 21, 5)),
        ("TooFewForOne", (30, 8, 0), (0, 0, 2), (0, 0), (30, 8, 0)),
        ("EnoughTier2", (9, 0, 0), (0, 7, 0), (0, 2), (7, 0, 0)),
        ("NothingOwned", (6, 6, 4), (0, 0, 0), (0, 0), (6, 6, 4)),
        ("NoMoreThanNeeded", (3, 2, 0), (1, 5, 500), (3, 2), (0, 0, 0)),
    ];

    [Fact]
    public void Several_families_and_characters_from_one_inventory()
    {
        var game = new FarmingGame();
        foreach (var f in Families) game.Family(f.Name);
        game.Item("Stamp", ItemCategory.WeeklyBoss);
        // Two characters share every need, so the sum is what counts.
        game.Character("a", Costs(n => n / 3));
        game.Character("b", Costs(n => n - n / 3));
        foreach (var f in Families)
        {
            game.Own(f.Name + "3", f.Have.Item1); game.Own(f.Name + "2", f.Have.Item2); game.Own(f.Name + "1", f.Have.Item3);
        }
        game.Own("Stamp", 2);
        game.Own("Gold", 1_000_000);

        var plan = game.Plan();
        foreach (var f in Families) FarmingGame.Check(plan, f.Name, f.Need, f.Have, f.Crafts, f.Left);
        var stamp = Assert.Single(plan.Families.Single(f => f.Category == ItemCategory.WeeklyBoss).Items);
        Assert.Equal((41, 2, 39, 0), (stamp.Need, stamp.Have, stamp.Left, stamp.Craftable));
        // Every craft costs 100 coins, on top of what the characters ask for.
        var crafts = Families.Sum(f => f.Crafts.Item1 + f.Crafts.Item2);
        Assert.Equal(crafts, plan.Families.SelectMany(f => f.Crafts).Sum(c => c.Count));
        var gold = Assert.Single(plan.Currencies);
        Assert.Equal((1_234_567 + 100 * crafts, 100 * crafts, 234_567 + 100 * crafts), (gold.Need, gold.Fees, gold.Left));
        Assert.Equal(gold.Need - gold.Fees, gold.By.Sum(s => s.Count));
        Assert.All(plan.Families.SelectMany(f => f.Items), i => Assert.Equal(i.Need, i.By.Sum(s => s.Count)));

        static Cost[] Costs(Func<long, long> part) =>
            [.. Families.SelectMany(f => (Cost[])[new(f.Name + "3", f.Need.Item1), new(f.Name + "2", f.Need.Item2), new(f.Name + "1", f.Need.Item3)]).Append(new("Stamp", 41)).Append(new("Gold", 1_234_567))
                .Select(c => c with { Count = part(c.Count) }).Where(c => c.Count > 0)];
    }

    [Fact]
    public void Two_characters_do_not_get_the_same_stock()
    {
        var game = new FarmingGame();
        game.Family("M");
        game.Character("a", new Cost("M3", 5));
        game.Character("b", new Cost("M3", 5));
        game.Own("M3", 6);
        Assert.True(game.Plan(who: "a").NothingLeft);
        Assert.True(game.Plan(who: "b").NothingLeft);
        var item = game.Plan().Families.Single().Items[0];
        Assert.Equal((10, 6, 4), (item.Need, item.Have, item.Left));
        Assert.Equal([new Share("a", 5), new Share("b", 5)], item.By);
    }

    [Fact]
    public void Spare_tier_1_of_another_character_reaches_tier_3()
    {
        var game = new FarmingGame();
        game.Family("M");
        game.Character("a", new Cost("M3", 2));
        game.Character("b", new Cost("M1", 4));
        game.Own("M1", 4 + 9 + 8);
        FarmingGame.Check(game.Plan(), "M", (2, 0, 4), (0, 0, 21), (3, 1), (1, 0, 0));
        // The tier in between is no result of its own: its row does not claim what goes on into tier 3.
        Assert.Equal((1, 0), (game.Plan().Families[0].Items[0].Craftable, game.Plan().Families[0].Items[1].Craftable));
    }

    [Fact]
    public void Nothing_is_crafted_that_nobody_needs()
    {
        var game = new FarmingGame();
        game.Family("M");
        game.Character("a", new Cost("M3", 1), new Cost("M2", 1));
        game.Own("M1", 9999);
        FarmingGame.Check(game.Plan(), "M", (1, 1, 0), (0, 0, 9999), (4, 1), (0, 0, 0));
        game.Own("M3", 1); game.Own("M2", 1);
        Assert.Empty(game.Plan().Families.Single().Crafts);
        Assert.Empty(game.Plan().Currencies);
    }

    [Fact]
    public void Small_experience_items_cover_a_large_need_and_kinds_stay_apart()
    {
        var game = new FarmingGame();
        game.Character("a", 40_000);
        game.Own("Char1", 25); game.Own("Char2", 3); game.Own("Arc3", 50); game.Own("Gear3", 50);
        var exp = Assert.Single(game.Plan().Experience);
        // 25,000 + 15,000: no large one owned, still nothing left.
        Assert.Equal((ItemCategory.CharacterExp, 40_000, 40_000, 0), (exp.Category, exp.Need, exp.Have, exp.Left));
        game.Own("Char1", 24);
        Assert.Equal(1000, game.Plan().Experience.Single().Left);
        // Coins for using them: 0.1 per point.
        Assert.Equal(4000, game.Plan().Currencies.Single().Need);
    }

    [Fact]
    public void Nobody_selected_needs_nothing()
    {
        var game = new FarmingGame();
        game.Character("a", 1000, new Cost("Gold", 5));
        var plan = FarmingList.For([], game.Account, game.Catalog, new(), true);
        Assert.Empty(plan.Families); Assert.Empty(plan.Experience); Assert.Empty(plan.Currencies); Assert.Empty(plan.Boxes); Assert.Empty(plan.NotRead);
        Assert.True(plan.NothingLeft);
    }

    [Fact]
    public void What_the_scan_did_not_read_is_named_and_not_counted()
    {
        var game = new FarmingGame();
        game.Item("X");
        game.Character("a", new Cost("X", 5));
        game.Character("b", new Cost("X", 7));
        game.Account.Characters[1].Skills.Clear();
        game.Account.Characters.Add(new() { Id = "newer than the catalog", Level = 5 });
        var plan = game.Plan();
        Assert.Equal(5, plan.Families.Single().Items[0].Need);
        Assert.Equal(["b: Ability", "newer than the catalog"], plan.NotRead.Select(t => t.En));
    }

    [Fact]
    public void Boxes_are_only_shown_until_they_are_applied()
    {
        var game = Boxed();
        var plan = game.Plan();
        Assert.Equal((10, 4), (plan.Families[0].Items[0].Left, plan.Families[0].Items[2].Left));
        // Not the box for something nobody needs; the unknown one is named.
        Assert.Equal([("Small", 24), ("Closed", 2)], plan.Boxes.Select(b => (b.ItemId, b.Count)));
        Assert.Equal(["M1"], plan.Boxes[0].Useful);
        Assert.Empty(plan.Boxes[1].Choices);
        Assert.All(plan.Boxes, b => Assert.Empty(b.Used));
    }

    [Fact]
    public void Applied_boxes_fill_the_shortage_then_become_higher_tiers()
    {
        var plan = Boxed().Plan(boxes: true);
        // 24 boxes: 4 for tier 1, 18 for two of tier 3, 2 would change nothing and stay closed.
        FarmingGame.Check(plan, "M", (10, 0, 4), (0, 0, 0), (6, 2), (8, 0, 0));
        Assert.Equal([new BoxUse("M1", 22, 22)], plan.Boxes[0].Used);
        Assert.Equal(22, plan.Families[0].Items[2].FromBoxes);
        Assert.Empty(plan.Boxes[1].Used);
        Assert.Equal(800, plan.Currencies.Single().Fees);
    }

    static FarmingGame Boxed()
    {
        var game = new FarmingGame();
        game.Family("M"); game.Family("Other");
        game.Item("Small", ItemCategory.Other, [new("M1", 1), new("Other1", 1)]);
        game.Item("Useless", ItemCategory.Other, [new("Other1", 1)]);
        game.Item("Closed", ItemCategory.Other, []);
        game.Character("a", new Cost("M3", 10), new Cost("M1", 4));
        game.Own("Small", 24); game.Own("Useless", 5); game.Own("Closed", 2);
        return game;
    }

    [Fact]
    public void A_box_is_never_spent_twice_and_the_one_without_choice_goes_first()
    {
        var game = new FarmingGame();
        game.Item("X", ItemCategory.WeeklyBoss); game.Item("Y", ItemCategory.WeeklyBoss);
        game.Item("Both", ItemCategory.Other, [new("X", 1), new("Y", 1)]);
        game.Item("OnlyX", ItemCategory.Other, [new("X", 1)]);
        game.Character("a", new Cost("X", 3), new Cost("Y", 3));
        game.Own("Both", 3); game.Own("OnlyX", 3);
        var plan = game.Plan(boxes: true);
        Assert.True(plan.NothingLeft);
        Assert.Equal([new BoxUse("Y", 3, 3)], plan.Boxes.Single(b => b.ItemId == "Both").Used);
        Assert.Equal([new BoxUse("X", 3, 3)], plan.Boxes.Single(b => b.ItemId == "OnlyX").Used);
        game.Own("Both", 2);
        plan = game.Plan(boxes: true);
        Assert.Equal(1, plan.Families.Sum(f => f.Items[0].Left));
        Assert.All(plan.Boxes, b => Assert.True(b.Used.Sum(u => u.Boxes) <= b.Count));
    }

    [Fact]
    public void A_box_with_experience_or_coins_counts_the_price_of_crafting()
    {
        var game = new FarmingGame();
        game.Family("M");
        game.Item("Mixed", ItemCategory.Other, [new("Char3", 15), new("Arc3", 15), new("Gold", 150_000)]);
        // 600,000 EXP are two boxes, its 60,000 coins and 100 for the craft are the third.
        game.Character("a", 600_000, new Cost("M3", 1));
        game.Own("M2", 3); game.Own("Mixed", 5);
        var plan = game.Plan(boxes: true);
        Assert.True(plan.NothingLeft);
        Assert.Equal([new BoxUse("Char3", 2, 30), new BoxUse("Gold", 1, 150_000)], plan.Boxes.Single().Used);
        Assert.Equal((60_100, 0), (plan.Currencies.Single().Need, plan.Currencies.Single().Left));
    }

    static readonly Catalog Game = FakeGame.New().Build().GetAwaiter().GetResult();

    [Theory]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, true)]
    public void One_character_needs_what_its_materials_dialog_says(bool arc, bool console, bool awakening, bool city)
    {
        var scope = new NeedScope(arc, console, awakening, city);
        // Owned as the other form of the lead, selected by its main id.
        var hero = new OwnedCharacter { Id = "11", Level = 2, Skills = { ["B_Hit"] = 1, ["B_Pas"] = 0 } };
        var worn = new OwnedArc { InstanceId = "a", Id = "fork_a", Level = 1, CharacterId = "11" };
        var gear = new OwnedGear { InstanceId = "g", Id = "Bar_orange", CharacterId = "11" };
        var account = new Account { Characters = { hero }, Arcs = { worn }, Gear = { gear, new OwnedGear { InstanceId = "h", Id = "Dot_orange" } }, Items = { ["Drop_1"] = 20, ["Exp_1"] = 3 } };
        var dialog = Planner.ToMaximum("11", hero, worn, [gear], Game, scope, account.Items);
        var plan = FarmingList.For(["10"], account, Game, scope);
        foreach (var n in dialog.Items.Where(n => Game.Items[n.ItemId].Exp == 0))
        {
            var item = plan.Families.SelectMany(f => f.Items).Concat(plan.Currencies).Single(i => i.ItemId == n.ItemId);
            Assert.Equal((n.Need, n.Have, dialog.Craftable.SingleOrDefault(c => c.ItemId == n.ItemId)?.Count ?? 0), (item.Need - item.Fees, item.Have, item.Craftable));
        }
        Assert.Equal(dialog.Exp.Select(e => (e.Category, e.Exp)), plan.Experience.Select(e => (e.Category, e.Need)));
        Assert.Equal(dialog.NotRead, plan.NotRead);
    }

    [Fact]
    public void An_unowned_character_counts_from_the_start()
    {
        var plan = FarmingList.For(["10"], new Account(), Game, new());
        Assert.Equal(9000, plan.Experience.Single().Need);
        Assert.Equal(1000 + 350 + 900 / 10, plan.Currencies.Single().Need - plan.Currencies.Single().Fees);
        Assert.Empty(plan.NotRead);
    }

    [Fact]
    public void Quick_picks_follow_the_account_and_a_click_makes_an_own_selection()
    {
        var catalog = new Catalog { Characters = { ["s"] = Of("s", Rarity.Orange), ["a"] = Of("a", Rarity.Purple), ["new"] = Of("new", Rarity.Orange) }, OtherForms = { ["s2"] = Of("s2", Rarity.Orange) with { FormOf = "s" } } };
        var account = new Account { Characters = { new OwnedCharacter { Id = "s2" }, new OwnedCharacter { Id = "a" }, new OwnedCharacter { Id = "??" } } };
        Build[] goals = [new() { Id = "1", CharacterId = "new" }, new() { Id = "2", CharacterId = "new" }];
        Assert.Equal(["s", "??"], Pick(new()));
        Assert.Equal(["s", "a", "??"], Pick(new() { Pick = FarmingPick.Owned }));
        Assert.Equal(["new"], Pick(new() { Pick = FarmingPick.Goals }));
        var own = FarmingList.Toggle(new(), "new", goals, account, catalog);
        Assert.Equal(["s", "??", "new"], Pick(own));
        Assert.Equal(["??", "new"], Pick(FarmingList.Toggle(own, "S2", goals, account, catalog)));

        List<string> Pick(FarmingChoice choice) => FarmingList.Selected(choice, goals, account, catalog);
        static Character Of(string id, Rarity rarity) => new() { Id = id, Name = new(id), Rarity = rarity };
    }

    [Fact]
    public void The_choice_is_remembered_and_missing_in_older_files()
    {
        var folder = Directory.CreateTempSubdirectory("nteplanner-farming-").FullName;
        try
        {
            var store = new DataStore(folder);
            File.WriteAllText(Path.Combine(folder, "userdata.json"), """{"SavedBuilds":[],"CharacterBuilds":{}}""");
            Assert.Equal((FarmingPick.TopRank, new NeedScope(true, true, false, false)), (store.LoadUserData().Farming.Pick, store.LoadUserData().Farming.Scope));
            store.SaveUserData(new() { Farming = new() { Pick = FarmingPick.Own, Characters = ["b"], Scope = new(false, true, true, false), UseBoxes = true } });
            var read = store.LoadUserData().Farming;
            Assert.Equal((FarmingPick.Own, "b", new NeedScope(false, true, true, false), true, false), (read.Pick, read.Characters.Single(), read.Scope, read.UseBoxes, read.ShowFinished));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Contents_of_a_box_come_from_the_games_drop_tables()
    {
        var game = FakeGame.New();
        var items = (await game.Build()).Items;
        Assert.Equal([new("Drop_1", 8), new("Gold", 150_000)], items["Box"].Choices!);
        Assert.NotNull(items["Box"].Icon);
        Assert.Null(items["Drop_1"].Choices);
        game.Table("Drop/DropSequenceDataTable", new Dictionary<string, object> { ["list_coins_0"] = new { ItemID = "gold", SequenceNumType = "E::FIXED", Num = 1 } });
        var broken = await game.Build();
        Assert.Empty(broken.Items["Box"].Choices!);
        Assert.Contains(broken.Warnings, w => w.StartsWith("Box:"));
    }
}
