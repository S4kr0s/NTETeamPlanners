using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

public class PlannerTests
{
    static readonly Catalog Game = FakeGame.New().Build().GetAwaiter().GetResult();
    static OwnedCharacter Hero(int level = 1, int ascension = 0, params (string, int)[] skills)
    {
        var hero = new OwnedCharacter { Id = "10", Level = level, Ascension = ascension };
        foreach (var (id, l) in skills) hero.Skills[id] = l;
        return hero;
    }
    static long Need(Needs needs, string item) => needs.Items.SingleOrDefault(i => i.ItemId == item)?.Need ?? 0;

    [Fact]
    public void From_the_start_to_the_maximum()
    {
        var needs = Planner.For(null, null, [], Game, new Target { CharacterId = "10", ArcId = "fork_a", GearIds = ["Bar_orange"] });
        Assert.Empty(needs.NotRead);
        // 9000 EXP: one big, four small. Coins: 1000 ascension, 350 skills, 90 guides, 500 + 7*3 arc, 3*2 gear.
        Assert.Equal((1, 4), (Need(needs, "Exp_2"), Need(needs, "Exp_1")));
        Assert.Equal(1000 + 350 + 90 + 500 + 21 + 6, Need(needs, "Gold"));
        Assert.Equal(5 + 2 + 1, Need(needs, "Drop_1"));
        Assert.Equal((7, 3), (Need(needs, "ArcExp"), Need(needs, "GearExp")));
        Assert.Equal(0, Need(needs, "Shard"));
        Assert.Equal(1, Need(Planner.For(null, null, [], Game, new Target { CharacterId = "10", Awakening = 6 }), "Shard"));
        Assert.Equal(2, Need(Planner.For(null, null, [], Game, new Target { ArcId = "fork_a", Refinement = 5 }), "fork_a"));
        Assert.Equal([PartKind.Skill, PartKind.Skill, PartKind.Level, PartKind.Ascension, PartKind.ArcLevel, PartKind.ArcAscension, PartKind.Gear], needs.Parts.Select(p => p.Kind));
    }

    [Fact]
    public void Only_what_is_left()
    {
        var needs = Planner.For(Hero(3, 1, ("A_Hit", 2), ("a_pas", 1)), null, [new OwnedGear { InstanceId = "g", Id = "bar_ORANGE", Level = 1 }], Game, Target.Max);
        Assert.Equal((4000, 200 + 40 + 4), (needs.Exp[0].Exp, Need(needs, "Gold")));
        Assert.Equal((3, 0, 2), (Need(needs, "Drop_2"), Need(needs, "World"), Need(needs, "GearExp")));
        Assert.True(Planner.For(Hero(4, 1, ("A_Hit", 3), ("A_Pas", 1)), null, [], Game, Target.Max).Done);
    }

    [Fact]
    public void A_skill_that_was_not_read_is_named_not_counted()
    {
        var needs = Planner.For(Hero(4, 1, ("A_Pas", 0)), null, [], Game, Target.Max);
        Assert.Equal("Hero: Slash", Assert.Single(needs.NotRead).En);
        Assert.Equal(50, Need(needs, "Gold"));
        Assert.False(needs.Done);
    }

    [Fact]
    public void A_skill_target_brings_its_ascension()
    {
        var needs = Planner.For(Hero(1, 0, ("A_Hit", 1), ("A_Pas", 1)), null, [], Game, new Target { Level = 1, Skills = { ["A_Hit"] = 2 } });
        Assert.Equal([PartKind.Skill, PartKind.Ascension], needs.Parts.Select(p => p.Kind));
        Assert.Equal(1100, Need(needs, "Gold"));
    }

    [Theory]
    [InlineData(9000, 0, 0, 1, 4, 0)]        // new: large first, small for the rest
    [InlineData(9000, 1, 10, 1, 4, 0)]       // owned, nothing wasted
    [InlineData(4500, 3, 0, 1, 0, 500)]      // one owned large covers the rest
    [InlineData(4500, 0, 2, 0, 5, 500)]      // owned small ones, then more
    [InlineData(12000, 0, 1, 2, 2, 0)]       // the rest is bought large
    public void Experience_items(long exp, long bigOwned, long smallOwned, long big, long small, long surplus)
    {
        var r = Planner.ExpItems(exp, ItemCategory.CharacterExp, Game, new Dictionary<string, long> { ["Exp_2"] = bigOwned, ["Exp_1"] = smallOwned });
        Assert.Equal((big, small, surplus), (Count("Exp_2"), Count("Exp_1"), r.Surplus));
        Assert.Equal(big * 50 + small * 10, r.UseCost.Sum(c => c.Count));
        long Count(string id) => r.Items.SingleOrDefault(i => i.ItemId == id)?.Count ?? 0;
    }

