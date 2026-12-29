using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

public class CatalogTests
{
    [Fact]
    public async Task Builds_the_whole_game()
    {
        var c = await FakeGame.New().Build();
        Assert.Equal(["20: no recommendation"], c.Warnings);
        var hero = c.Characters["10"];
        Assert.Equal(("Hero", "FIRE", "2", Rarity.Orange, 4), (hero.Name.En, hero.ElementId, hero.ArcTypeId, hero.Rarity, hero.MaxLevel));
        Assert.Equal("Feuer", c.Elements["fire"].Name.In("de"));
        Assert.Equal(new Ascension(1, 4, 15, hero.Ascensions[1].Cost), hero.Ascensions[1]);
        // "gold" in the costs is the item "Gold".
        Assert.Equal([new("Drop_1", 5), new("World", 2), new("Gold", 1000)], hero.Ascensions[1].Cost);
        Assert.Equal([2000, 3000, 4000], c.ExpTables[hero.LevelExpTable]);
        Assert.Equal([100, 150], c.ExpTables["gear"]);
        Assert.Equal("/Game/UI/UI_Icon/Face.Face", hero.Icon);
    }

    [Fact]
    public async Task Forms_and_copies_are_no_separate_characters()
    {
        var c = await FakeGame.New().Build();
        Assert.Equal(["10", "20"], c.Characters.Keys.Order());
        Assert.Equal("10", c.OtherForms["11"].FormOf);
        Assert.Null(c.Find("12"));
        Assert.Equal("10", c.MainId("11"));
        Assert.Equal("B_Hit", c.Find("11")!.Skills[0].Id);
    }

    [Fact]
    public async Task Unreleased_until_its_date_and_named_by_the_same_chinese_word()
    {
        var game = FakeGame.New();
        var c = (await game.Build()).Characters["20"];
        Assert.False(c.Released);
        Assert.Equal(new Text("Rookie", "Neuling"), c.Name);
        Assert.True((await game.Build(new DateTime(2027, 1, 3))).Characters["20"].Released);
        game.Files.Remove("Localization/zh-CN/game.json");
        Assert.Equal("Newbie", (await game.Build()).Characters["20"].Name.En);
    }

    [Fact]
    public async Task Skills_have_conditions_texts_and_costs()
    {
        var hero = (await FakeGame.New().Build()).Characters["10"];
        var hit = hero.Skills[0];
        Assert.Equal("Attack\nDeals 1 hit.\nIncreasing the Tycoon Level to 25 raises the cap to 500 Fons.", hit.Description.En);
        Assert.Equal((3, 2), (hit.MaxLevel, hit.Steps.Count));
        Assert.Equal((3, 1, 1), (hit.Steps[1].ToLevel, hit.Steps[1].NeedsAscension, hit.Steps[1].NeedsAwakening));
        var tycoon = Assert.Single(hit.Requirements);
        Assert.Equal((RequirementKind.TycoonLevel, 25L, true), (tycoon.Kind, tycoon.Amount, tycoon.ForMaximum));
        var passive = hero.Skills[1];
        Assert.Equal((SkillKind.Passive, 1, 1), (passive.Kind, passive.MaxLevel, passive.Steps[0].ToLevel));
        Assert.Contains(passive.Requirements, r => r is { Kind: RequirementKind.Ascension, Amount: 1 });
        // The damage of an awakening follows the skill: level 1 to 3.
        Assert.Equal("Deals 50–75.5% of ATK.", Assert.Single(hero.Awakenings).Description.En);
        Assert.Equal(new Cost("Shard", 1), Assert.Single(hero.Awakenings[0].Cost));
        Assert.Equal((1, 0), (hero.Resonances[0].Order, hero.Resonances[0].Cost.Count));
        Assert.Equal("Erhöht ATK Bonus um 10 % je Modul.", hero.GridBonus!.De);
    }

    [Fact]
    public async Task Arc_numbers_stats_and_held_money()
    {
        var arc = (await FakeGame.New().Build()).Arcs["fork_a"];
        Assert.Equal("Increases DMG by 2.5% for every 100,000 Fons the wearer holds, up to 10 stacks.", arc.Effects[0].En);
        Assert.Equal("Erhöht SCH um 3,5 % je 100.000 Fons, bis zu 10 Stapel.", arc.Effects[1].De);
        var money = Assert.Single(arc.Requirements);
        Assert.Equal((RequirementKind.HoldItem, "Fons", 1_000_000L, true), (money.Kind, money.ItemId, money.Amount, money.ForMaximum));
        Assert.Equal([new StatRange("AtkAdd", 30, 100), new StatRange("Crit", 0.1, 0.2)], arc.Stats);
        Assert.Equal([2, 3], arc.Refinements.Select(r => r.Rank));
        Assert.Equal([new("fork_a", 1), new("Gold", 7)], arc.Refinements[0].Cost);
    }

