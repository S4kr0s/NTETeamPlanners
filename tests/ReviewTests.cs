using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

/// <summary>Defects that a review found, one test each.</summary>
public sealed class ReviewTests : IDisposable
{
    static readonly SourceSettings Settings = new() { FilesUrl = "https://raw.test", ApiUrl = "https://api.test" };
    static readonly Catalog Game = FakeGame.New().Build().GetAwaiter().GetResult();
    readonly string _folder = Directory.CreateTempSubdirectory("nteplanner-test-").FullName;
    readonly DataStore _store;
    readonly FakeGame _game = FakeGame.New();
    readonly FakeGitHub _hub;
    readonly CatalogUpdater _updater;

    public ReviewTests()
    {
        _store = new DataStore(_folder);
        _hub = new FakeGitHub(_game);
        _updater = new CatalogUpdater(new HttpClient(_hub), _store, Settings);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData("DT_ForkBreakthroughData", "no arc ascensions")]
    [InlineData("DT_ForkUpgradeStarDataTable", "no arc refinements")]
    [InlineData("DT_ForkUpgradeData", "experience levels")]
    [InlineData("GoodsDataTable", "no gift prices")]
    [InlineData("DT_LikeabilityGiftData", "no gifts")]
    [InlineData("DT_LacrimosaCollectionData", "no learned forms")]
    [InlineData("AwakenEffect", "no awakenings")]
    [InlineData("DT_ComposeItem", "no recipes")]
    [InlineData("DT_CultivationGuideData", "recommendations")]
    public async Task A_lost_section_is_refused(string table, string problem)
    {
        await _updater.UpdateAsync();
        _hub.Commit = "c2";
        foreach (var path in _game.Files.Keys.Where(p => p.Contains(table)).ToList()) _game.Files.Remove(path);
        var result = await _updater.UpdateAsync();
        Assert.Equal(UpdateOutcome.Refused, result.Outcome);
        Assert.Contains(problem, result.Detail);
        Assert.Equal(3, _store.LoadCatalog()!.Arcs["fork_a"].MaxLevel);
    }

    [Fact]
    public void An_arc_without_its_ascensions_is_not_finished()
    {
        var game = Game with { Arcs = new(StringComparer.OrdinalIgnoreCase) { ["fork_a"] = Game.Arcs["fork_a"] with { Ascensions = [] } } };
        var needs = Planner.For(null, new OwnedArc { InstanceId = "a", Id = "fork_a", Level = 2 }, [], game, Target.Max);
        Assert.Equal("Cat: Level", Assert.Single(needs.NotRead).En);
        Assert.False(needs.Done);
    }

    [Theory]
    [InlineData("DT_CharacterAbilityConfig", "CostItems", "skill costs")]
    [InlineData("DT_CharacterAbilityConfig", "Number", "skill costs")]
    [InlineData("DT_CharacterBreakthroughDataTable", "NeedItems", "ascension costs")]
    [InlineData("DT_ForkBreakthroughData", "NeedItems", "arc ascension costs")]
    [InlineData("DT_ItemConfig", "CostGold", "experience item costs")]
    [InlineData("DT_ForkUpgradeData", "NeedExp", "experience levels")]
    public async Task A_renamed_cost_field_is_no_free_upgrade(string table, string field, string problem)
    {
        await _updater.UpdateAsync();
        _hub.Commit = "c2";
        var path = _game.Files.Keys.Single(p => p.EndsWith($"/{table}.json"));
        _game.Files[path] = _game.Files[path].Replace($"\"{field}\"", "\"Renamed\"");
        Assert.Contains($"{table}: field {field} is missing", (await _game.Build()).Warnings);
        var result = await _updater.UpdateAsync();
        Assert.Equal(UpdateOutcome.Refused, result.Outcome);
        Assert.Contains(problem, result.Detail);
    }

    [Fact]
    public async Task An_interrupted_first_start_leaves_no_catalog()
    {
        await _updater.UpdateAsync();
        Directory.CreateDirectory(_store.IconFolder);
        File.WriteAllText(Path.Combine(_store.IconFolder, "a.png"), "a");
        File.WriteAllText(Path.Combine(_store.IconFolder, "b.png"), "b");
        var zip = Path.Combine(_folder, "seed.zip");
        Seed.Pack(_store, zip);
        var other = new DataStore(Path.Combine(_folder, "other"));
        // A folder in the place of the last picture stops the unpacking there.
        var block = Directory.CreateDirectory(Path.Combine(other.IconFolder, "b.png"));
        File.WriteAllText(Path.Combine(block.FullName, "x"), "");
        Assert.ThrowsAny<Exception>(() => Unpack());
        Assert.Null(other.LoadCatalog());
        block.Delete(true);
        Unpack();
        Assert.NotNull(other.LoadCatalog());
        Assert.Equal(2, Directory.GetFiles(other.IconFolder).Length);

        void Unpack() { using var stream = File.OpenRead(zip); Seed.Unpack(stream, other); }
    }

