using System.Net;
using System.Text.Json;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.Tests.Web;

public sealed class TierListTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("nte-tier-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    static (List<TierList> Lists, List<TeamBuild> Teams, List<string> Unknown) Read(string html, Names? names = null)
    {
        var catalog = MadeUp.Catalog();
        var page = Outline.Parse($"<title>Tier List</title><body>{html}</body>", new("https://guide.test/tier-list"), PageReader.HeadKind);
        return new PageReader(catalog, names ?? new Names(catalog)).TierLists(page, BuildSource.NteBuild, MadeUp.Now);
    }

    static string Show(TierList list) => string.Join(" | ", list.Tiers.Select(t => $"{t.Label}: {string.Join(", ", t.Entries.Select(e => e.Id + (e.Role is null ? "" : $" {e.Role}") + (e.Note is null ? "" : $" [{e.Note}]")))}".TrimEnd()));

    static string Card(string slug, string element, string name, string more = "") => $"<a href='/characters/{slug}'><img alt='{element}'><img alt='{name}'><div>{name}</div>{more}</a>";

    [Fact]
    public void Cards_in_role_columns_shown_twice_with_the_scale_explained()
    {
        var cards = (Mira: Card("mira-vale", "Tide", "Mira Vale", "<div>A0</div><div>New</div>"), Ember: Card("ember", "Ember", "Ember", "<div>A6</div>"), Corvin: Card("corvin", "Tide", "Corvin"), Juno: Card("juno", "Ember", "Juno", "<div>A1</div>"), Juno0: Card("juno", "Ember", "Juno", "<div>A0</div>"));
        var (lists, _, unknown) = Read($"""
            <h1>Best Characters</h1><p>Last updated: June 2, 2026</p>
            <h3>Power Tiers</h3><div>T0</div><div>Meta</div><p>Belongs into every team.</p><div>T1</div><div>Solid</div><div>T2 (Niche)</div>
            <div>Main DPS</div><div>Allround</div>
            <div>T0</div><div>Meta</div>{cards.Mira}{cards.Ember}<div>T0.5</div><div>Great</div>{cards.Juno}<div>None</div><div>T1</div><div>T2</div><div>Niche</div>{cards.Corvin}{cards.Juno0}
            <div>T0</div><div>Meta</div><div>Main DPS</div>{cards.Mira}<div>Allround</div>{cards.Ember}
            <div>T0.5</div><div>Great</div><div>Main DPS</div>{cards.Juno}<div>T1</div><div>T2</div><div>Main DPS</div>{cards.Corvin}<div>Allround</div>{cards.Juno0}
            <h2>What changed</h2><p>Pike left the list.</p>{Card("pike", "Tide", "Pike")}
            <h2>Why they stand there</h2><h3>T0: Meta</h3>{Card("mira-vale", "Tide", "Mira Vale")}<p>Hits hard.</p>
            """);
        var list = Assert.Single(lists);
        Assert.Equal("T0: 1 Main DPS [A0 · New], 2 Allround [A6] | T0.5: 4 Main DPS [A1] | T1: | T2: 3 Main DPS, 4 Allround [A0]", Show(list));
        Assert.Equal((TierListKind.Characters, "Best Characters", null, new DateTime(2026, 6, 2)), (list.Kind, list.Title, list.Mode, list.UpdatedAt!.Value));
        Assert.Empty(unknown);
    }

    [Fact]
    public void Letters_as_headings_with_names_in_one_line()
    {
        var (lists, _, unknown) = Read("""
            <h1>Tier List</h1><h2>S+ Tier</h2><p>Mira Vale, Corvin (A6)</p><h2>S Tier</h2><p>Ember, Juno, Nova Lind</p><h2>A Tier</h2><h2>B Tier</h2><p>Pike</p><h2>FAQ</h2><p>Marrowell</p>
            """);
        Assert.Equal("S+: 1, 3 [A6] | S: 2, 4, Nova Lind | A: | B: 6", Show(Assert.Single(lists)));
        Assert.Equal(["Nova Lind"], unknown);
    }

    [Fact]
    public void A_new_character_behind_a_link_is_kept_and_reported()
    {
        var (lists, _, unknown) = Read($"""
            <h1>Tier List</h1><div>S</div>{Card("mira-vale", "Tide", "Mira Vale")}{Card("nova-lind", "Tide", "Nova Lind")}<div>A</div>{Card("corvin", "Tide", "Corvin")}{Card("pike", "Tide", "Pike")}<a href="/about/us">About us</a>
            """);
        Assert.Equal("S: 1, Nova Lind | A: 3, 6", Show(Assert.Single(lists)));
        Assert.Equal(["Nova Lind"], unknown);
    }

    [Fact]
    public void One_list_per_mode_and_lists_of_items()
    {
        var modes = Read("""
            <h1>Tier List</h1>
            <h2>Boss Rush</h2><div>S</div><img alt="Mira Vale"><img alt="Corvin"><div>A</div><img alt="Juno"><img alt="Pike">
            <h2>Endless Hall</h2><div>S</div><img alt="Pike"><img alt="Juno"><div>A</div><img alt="Mira Vale"><img alt="Marrowell">
            <h2>Best Arcs</h2><div>S</div><p>Day Trip</p><p>Salt, Smoke and Stars</p><div>A</div><p>The Paper Lantern</p>
            """).Lists;
        Assert.Equal([(TierListKind.Characters, "Boss Rush"), (TierListKind.Characters, "Endless Hall"), (TierListKind.Arcs, null)], modes.Select(l => (l.Kind, l.Mode)));
        Assert.Equal(["S: 1, 3 | A: 4, 6", "S: 6, 4 | A: 1, 5", "S: a1, a2 | A: a3"], modes.Select(Show));
    }

    [Fact]
    public void Rarity_filters_and_a_database_are_no_tier_list()
    {
        static string Arc(string name) => $"<a href='/arcs/{name.Replace(' ', '-')}'><img alt='{name}'><div>{name}</div><img alt='S'><div>A</div></a>";
        Assert.Empty(Read($"<h1>All Arcs</h1><div>S</div><div>A</div><div>B</div>{Arc("Day Trip")}{Arc("The Paper Lantern")}{Arc("Us")}").Lists);
    }

    [Fact]
    public void Teams_in_tiers_lead_to_teams()
    {
        static string Team(string name, params string[] people) => $"<div><h3>{name}</h3>{string.Concat(people.Select(p => $"<a href='/characters/{p.ToLowerInvariant().Replace(' ', '-')}'><img alt='{p}'></a>"))}</div>";
        var (lists, teams, _) = Read($"""
            <h1>Team Tier List</h1><div>T0</div>{Team("Low Tide", "Mira Vale", "Corvin", "Juno", "Pike")}{Team("Night Shift", "Ember", "Juno", "Pike", "Corvin")}
            <div>T1</div><div>T2</div>{Team("Old Guard", "Marrowell", "Juno", "Pike", "Ember")}
            """);
        var list = Assert.Single(lists);
        Assert.Equal((TierListKind.Teams, "T0:2 T1:0 T2:1"), (list.Kind, string.Join(' ', list.Tiers.Select(t => $"{t.Label}:{t.Entries.Count}"))));
        Assert.Equal(["Low Tide", "Night Shift", "Old Guard"], list.Tiers.SelectMany(t => t.Entries).Select(e => teams.Single(t => t.Id == e.Id).Name.En));
    }

    [Fact]
    public void A_table_with_a_role_per_column_and_the_level_beside_the_name()
    {
        static string One(string slug, string name, string at) => $"<span class='e'><a href='//guide.test/game/{slug}-profile-skills'><span></span> <span>{name}</span></a><span>{at}</span></span>";
        var (lists, _, unknown) = Read($"""
            <h1>Tier List</h1><p>Last updated on Dec 22, 2025</p><h2>The list</h2>
            <table><tbody><tr> <th></th> <th><span>Main DPS</span></th><th><span>Sub DPS</span></th><th><span>Support</span></th> </tr>
            <tr> <td>S</td> <td>{One("mira-vale", "Mira Vale", "A0")}{One("ember", "Ember", "A0")}{One("nova-lind", "Nova Lind", "A0")}</td><td>{One("corvin", "Corvin", "A2")}</td><td>{One("juno", "Juno", "A0")}</td> </tr>
            <tr> <td>A</td> <td>{One("juno", "Juno", "A6")}</td><td></td><td>{One("pike", "Pike", "A6")}</td> </tr>
            <tr> <td>B</td> <td>{One("marrowell", "Marrowell", "A6")}</td><td></td><td></td> </tr></tbody></table>
            <h2>Recent changes</h2><p>Pike moved up.</p>
            """);
        Assert.Equal("S: 1 Main DPS [A0], 2 Main DPS [A0], Nova Lind Main DPS [A0], 3 Sub DPS [A2], 4 Support [A0] | A: 4 Main DPS [A6], 6 Support [A6] | B: 5 Main DPS [A6]", Show(Assert.Single(lists)));
        Assert.Equal(["Nova Lind"], unknown);
    }

    [Fact]
    public void Teams_with_two_pictures_in_one_place_and_the_list_twice_on_the_page()
    {
        static string Team(string name, params string[] places) => $"<div><p>{name} <span></span></p><div>{string.Concat(places.Select(p => $"<div>{string.Concat(p.Split('|').Select(n => $"<span><a href='/characters/{n.ToLowerInvariant().Replace(' ', '-')}'><div><img alt='{n}'></div></a></span>"))}</div>"))}</div></div>";
        var list = $"""
            <h1>Team Tier List</h1><p>Last updated: 27/December/2025</p>
            <div><div><span>T0</span></div><div>{Team("Mira Hyper", "Mira Vale", "Ember", "Corvin|Juno", "Pike")}{Team("Corvin Break", "Ember", "Corvin|Juno", "Marrowell|Pike", "Mira Vale")}</div></div>
            <div><div><span>T0.5</span></div><div>{Team("Juno A6 Hyper", "Juno", "Ember", "Pike", "Mira Vale")}</div></div>
            """;
        var (lists, teams, _) = Read(list + list);
        Assert.Equal(["T0:2", "T0.5:1"], Assert.Single(lists).Tiers.Select(t => $"{t.Label}:{t.Entries.Count}"));
        Assert.Equal(new DateTime(2025, 12, 27), lists[0].UpdatedAt);
        Assert.Equal(["Mira Hyper T0: 1 2 3|4 6", "Corvin Break T0: 2 3|4 5|6 1", "Juno A6 Hyper T0.5: 4 2 6 1"],
            teams.Select(t => $"{t.Name.En} {t.Tier}: {string.Join(' ', t.Slots.Select(s => string.Join('|', s.Alternatives.Prepend(s.CharacterId))))}"));
    }

    static readonly string[] Slugs = ["mira-vale", "ember", "corvin", "juno", "marrowell", "pike"];
    static readonly SiteProfile Site = new(BuildSource.NteBuild, "good", new("https://good.test/game/")) { CharacterPage = new("^/game/characters/(?!.*tier)(?<name>[^/]+)$") };

    static void Fill(FakeWeb web, string tierPage)
    {
        web.Page("https://good.test/robots.txt", "Sitemap: https://good.test/map.xml");
        web.Page("https://good.test/map.xml", "<urlset>" + string.Concat(Slugs.Select(s => "/game/characters/" + s).Append("/other-game/tier-list").Append("/game/fr" + tierPage).Append("/game" + tierPage).Select(p => $"<url><loc>https://good.test{p}</loc></url>")) + "</urlset>");
        foreach (var s in Slugs) web.Page("https://good.test/game/characters/" + s, $"<title>{s}</title><h1>{s.Replace('-', ' ')}</h1><h2>Arcs</h2><p>Day Trip</p><h2>Sets</h2><p>Tin Parade</p>");
        web.Page("https://good.test/game" + tierPage, "<h1>Tier List</h1><div>S</div><p>Mira Vale, Corvin</p><div>A</div><p>Juno, Pike</p>");
    }

    BuildUpdater Updater(FakeWeb web)
    {
        var http = new HttpClient(web);
        var gate = new SiteGate(http, TimeSpan.Zero);
        return new(gate, new HttpPageLoader(http, gate, null, TimeSpan.FromMilliseconds(1)), null, [Site]);
    }

    [Fact]
    public async Task Finds_the_page_also_after_it_moved()
    {
        foreach (var path in new[] { "/tier-list", "/guides/best-character-tier-list" })
        {
            var web = new FakeWeb();
            Fill(web, path);
            var result = await Updater(web).UpdateAsync(MadeUp.Catalog(), null, null, default);
            Assert.Equal("https://good.test/game" + path, Assert.Single(result.TierLists).Url);
            Assert.Equal((SiteState.Ok, 1, 6), (result.Sites[0].State, result.Sites[0].TierLists, result.Builds.Count));
        }
    }

    [Fact]
    public async Task A_failed_or_unreadable_page_keeps_the_old_list()
    {
        var web = new FakeWeb();
        Fill(web, "/tier-list");
        var first = await Updater(web).UpdateAsync(MadeUp.Catalog(), null, null, default);
        web.Pages["https://good.test/game/tier-list"] = r => new(HttpStatusCode.InternalServerError) { RequestMessage = r };
        var failed = await Updater(web).UpdateAsync(MadeUp.Catalog(), first, null, default);
        web.Page("https://good.test/game/tier-list", "<h1>Tier List</h1><p>New design.</p>");
        var broken = await Updater(web).UpdateAsync(MadeUp.Catalog(), first, null, default);
        web.Pages["https://good.test/map.xml"] = web.Pages["https://good.test/game/characters/juno"] = r => throw new HttpRequestException("down");
        web.Pages["https://good.test/robots.txt"] = r => throw new HttpRequestException("down");
        var down = await Updater(web).UpdateAsync(MadeUp.Catalog(), first, null, default);
        foreach (var next in new[] { failed, broken, down })
        {
            Assert.Equal(Show(first.TierLists[0]), Show(Assert.Single(next.TierLists)));
            Assert.True(next.Sites[0].KeptOld);
            Assert.NotEqual(SiteState.Ok, next.Sites[0].State);
        }
    }

    [Fact]
    public void Stored_and_loaded_again_also_from_a_file_without_tier_lists()
    {
        var store = new DataStore(folder);
        File.WriteAllText(Path.Combine(folder, "web.json"), """{"Builds":[{"Id":"b","CharacterId":"1","Source":"Kaiden"}],"Teams":[],"Sites":[]}""");
        var old = store.LoadWeb();
        Assert.Equal((1, 0), (old.Builds.Count, old.TierLists.Count));
        var list = new TierList { Source = BuildSource.Kaiden, Url = "https://guide.test/", Kind = TierListKind.Characters, Tiers = [new("S+", [new("1", "DPS", "A6")]), new("S", [])] };
        store.SaveWeb(old with { TierLists = [list] });
        Assert.Equal(JsonSerializer.Serialize(list), JsonSerializer.Serialize(store.LoadWeb().TierLists.Single()));
    }
}
