using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

public sealed class RankingTests
{
    [Theory]
    [InlineData("T0", 0.0), InlineData("T0.5", 0.5), InlineData("Tier 2", 2.0), InlineData("S", 0.0), InlineData("SS+", 0.0), InlineData("A+", 0.5), InlineData("A", 1.0), InlineData("D", 4.0), InlineData("Meta", null), InlineData("", null), InlineData(null, null)]
    public void Letters_and_numbers_share_one_scale(string? label, double? value) => Assert.Equal(value, Ranking.Value(label));

    [Fact]
    public void Own_tier_then_own_list_then_the_average_of_the_others()
    {
        static TierList List(BuildSource s, params (string Label, string Id)[] tiers) => new() { Source = s, Url = "https://guide.test/", Kind = TierListKind.Characters, Tiers = [.. tiers.Select(t => new Tier(t.Label, [new(t.Id)]))] };
        TierList[] lists = [List(BuildSource.IcyVeins, ("S", "1"), ("A", "1"), ("B", "2")), List(BuildSource.Kaiden, ("T1", "1"))];
        Rank? Of(BuildSource s, string id, string? tier = null) => Ranking.Of(new() { Id = "b", CharacterId = id, Source = s, Tier = tier }, lists, (a, b) => a == b);
        Assert.Equal(new("T1.5", 1.5, false), Of(BuildSource.IcyVeins, "1", "T1.5"));
        Assert.Equal(new("S", 0, false), Of(BuildSource.IcyVeins, "1"));
        Assert.Equal(new("T0.5", 0.5, true), Of(BuildSource.Game, "1"));
        Assert.Equal("T2", Of(BuildSource.IcyVeins, "2")!.Step);
        Assert.Null(Of(BuildSource.Game, "3"));
    }
}