    [Fact]
    public async Task Without_a_commit_files_come_from_the_branch()
    {
        _game.Files["UI_Icon/a.png"] = "png";
        var files = new GitHubFiles(new HttpClient(_hub), Settings, "");
        Assert.NotNull(await files.ReadAsync("UI_Icon/a.png"));
        Assert.Equal("https://raw.test/main/UI_Icon/a.png", Assert.Single(_hub.Requests));
        Assert.Contains("UI_Icon/a.png", await files.ListAsync());
    }

    [Fact]
    public async Task An_old_format_is_used_until_it_is_rebuilt()
    {
        await _updater.UpdateAsync();
        _store.SaveCatalog(_store.LoadCatalog()! with { Format = 1 });
        Assert.Equal(1, _store.LoadCatalog()!.Format);
        _hub.Offline = true;
        Assert.Equal((UpdateOutcome.Offline, 1), (await _updater.UpdateAsync()) is var r ? (r.Outcome, r.Catalog!.Format) : default);
        _hub.Offline = false;
        // The commit is the same, only the format is old.
        Assert.Equal(UpdateOutcome.Updated, (await _updater.UpdateAsync()).Outcome);
        Assert.Equal(Catalog.CurrentFormat, _store.LoadCatalog()!.Format);
        _store.SaveCatalog(_store.LoadCatalog()! with { Format = Catalog.CurrentFormat + 1 });
        Assert.Null(_store.LoadCatalog());
    }

    [Fact]
    public void One_large_item_instead_of_all()
    {
        var r = Planner.ExpItems(4500, ItemCategory.CharacterExp, Game, new Dictionary<string, long> { ["Exp_2"] = 1, ["Exp_1"] = 4 });
        Assert.Equal(new Cost("Exp_2", 1), Assert.Single(r.Items));
        Assert.Equal((50, 500), (r.UseCost.Single().Count, r.Surplus));
    }

    [Fact]
    public void Each_module_gets_whole_items()
    {
        // 250 EXP each: three items of 100 per module. Five owned leave one to get.
        var needs = Planner.For(null, null, [], Game, new Target { GearIds = ["Bar_orange", "Dot_orange"] }, new Dictionary<string, long> { ["GearExp"] = 5 });
        var oil = needs.Items.Single(i => i.ItemId == "GearExp");
        Assert.Equal((6, 5, 1), (oil.Need, oil.Have, oil.Missing));
        var exp = Assert.Single(needs.Exp);
        Assert.Equal((500, 100, 12), (exp.Exp, exp.Surplus, exp.UseCost.Single().Count));
    }

    [Fact]
    public void Locked_passives_and_account_levels_are_compared()
    {
        var hero = new OwnedCharacter { Id = "10", Level = 4, Ascension = 1, Skills = { ["A_Hit"] = 3 } };
        var build = new Build { Id = "b", CharacterId = "10", SkillLevels = { ["A_Pas"] = 1 } };
        var hunter = new Requirement(new Text("Hunter Level 30"), RequirementKind.HunterLevel, Amount: 30);
        var c = Game.Characters["10"];
        var game = Game with { Characters = new(StringComparer.OrdinalIgnoreCase) { ["10"] = c with { Skills = [c.Skills[0] with { Requirements = [.. c.Skills[0].Requirements, hunter] }, .. c.Skills.Skip(1)] } } };
        var r = BuildCompare.Compare(build, new Account { Characters = { hero }, TycoonLevel = 24, HunterLevel = 30 }, game);
        var passive = r.Differences.Single(d => d.Kind == DifferenceKind.Skill);
        Assert.Equal((false, 0, 1), (passive.Ok, passive.Have, passive.Want));
        Assert.Equal((false, 24), r.Differences.First(d => d.Text.En.Contains("Tycoon")) is var t ? (t.Ok, t.Have) : default);
        Assert.Equal((true, 30), r.Differences.Single(d => d.Text.En.Contains("Hunter")) is var h ? (h.Ok, h.Have) : default);
    }

    [Fact]
    public void More_than_a_number_is_not_that_number()
    {
        Assert.Equal(101, Requirements.FromText("Increases ATK while holding over 100 Fons.", Game).Single().Amount);
        Assert.Equal(101, Requirements.FromText("Increases ATK while holding more than 100 Fons.", Game).Single().Amount);
        Assert.Equal(100, Requirements.FromText("Increases ATK while holding at least 100 Fons.", Game).Single().Amount);
    }

