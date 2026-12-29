using System.Net;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.Tests.Web;

public sealed class SiteTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("nte-web-").FullName;
    readonly FakeWeb web = new();
    readonly HttpClient http;
    readonly SiteGate gate;

    public SiteTests()
    {
        http = new(web);
        gate = new(http, TimeSpan.Zero);
    }

    public void Dispose() => Directory.Delete(folder, true);

    HttpPageLoader Loader() => new(http, gate, folder, TimeSpan.FromMilliseconds(1));

    static readonly SiteProfile Good = new(BuildSource.NteBuild, "good", new("https://good.test/")) { CharacterPage = new("^/characters/(?<name>[^/]+)/build$") };
    static readonly SiteProfile Closed = new(BuildSource.Prydwen, "closed", new("https://closed.test/")) { CharacterPage = new("^/c/(?<name>[^/]+)$"), Browser = true };

    static readonly string[] Slugs = ["mira-vale", "ember", "corvin", "juno", "marrowell", "pike"];

    static string Page(string name) => $"<title>{name} Build</title><h1>{name}</h1><h2>Arcs</h2><p>Day Trip</p><h2>Sets</h2><p>Tin Parade</p>";

    void Site(string path = "/characters/{0}/build", string[]? slugs = null)
    {
        web.Page("https://good.test/robots.txt", "User-agent: *\nDisallow: /api/\nSitemap: https://good.test/map.xml");
        web.Page("https://good.test/map.xml", "<urlset>" + string.Concat((slugs ?? Slugs).Select(s => $"<url><loc>https://good.test{string.Format(path, s)}</loc></url>")) + "<url><loc>https://good.test/characters/mira-vale/materials</loc></url></urlset>");
        foreach (var s in slugs ?? Slugs) web.Page("https://good.test" + string.Format(path, s), Page(s.Replace('-', ' ')));
    }

    [Fact]
    public void Robots_rules()
    {
        var r = Robots.Parse("User-agent: Other\nDisallow: /\n\nUser-agent: *\nAllow: /\nAllow: /api/open\nDisallow: /api/\nDisallow: /*?sort\nDisallow: /end$\nCrawl-delay: 10\nSitemap: https://a.test/s.xml");
        Assert.Equal(TimeSpan.FromSeconds(10), r.CrawlDelay);
        Assert.Equal("https://a.test/s.xml", r.Sitemaps.Single().ToString());
        Assert.Equal([true, false, true, false, false, true], new[] { "/x", "/api/a", "/api/open/a", "/l?sort=1", "/end", "/end/more" }.Select(p => r.Allows(new("https://a.test" + p))));
        Assert.False(Robots.Parse("User-agent: game-data-client\nDisallow: /\nUser-agent: *\nAllow: /").Allows(new("https://a.test/x")));
    }

    [Fact]
    public async Task Loader_says_who_it_is_asks_for_changes_only_and_keeps_out()
    {
        web.Page("https://a.test/robots.txt", "User-agent: *\nDisallow: /no");
        web.Page("https://a.test/p", "<title>Page</title>", "\"v1\"");
        Assert.False((await Loader().LoadAsync(new("https://a.test/p"), default)).FromCache);
        var again = await Loader().LoadAsync(new("https://a.test/p"), default);
        Assert.Equal((true, "<title>Page</title>"), (again.FromCache, again.Html));
        Assert.All(web.Asked, r => Assert.Equal(SiteGate.UserAgent, r.Headers.UserAgent.ToString()));
        var asked = web.Asked.Count;
        Assert.Equal(PageStatus.Refused, (await Loader().LoadAsync(new("https://a.test/no/x"), default)).Status);
        Assert.Equal(asked, web.Asked.Count);
    }

    [Fact]
    public async Task Loader_tries_again_after_an_error_but_not_against_a_check()
    {
        var calls = 0;
        web.Pages["https://a.test/p"] = r => ++calls < 3 ? new(HttpStatusCode.ServiceUnavailable) { RequestMessage = r } : new(HttpStatusCode.OK) { Content = new StringContent("ok"), RequestMessage = r };
        Assert.Equal(PageStatus.Ok, (await Loader().LoadAsync(new("https://a.test/p"), default)).Status);
        web.Pages["https://a.test/check"] = r => { calls++; return new(HttpStatusCode.Forbidden) { Content = new StringContent("<title>Just a moment...</title>"), RequestMessage = r }; };
        calls = 0;
        Assert.Equal(PageStatus.NeedsUser, (await Loader().LoadAsync(new("https://a.test/check"), default)).Status);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Requests_to_one_site_wait_for_each_other()
    {
        web.Page("https://a.test/robots.txt", "User-agent: *\nCrawl-delay: 0.2");
        web.Page("https://a.test/p", "x");
        var loader = Loader();
        var start = DateTime.UtcNow;
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => loader.LoadAsync(new("https://a.test/p"), default)));
        Assert.True(DateTime.UtcNow - start >= TimeSpan.FromSeconds(0.55));
    }

    [Fact]
    public async Task One_closed_site_does_not_disturb_the_other()
    {
        Site();
        web.Page("https://closed.test/robots.txt", "Sitemap: https://closed.test/map.xml");
        web.Page("https://closed.test/map.xml", "<urlset>" + string.Concat(Slugs.Select(s => $"<url><loc>https://closed.test/c/{s}</loc></url>")) + "</urlset>");
        var browser = new CheckPage();
        var old = new WebBuilds { Builds = [new() { Id = "old", CharacterId = "1", Source = BuildSource.Prydwen, Confidence = 1 }, new() { Id = "own", CharacterId = "1", Source = BuildSource.Own }] };
        var result = await new BuildUpdater(gate, Loader(), browser, [Good, Closed]).UpdateAsync(MadeUp.Catalog(), old, null, default);
        Assert.Equal([SiteState.Ok, SiteState.NeedsUser], result.Sites.Select(s => s.State));
        Assert.Equal((6, 1, true), (result.Sites[0].Builds, result.Sites[1].Builds, result.Sites[1].KeptOld));
        Assert.Contains(result.Builds, b => b.Id == "old");
        Assert.Contains(result.Builds, b => b.Id == "own");
        Assert.Equal(1, browser.Asked);
    }

    sealed class CheckPage : IPageLoader
    {
        public int Asked;
        public Task<PageResult> LoadAsync(Uri url, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult(new PageResult(url, PageStatus.NeedsUser));
        }
    }

    [Fact]
    public async Task Far_fewer_builds_than_last_time_keep_the_old_ones()
    {
        Site();
        var updater = new BuildUpdater(gate, Loader(), null, [Good]);
        var first = await updater.UpdateAsync(MadeUp.Catalog(), null, null, default);
        foreach (var s in Slugs.Take(4)) web.Page($"https://good.test/characters/{s}/build", "<title>x</title><p>New design, nothing readable.</p>");
        var second = await updater.UpdateAsync(MadeUp.Catalog(), first, null, default);
        Assert.Equal((SiteState.Partly, true, 6), (second.Sites[0].State, second.Sites[0].KeptOld, second.Builds.Count));
        Assert.Equal(first.Sites[0].UpdatedAt, second.Sites[0].UpdatedAt);
    }

    [Fact]
    public async Task A_page_that_does_not_load_keeps_its_old_build()
    {
        Site();
        var updater = new BuildUpdater(gate, Loader(), null, [Good]);
        var first = await updater.UpdateAsync(MadeUp.Catalog(), null, null, default);
        web.Pages["https://good.test/characters/juno/build"] = r => new(HttpStatusCode.InternalServerError) { RequestMessage = r };
        var second = await updater.UpdateAsync(MadeUp.Catalog(), first, null, default);
        Assert.Equal((SiteState.Partly, 1, 6), (second.Sites[0].State, second.Sites[0].FailedPages, second.Builds.Count));
    }

    [Fact]
    public async Task Finds_pages_after_the_addresses_changed_and_new_characters()
    {
        Site("/heroes/{0}-build");
        var moved = await new BuildUpdater(gate, Loader(), null, [Good]).UpdateAsync(MadeUp.Catalog(), null, null, default);
        Assert.Equal(6, moved.Builds.Count);
        Site(slugs: [.. Slugs, "nova-lind"]);
        var grown = await new BuildUpdater(new(http, TimeSpan.Zero), Loader(), null, [Good]).UpdateAsync(MadeUp.Catalog(), null, null, default);
        Assert.Equal("Nova Lind", grown.Sites[0].Unknown.Single());
        Assert.Contains(grown.Builds, b => b.CharacterId == "Nova Lind");
    }
}
