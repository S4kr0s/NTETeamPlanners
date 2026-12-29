using static NtePlanner.Tests.Web.MadeUp;

namespace NtePlanner.Tests.Web;

public class PageReaderTests
{
    static string Arcs(NtePlanner.Core.Model.Build b) => string.Join(" > ", b.Arcs.Select(p => p.Id + (p.Note is null ? "" : $"({p.Note})")));
    static string Sets(NtePlanner.Core.Model.Build b) => string.Join(" > ", b.Sets.Select(p => p.Id + (p.Note is null ? "" : $"({p.Note})")));
    static string Skills(NtePlanner.Core.Model.Build b) => string.Join(" ", b.SkillPriority.Select(s => s.Split('_')[^1]));

    // Cards: pictures with a name, a badge before the name, prose below.
    const string Cards = """
        <nav><a href="/characters/corvin">Corvin</a> <a href="/arcs/us">Us.</a></nav>
        <h1>Mira Vale Build Guide</h1><p>Last updated: <time>May 3, 2026</time></p>
        <ul><li><a href="/x">Materials</a></li></ul>
        <h2>Best Arcs for Mira Vale</h2>
        <p>Mira's best arc is Day Trip. If you don't have it, Us. and The Paper Lantern are alternatives.</p>
        <div><img alt="Day Trip, S-rank arc"><div>S-rank</div><div>BIS</div><p>Day Trip</p><p>Increases CRIT DMG by 20% and beats Us. in every fight.</p></div>
        <div><img alt="Salt, Smoke and Stars, A-rank arc"><div>A-rank</div><div>F2P</div><p>Salt, Smoke and Stars</p><p>Gives ATK.</p></div>
        <h2>Best Mira Vale Modules</h2>
        <p>Core Set</p><p>Harbor: Long Night</p><div>BIS</div>
        <p>Also viable</p><p>Copper Garden</p>
        <p>Main Stats</p><ol><li><span>01</span><span>Tide DMG</span></li><li><span>02</span><span>CRIT Rate / CRIT DMG</span></li></ol>
        <p>Sub Stats Priority</p><ol><li><span>01</span> <span>CRIT Rate / CRIT DMG</span> <span>Best</span></li><li><span>02</span> <span>DMG%</span></li><li><span>03</span> <span>ATK%</span></li><li><span>04</span> <span>ATK</span></li></ol>
        <h2>Mira Vale Skill Priority</h2>
        <p>Resonance</p><p>Quiet Street</p>
        <p>Skill Order</p>
        <div>#1</div><div><img alt="Mira Vale Last Train, Home, skill icon"></div><p>Ultimate</p>
        <div>#2</div><div><img alt=""></div><p>Skill</p><div>#3</div><p>Basic</p><div>#4</div><p>QTE</p>
        <h2>Best Mira Vale Awakening Nodes</h2>
        <div><b>Awakening</b> <span>Priority nodes: A2 Second Wind · A1 First Light</span></div>
        <p>A1</p><p>A2</p><p>A3</p><p>A4</p><p>A5</p><p>A6</p>
        <h2>Related Builds</h2><ul><li>Corvin</li><li>The Paper Lantern</li></ul>
        """;

    [Fact]
    public void Reads_cards()
    {
        var b = Read(Cards).Build!;
        Assert.Equal("a1(best) > a2(free to play)", Arcs(b));
        Assert.Equal("s1(best) > s2", Sets(b));
        Assert.Equal(["TideDmg", "Crit", "CritDmg"], b.MainStats);
        Assert.Equal("Crit=CritDmg > AnyDmg > AtkUp > AtkAdd", Groups(b));
        Assert.Equal("UltraSkill Skill Melee QTE", Skills(b));
        Assert.Equal([2, 1], b.Awakenings);
        Assert.Equal(new DateTime(2026, 5, 3), b.UpdatedAt);
        Assert.Equal(1, b.Confidence);
    }

    [Fact]
    public void Goals_in_percent_are_stored_like_the_stats_of_the_game()
    {
        var b = Read("""
            <h1>Mira Vale</h1><h3>Build</h3>
            <p><b>Best Arc:</b> Day Trip</p><p><b>Cartridge:</b> Harbor: Long Night</p><p><b>Main stat:</b> Crit Chance</p>
            <h2>Stat goals</h2><ul><li>CRIT Rate: 70%</li><li>CRIT DMG: 150%+</li><li>ATK: 2,200</li></ul>
            """).Build!;
        Assert.Equal([("Crit", 0.7), ("CritDmg", 1.5), ("AtkAdd", 2200)], b.StatGoals.Select(g => (g.StatId, g.Value)));
    }

    [Fact]
    public void Reads_lines_of_text()
    {
        var b = Read("""
            <h1>Mira Vale</h1>
            <h3>Build</h3>
            <p><b>Best Arc:</b> The Paper Lantern (signature) &gt; Day Trip</p>
            <p><b>Cartridge:</b> 4x Harbor: Long Night</p>
            <p><b>Main stat:</b> Crit Chance</p>
            <p><b>Substats:</b> Crit Chance = Crit Damage &gt; Attack% &gt; Cycle Intensity</p>
            <p><b>Skill priority:</b> Basic Attack &gt; Ultimate &gt; Skill</p>
            <p><b>Awakening priority:</b> A6 &gt; A1</p>
            <p><b>Role:</b> Sub-DPS / Healer</p>
            """).Build!;
        Assert.Equal("a3 > a1", Arcs(b));
        Assert.Equal("s1", Sets(b));
        Assert.Equal(["Crit"], b.MainStats);
        Assert.Equal("Crit=CritDmg > AtkUp > Cycle", Groups(b));
        Assert.Equal("Melee UltraSkill Skill", Skills(b));
        Assert.Equal([6, 1], b.Awakenings);
        Assert.Equal(["sub dps", "healer"], b.Roles);
    }