    [Fact]
    public void Inventory_and_crafting_without_using_anything_twice()
    {
        // Needs 7 Drop_1 (5 ascension, 2 skill) and 3 Drop_2. 14 Drop_1 leave 7 spare: enough for two Drop_2.
        var needs = Planner.For(Hero(1, 0, ("A_Hit", 1), ("A_Pas", 1)), null, [], Game, Target.Max, new Dictionary<string, long> { ["drop_1"] = 14, ["gold"] = 5 });
        var shout = needs.Items.Single(i => i.ItemId == "Drop_2");
        Assert.Equal((3, 0, 3), (shout.Need, shout.Have, shout.Missing));
        Assert.Equal(5, needs.Items.Single(i => i.ItemId == "Gold").Have);
        var craft = Assert.Single(needs.Craftable);
        Assert.Equal(("Drop_2", 2), (craft.ItemId, craft.Count));
        Assert.Equal([new Cost("Drop_1", 6), new Cost("Gold", 10)], craft.From);
    }

    [Fact]
    public void Unknown_ids_are_named()
    {
        var needs = Planner.For(new OwnedCharacter { Id = "99", Level = 5 }, new OwnedArc { InstanceId = "a", Id = "fork_new", Level = 1 }, [], Game, Target.Max);
        Assert.Equal(["99", "fork_new"], needs.NotRead.Select(t => t.En));
    }

    static Account Scan() => new()
    {
        Characters = { Hero(4, 1, ("A_Hit", 1)), new OwnedCharacter { Id = "20", Level = 1 } },
        Arcs = { new OwnedArc { InstanceId = "a1", Id = "fork_a", Level = 3, CharacterId = "10" } },
        Items = { ["Fons"] = 400_000 },
        Gear =
        {
            new OwnedGear { InstanceId = "core", Id = "Core_orange", Level = 2, MainStats = { "AtkUp" }, CharacterId = "10" },
            new OwnedGear { InstanceId = "bar", Id = "Bar_orange", Level = 1, SubStats = { new("AtkUp", 0.0125), new("AtkAdd", 32) }, CharacterId = "10" },
            new OwnedGear { InstanceId = "core2", Id = "Core_orange", MainStats = { "Crit" } },
            new OwnedGear { InstanceId = "bar2", Id = "Bar_orange", SubStats = { new("Crit", 0.03) }, CharacterId = "20" },
            new OwnedGear { InstanceId = "bar3", Id = "Bar_orange", SubStats = { new("AtkAdd", 99) } },
            new OwnedGear { InstanceId = "dot", Id = "Dot_orange", SubStats = { new("Crit", 0.09) } },
        },
    };

    [Fact]
    public void Compares_a_build_with_the_account()
    {
        var r = BuildCompare.Compare(Game.GameBuilds.Single(b => b.CharacterId == "10"), Scan(), Game);
        Assert.True(Single(DifferenceKind.Arc).Ok);
        Assert.True(Single(DifferenceKind.MainStat).Ok);
        Assert.Equal((false, 1, 3), (Single(DifferenceKind.Skill).Ok, Single(DifferenceKind.Skill).Have, Single(DifferenceKind.Skill).Want));
        // Right cartridge, but only one of the two shapes.
        Assert.Equal((false, 1, 2), (Single(DifferenceKind.Set).Ok, Single(DifferenceKind.Set).Have, Single(DifferenceKind.Set).Want));
        var money = r.Differences.Single(d => d.Id == "Fons");
        Assert.Equal((false, 400_000, 1_000_000), (money.Ok, money.Have, money.Want));
        Assert.Contains(r.Differences, d => d.Kind == DifferenceKind.Requirement && d.Ok is null && d.Text.En.Contains("Tycoon"));
        var bar = r.Gear.Single(g => g.Gear.InstanceId == "bar");
        Assert.Equal((0.5, "AtkUp", "AtkAdd"), (bar.Score, Assert.Single(bar.Wanted), Assert.Single(bar.Unwanted)));
        Assert.Equal(["core2", "bar2"], r.Better.Select(b => b.Gear.InstanceId));
        Assert.Equal((null, "20"), (r.Better[0].WornBy, r.Better[1].WornBy));
        Assert.Equal("bar", r.Better[1].Instead!.InstanceId);
        Difference Single(DifferenceKind kind) => r.Differences.Single(d => d.Kind == kind);
    }

    [Fact]
    public void A_build_for_one_form_fits_the_other()
    {
        var account = new Account { Characters = { new OwnedCharacter { Id = "11", Level = 4, Skills = { ["B_Hit"] = 3 } } } };
        var r = BuildCompare.Compare(Game.GameBuilds.Single(b => b.CharacterId == "10"), account, Game);
        Assert.DoesNotContain(r.Differences, d => d.Kind == DifferenceKind.NotOwned);
        Assert.True(r.Differences.Single(d => d.Kind == DifferenceKind.Skill).Ok);
    }
}