    [Theory]
    [InlineData("Increases dish prices by 3% for every 3 Whisper Tags on dishes.", null)]
    [InlineData("Increases ATK by 2% for each 50 Whispers held, up to 10%.", 250L)]
    [InlineData("Increases ATK while holding at least 5,000 Beetle Coins.", 5000L)]
    [InlineData("Up to 250,000 Fons can be earned this way.", null)]
    [InlineData("Effective when Bond Level is 4 or below.", null)]
    [InlineData("Works when Bond Level is 14.", 14L)]
    public async Task Conditions_in_texts(string text, long? amount) =>
        Assert.Equal(amount, Requirements.FromText(text, await FakeGame.New().Build()).SingleOrDefault()?.Amount);

    [Fact]
    public async Task Items_are_sorted_by_what_asks_for_them()
    {
        var items = (await FakeGame.New().Build()).Items;
        Assert.Equal(ItemCategory.EnemyDrop, items["Drop_1"].Category);
        Assert.Equal(ItemCategory.SkillMaterial, items["Drop_2"].Category);
        Assert.Equal(ItemCategory.Ascension, items["World"].Category);
        Assert.Equal(ItemCategory.ArcAscension, items["ArcStone"].Category);
        Assert.Equal(ItemCategory.WeeklyBoss, items["Boss"].Category);
        Assert.Equal("Big Boss", items["Boss"].Sources[0].En);
        Assert.Equal(ItemCategory.Gift, items["Flowers"].Category);
        Assert.Equal(ItemCategory.Awakening, items["Shard"].Category);
        Assert.Equal((ItemCategory.CharacterExp, 1000), (items["Exp_1"].Category, items["Exp_1"].Exp));
        Assert.Equal([new Cost("Gold", 10)], items["Exp_1"].UseCost);
        Assert.Equal("Chair", items["Chair"].Name.En);
    }

    [Fact]
    public async Task Gear_and_recommendation()
    {
        var c = await FakeGame.New().Build();
        Assert.Equal([0.1, 0.2, 0.3], c.Gear["Core_orange"].MainStats["Crit"]);
        Assert.Equal([10, 15, 20], c.Gear["Bar_orange"].MainStats["AtkAdd"]);
        var build = c.GameBuilds.Single(b => b.CharacterId == "10");
        // The guide names the other form's skill.
        Assert.Equal(3, build.SkillLevels["A_Hit"]);
        Assert.Equal("Suit1", build.Sets[0].Id);
        Assert.Equal([new Cell(1, 1), new Cell(1, 2)], Assert.Single(build.Layout).Cells);
    }

    [Fact]
    public async Task Missing_and_broken_parts_cost_only_themselves()
    {
        var game = FakeGame.New();
        game.Files.Remove("DataTable/Fork/DT_ForkBreakthroughData.json");
        game.Files["DataTable/Equipment/DT_EquipmentSuitData.json"] = "{ broken";
        game.Files["DataTable/Skill/DT_GameplayAbilityTipsData.json"] = """[{"Rows":{"A_Hit":17}}]""";
        var c = await game.Build();
        Assert.Equal(2, c.Characters.Count);
        Assert.Equal("A_Hit", c.Characters["10"].Skills[0].Name.En);
        Assert.Empty(c.Arcs["fork_a"].Ascensions);
        Assert.Contains(c.Warnings, w => w.Contains("DT_ForkBreakthroughData"));
        Assert.Contains(c.Warnings, w => w.Contains("DT_EquipmentSuitData"));
    }

    [Fact]
    public async Task Works_without_a_file_list()
    {
        var game = FakeGame.New();
        game.Listed = false;
        var c = await game.Build();
        Assert.Single(c.OtherForms["11"].Awakenings);
        Assert.Contains(c.Warnings, w => w.StartsWith("No file list"));
    }

    [Theory]
    [InlineData("<hot textstyle=\"T\" param=\"nouns&X\">Hunt</> rises by <NumGreen>5%</>", "Hunt rises by 5%")]
    [InlineData("<!>note", "")]
    [InlineData("HP < 50% and ATK > 3", "HP < 50% and ATK > 3")]
    public void Markup_is_removed(string raw, string clean) => Assert.Equal(clean, Texts.Clean(raw));

    [Fact]
    public async Task Gifts_have_points_per_character_and_prices()
    {
        var catalog = await FakeGame.New().Build();
        var cake = catalog.Gifts.Single(g => g.ItemId == "Cake");
        Assert.Equal(400, cake.PointsFor("10"));
        Assert.Equal(100, cake.PointsFor("20"));
        // Two branches of one shop are one offer, the limited one is marked.
        Assert.Equal([(100d, (int?)5), (600d, null)], cake.Offers.Select(o => (o.Price, o.Limit)));
        var ring = catalog.Gifts.Single(g => g.ItemId == "Ring");
        Assert.Equal((300, 0), (ring.PointsFor("20"), ring.PointsFor("10")));
    }

    [Fact]
    public async Task A_learned_form_is_found_by_the_path_the_server_sends()
    {
        var catalog = await FakeGame.New().Build();
        Assert.Equal("GA_bear", catalog.FormOf("/Game/A/GA_bear.GA_bear_C")?.Id);
        Assert.Null(catalog.FormOf("/Game/A/bear_BP.bear_BP_C"));
    }
}
