using static NtePlanner.Tests.Web.MadeUp;

namespace NtePlanner.Tests.Web;

public class TeamTests
{
    static string Card(string slug, string element, string name, string text) => $"<a href='/characters/{slug}'><div><img alt='{element}'></div><p><img alt='{name}'></p><div>{name}</div></a><p>{text}</p>";

    [Fact]
    public void Role_behind_the_character_with_badge_and_unknown_role()
    {
        var teams = Read($"""
            <h1>Mira Vale</h1><h2>Best Mira Vale Teams</h2>
            <div><span>Mira Vale Hypercarry</span> <span>Main DPS</span></div>
            {Card("mira-vale", "Tide", "Mira Vale", "Main DPS")}{Card("corvin", "Tide", "Corvin", "Tide Sub-DPS")}{Card("juno", "Ember", "Juno", "Anchor")}{Card("ember", "Ember", "Ember", "Support")}
            <div><span>Team 2</span> <span>Main DPS</span></div>
            {Card("mira-vale", "Tide", "Mira Vale", "Main DPS")}{Card("pike", "Tide", "Pike", "Healer")}{Card("juno", "Ember", "Juno", "Buffer")}{Card("corvin", "Tide", "Corvin", "Sub-DPS")}
            <h2>Related Builds</h2>{Card("pike", "Tide", "Pike", "Guide")}{Card("juno", "Ember", "Juno", "Guide")}{Card("marrowell", "Ember", "Marrowell", "Guide")}
            """).Teams;
        Assert.Equal(["Mira Vale Hypercarry [] 1:main dps + 3:sub dps + 4: + 2:support", "Mira Vale: Team 2 [] 1:main dps + 6:healer + 4:buffer + 3:sub dps"], teams.Select(Line));
    }

    [Fact]
    public void Role_in_front_of_the_character()
    {
        var teams = ReadTeams("""
            <h1>Best Teams</h1><h3>Night Shift</h3>
            <div>Main DPS</div><img alt="Corvin"><div>Support</div><img alt="Juno"><div>Healer</div><img alt="Pike">
            """);
        Assert.Equal(["Night Shift [] 3:main dps + 4:support + 6:healer"], teams.Select(Line));
    }

    [Fact]
    public void Element_in_a_role_is_not_the_character_of_that_name()
    {
        var teams = Read($"""
            <h1>Mira Vale</h1><h2>Best Mira Vale Teams</h2><div>Low Tide</div>
            {Card("mira-vale", "Tide", "Mira Vale", "Main DPS")}{Card("juno", "Ember", "Juno", "Ember Sub-DPS")}{Card("pike", "Tide", "Pike", "Healer")}{Card("corvin", "Tide", "Corvin", "Support")}
            <div>Ember Sub-DPS</div>
            {Card("mira-vale", "Tide", "Mira Vale", "Main DPS")}{Card("marrowell", "Ember", "Marrowell", "Ember Sub-DPS")}{Card("pike", "Tide", "Pike", "Healer")}
            <h2>Best Team: Low Tide</h2><p>Mira Vale + Juno (Ember Sub-DPS), Pike (Healer), Corvin (Support)</p>
            """).Teams;
        Assert.Equal(["Low Tide [] 1:main dps + 4:sub dps + 6:healer + 3:support", "Ember Sub-DPS [] 1:main dps + 5:sub dps + 6:healer"], teams.Select(Line));
    }

    [Fact]
    public void Tier_groups_and_alternatives_in_one_text()
    {
        static string Slot(string slug, string name, string text) => $"<a href='/characters/{slug}'><img alt='{name}'><p>{text}</p></a>";
        var teams = ReadTeams($"""
            <h1>Team Tier List &amp; Best Teams</h1>
            <div>T0 Meta</div><div>1</div><h3>Low Tide</h3>{Slot("mira-vale", "Mira Vale", "<span>Main DPS</span> Mira Vale")}{Slot("corvin", "Corvin", "Sub-DPS Corvin or Marowell")}{Slot("pike", "Pike", "Healer Pike")}
            <div>T0.5 Excellent</div><div>1</div><h3>Ember Pike Night</h3>{Slot("ember", "Ember", "Main DPS Ember")}{Slot("juno", "Juno", "Buffer Juno")}{Slot("pike", "Pike", "Healer Pike")}{Slot("corvin", "Corvin", "Support Corvin")}
            """);
        Assert.Equal(["Low Tide [T0] 1:main dps + 3:sub dps|5 + 6:healer", "Ember Pike Night [T0.5] 2:main dps + 4:buffer + 6:healer + 3:support"], teams.Select(Line));
    }

    [Fact]
    public void Numbered_places_with_choices_and_roles_further_down()
    {
        static string P(string slug, string element, string name) => $"<a href='/characters/{slug}'><img alt='{element}'><img alt='{name}'><div>{name}</div></a>";
        var teams = ReadTeams($"""
            <h1>Slow Burn Team Guide — Test</h1><div>Tier <b>T1</b></div>
            <h2>Team Composition</h2>
            <div>1</div>{P("mira-vale", "Tide", "Mira Vale")}<div>2</div>{P("juno", "Ember", "Juno")}<div>3</div><div>OR</div>{P("corvin", "Tide", "Corvin")}{P("pike", "Tide", "Pike")}<div>4</div>{P("ember", "Ember", "Ember")}
            {P("mira-vale", "Tide", "Mira Vale")}<div>Main DPS</div><p>Keeps the fire going for the whole fight.</p>{P("juno", "Ember", "Juno")}<div>Buffer</div>{P("corvin", "Tide", "Corvin")}<div>Sub DPS</div>{P("ember", "Ember", "Ember")}<div>Healer</div>
            <p>Substitutes</p>{P("pike", "Tide", "Pike")}{P("marrowell", "Ember", "Marrowell")}
            <h2>Reactions</h2>{P("marrowell", "Ember", "Marrowell")}{P("pike", "Tide", "Pike")}{P("juno", "Ember", "Juno")}
            """);
        Assert.Equal(["Slow Burn [T1] 1:main dps + 4:buffer + 3:sub dps|6 + 2:healer"], teams.Select(Line));
    }

    [Fact]
    public void One_line_and_a_table()
    {
        Assert.Equal(["Mira Vale [] 1: + 3:sub dps + 6:healer"], Read("<h1>Mira Vale</h1><dl><dt>Best Team</dt><dd>Mira Vale + Corvin (Sub-DPS), Pike (Healer)</dd></dl>").Teams.Select(Line));
        Assert.Equal(["Best Teams [] 1:main dps + 4:sub dps + 6:support", "Best Teams [] 2:main dps + 3:sub dps + 5:support"], ReadTeams("""
            <h1>Best Teams</h1><table><tr><th>Main DPS</th><th>Sub DPS</th><th>Support</th></tr>
            <tr><td>Mira</td><td>Juno</td><td>Pike</td></tr><tr><td>Ember</td><td>Corvin</td><td>Marrowell</td></tr></table>
            """).Select(Line));
    }
}