    [Fact]
    public void Crafting_through_several_tiers_and_in_large_numbers()
    {
        // Drop_3 is made of 3 Drop_2, those of 3 Drop_1 each: 10 owned Drop_2 and 90,000 Drop_1 give 30,010 Drop_2.
        const long wanted = 1_000_000;
        var c = Game.Characters["10"];
        var game = Game with { Characters = new(StringComparer.OrdinalIgnoreCase) { ["10"] = c with { Ascensions = [], Skills = [c.Skills[0] with { Steps = [new(2, 0, 0, [new("Drop_3", wanted)])] }] } } };
        var plan = Planner.For(null, null, [], game, new Target { CharacterId = "10" }, new Dictionary<string, long> { ["Drop_2"] = 10, ["Drop_1"] = 90_000 });
        var craft = Assert.Single(plan.Craftable);
        Assert.Equal(("Drop_3", 10_003), (craft.ItemId, craft.Count));
        // 30,009 Drop_2: 10 owned, 29,999 made. Coins: 5 for each of both.
        Assert.Equal([new("Drop_1", 89_997), new("Drop_2", 10), new("Gold", 5 * (10_003 + 29_999))], craft.From.OrderBy(x => x.ItemId, StringComparer.Ordinal));
    }

    [Fact]
    public void The_needs_of_a_build_are_those_of_the_owned_form()
    {
        // The build is for form 10 and names its skill; the player owns form 11.
        var account = new Account
        {
            Characters = { new OwnedCharacter { Id = "11", Level = 4, Ascension = 1, Skills = { ["B_Hit"] = 2, ["B_Pas"] = 1 } } },
            Arcs = { new OwnedArc { InstanceId = "a", Id = "fork_a", Level = 2, CharacterId = "11" } },
            Gear = { new OwnedGear { InstanceId = "g", Id = "Bar_orange", CharacterId = "11" }, new OwnedGear { InstanceId = "h", Id = "Dot_orange" } },
        };
        var build = new Build { Id = "b", CharacterId = "10", Level = 4, SkillLevels = { ["A_Hit"] = 3 } };
        var needs = Planner.ForBuild(build, account, Game);
        Assert.Equal([(PartKind.Skill, "B_Hit", 2, 3), (PartKind.ArcLevel, "fork_a", 2, 3), (PartKind.ArcAscension, "fork_a", 0, 1), (PartKind.Gear, "Bar_orange", 0, 2)],
            needs.Parts.Select(p => (p.Kind, p.Id, p.From, p.To)));
        Assert.True(Planner.ForBuild(build with { SkillLevels = new() { ["A_Hit"] = 2 }, ArcLevel = 2, GearLevel = 0 }, account, Game).Done);
        // Not owned: from the start.
        Assert.Equal(1, Planner.ForBuild(build, new Account(), Game).Parts.Single(p => p.Kind == PartKind.Level).From);
    }

    [Fact]
    public async Task A_loss_that_lasts_does_not_block_updates_for_good()
    {
        await _updater.UpdateAsync();
        _hub.Commit = "c2";
        foreach (var path in _game.Files.Keys.Where(p => p.Contains("DT_ComposeItem")).ToList()) _game.Files.Remove(path);
        Assert.Equal(UpdateOutcome.Refused, (await _updater.UpdateAsync()).Outcome);
        Assert.Equal(UpdateOutcome.Refused, (await _updater.UpdateAsync()).Outcome);
        File.WriteAllText(Path.Combine(_folder, "refused.txt"), DateTime.UtcNow.AddDays(-15).ToString("O"));
        Assert.Equal(UpdateOutcome.Updated, (await _updater.UpdateAsync()).Outcome);
        Assert.False(File.Exists(Path.Combine(_folder, "refused.txt")));

        // What a plan cannot do without is never given up.
        _hub.Commit = "c3";
        _game.Files.Remove("DataTable/Inventory/DT_ItemConfig.json");
        await _updater.UpdateAsync();
        File.WriteAllText(Path.Combine(_folder, "refused.txt"), DateTime.UtcNow.AddDays(-15).ToString("O"));
        Assert.Equal(UpdateOutcome.Refused, (await _updater.UpdateAsync()).Outcome);
    }

    [Theory]
    [InlineData(1)] [InlineData(7)] [InlineData(20)] [InlineData(27)]
    public void A_packet_with_a_wrong_length_is_ignored(int length)
    {
        var ip = new byte[60];
        ip[0] = 0x45; ip[3] = (byte)length; ip[9] = 17;
        Assert.Null(NtePlanner.Core.Capture.UdpPacket.Parse(DateTime.UtcNow, ip));
    }
}