    [Fact]
    public void Reads_tables_column_by_column()
    {
        var b = Read("""
            <h1>Mira Vale</h1><h2>Gear</h2>
            <table><tr><th>Arc</th><th>Cartridge Set</th><th>Main Stats</th><th>Sub Stats</th></tr>
            <tr><td>Day Trip</td><td>Copper Garden</td><td>Element DMG</td><td>CRIT Rate</td></tr>
            <tr><td>Us.</td><td>Tin Parade</td><td>ATK%</td><td>CRIT DMG</td></tr></table>
            """).Build!;
        Assert.Equal("a1 > a4", Arcs(b));
        Assert.Equal("s2 > s3", Sets(b));
        Assert.Equal(["TideDmg", "AtkUp"], b.MainStats);
        Assert.Equal("Crit > CritDmg", Groups(b));
    }

    [Fact]
    public void Lists_of_everything_that_fits_are_no_advice()
    {
        var b = Read("""
            <h1>Mira Vale</h1>
            <h3>Skill Priority</h3><div>#1 <span>Resonance</span></div><div>#2 <span>Hello Again</span></div>
            <h3>Equipment</h3>
            <p>Arc (Weapon)</p><details><summary><img alt="Day Trip"></summary><div>Best</div><div>Day Trip</div></details><details><summary><img alt="Us."></summary><div>Alt</div><div>Us.</div></details>
            <p>Cartridge (Armor)</p><details><summary><img alt="Tin Parade"></summary><div>Best</div><div>Tin Parade</div></details>
            <h3>Compatible Arcs</h3><p>The Paper Lantern</p>
            <h3>Awakening</h3><p>First Light A1</p><p>Second Wind A2</p><p>Third Rail A3</p><p>Fourth Wall A4</p><p>Fifth Column A5</p><p>Sixth Sense A6</p>
            <h3>Console</h3><p>Compatible Cartridges</p><p>Copper Garden</p><p>Harbor: Long Night</p>
            """).Build!;
        Assert.Equal("a1(best) > a4", Arcs(b));
        Assert.Equal("s3(best)", Sets(b));
        Assert.Equal("Skill QTE", Skills(b));
        Assert.Empty(b.Awakenings);
    }

    [Fact]
    public void A_sentence_about_awakenings_is_no_ranking()
    {
        var b = Read("""
            <h1>Mira Vale</h1><h2>Arcs</h2><p>Day Trip</p><h2>Sets</h2><p>Tin Parade</p>
            <h2>Awakening Priority</h2><p>#1</p><p>A4</p><p>Fourth Wall</p><p>#2</p><p>A1</p><p>First Light</p><p>A6 is stronger but A2 is steadier.</p>
            """).Build!;
        Assert.Equal([4, 1], b.Awakenings);
    }

    [Fact]
    public void Every_variant_is_a_build()
    {
        var builds = ReadAll("""
            <h1>Mira Vale</h1>
            <h2>Main DPS Build</h2><h3>Arcs</h3><p>Day Trip</p><h3>Cartridge</h3><p>Tin Parade</p><h3>Main Stats</h3><p>CRIT DMG</p>
            <h2>Healer Build</h2><h3>Arcs</h3><p>Us.</p><h3>Cartridge</h3><p>Copper Garden</p><h3>Main Stats</h3><p>Healing Bonus</p>
            <h2>Skill Priority</h2><p>Skill &gt; Ultimate</p>
            """);
        Assert.Equal(["ntebuild:1:main-dps-build", "ntebuild:1:healer-build"], builds.Select(b => b.Id));
        Assert.Equal(["a1", "a4"], builds.Select(Arcs));
        Assert.Equal(["main dps", "healer"], builds.SelectMany(b => b.Roles));
        Assert.All(builds, b => Assert.Equal("Skill UltraSkill", Skills(b)));
    }

    [Fact]
    public void An_arc_the_game_data_does_not_know_keeps_its_name_and_place()
    {
        var b = Read("""
            <h1>Mira Vale</h1><h2>Best Arcs</h2>
            <div><img alt="Glass Tomorrow, S-rank arc"><p>S-rank</p><p>BIS</p><p>Glass Tomorrow</p></div>
            <div><img alt="Day Trip, S-rank arc"><p>S-rank</p><p>ALT</p><p>Day Trip</p></div>
            <h2>Sets</h2><p>Tin Parade</p>
            """).Build!;
        Assert.Equal("Glass Tomorrow(best) > a1", Arcs(b));
    }

    [Fact]
    public void Too_little_is_no_build()
    {
        Assert.Null(Read("<h1>Mira Vale</h1><p>Coming soon. Day Trip might suit her.</p>").Build);
        Assert.Null(Read("<h1>Mira Vale</h1><h2>Best Arcs</h2><p>Day Trip</p>").Build);
    }

    [Fact]
    public void Tier_comes_from_its_label_or_the_title()
    {
        const string rest = "<h2>Arcs</h2><p>Day Trip</p><h2>Sets</h2><p>Tin Parade</p>";
        Assert.Equal("T0.5", Read("<h1>Mira Vale</h1><h3>Tier Position</h3><p>Tier</p><p>T0.5</p>" + rest).Build!.Tier);
        Assert.Equal("T1.5", Read("<h1>Mira Vale</h1>" + rest, title: "Mira Vale Build: T1.5 DPS").Build!.Tier);
        Assert.Null(Read("<h1>Mira Vale</h1>" + rest).Build!.Tier);
    }
}
