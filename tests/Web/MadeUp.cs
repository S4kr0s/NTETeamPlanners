using System.Net;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.Tests.Web;

/// <summary>A made-up game: one character is called like an element, one arc like an everyday word, one skill like a heading.</summary>
static class MadeUp
{
    public static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    public static Catalog Catalog()
    {
        var c = new Catalog();
        foreach (var e in new[] { "Ember", "Tide" }) c.Elements[e] = new(e, new(e));
        void Person(string id, string name, string element) => c.Characters[id] = new()
        {
            Id = id, Name = new(name), ElementId = element,
            Skills =
            [
                new() { Id = $"GA_{id}_Melee", Order = 1, Name = new($"{name} Punch") }, new() { Id = $"GA_{id}_Skill", Order = 2, Name = new("Resonance") },
                new() { Id = $"GA_{id}_UltraSkill", Order = 3, Name = new("Last Train, Home") }, new() { Id = $"GA_{id}_QTE", Order = 4, Name = new("Hello Again") },
                new() { Id = $"GA_{id}_Passive", Order = 5, Kind = SkillKind.Passive, Name = new("Quiet Street") },
            ],
            Awakenings = [.. "First Light,Second Wind,Third Rail,Fourth Wall,Fifth Column,Sixth Sense".Split(',').Select((n, i) => new Awakening { Order = i + 1, Name = new(n) })],
        };
        Person("1", "Mira Vale", "Tide");
        Person("2", "Ember", "Ember");
        Person("3", "Corvin", "Tide");
        Person("4", "Juno", "Ember");
        Person("5", "Marrowell", "Ember");
        Person("6", "Pike", "Tide");
        foreach (var (id, name) in new[] { ("a1", "Day Trip"), ("a2", "Salt, Smoke and Stars"), ("a3", "The Paper Lantern"), ("a4", "Us.") }) c.Arcs[id] = new() { Id = id, Name = new(name) };
        foreach (var (id, name) in new[] { ("s1", "Harbor: Long Night"), ("s2", "Copper Garden"), ("s3", "Tin Parade") }) c.Sets[id] = new() { Id = id, Name = new(name) };
        foreach (var (id, name, percent) in new[]
                 {
                     ("AtkUp", "ATK Increase", true), ("AtkAdd", "ATK", false), ("HpUp", "HP Increase", true), ("HpAdd", "HP", false), ("Crit", "CRIT Rate", true), ("CritDmg", "CRIT DMG", true),
                     ("AnyDmg", "Universal DMG Bonus", true), ("TideDmg", "Tide DMG Bonus", true), ("EmberDmg", "Ember DMG Bonus", true), ("Cycle", "Cycle Intensity", false), ("Heal", "Healing Bonus", true),
                 }) c.Stats[id] = new() { Id = id, Name = new(name), Percent = percent };
        return c;
    }

    public static (Build? Build, List<TeamBuild> Teams) Read(string html, string character = "1", string title = "Mira Vale Build")
    {
        var catalog = Catalog();
        var page = Outline.Parse($"<html><head><title>{title}</title></head><body>{html}</body></html>", new("https://guide.test/characters/mira-vale/build"), PageReader.HeadKind);
        var (builds, teams) = new PageReader(catalog, new Names(catalog)).Character(page, character, BuildSource.NteBuild, Now);
        return (builds.SingleOrDefault(), teams);
    }

    public static List<Build> ReadAll(string html)
    {
        var catalog = Catalog();
        var page = Outline.Parse(html, new("https://guide.test/characters/mira-vale"), PageReader.HeadKind);
        return new PageReader(catalog, new Names(catalog)).Character(page, "1", BuildSource.NteBuild, Now).Builds;
    }

    public static List<TeamBuild> ReadTeams(string html)
    {
        var catalog = Catalog();
        return new PageReader(catalog, new Names(catalog)).Teams(Outline.Parse(html, new("https://guide.test/teams/x"), PageReader.HeadKind), BuildSource.Kaiden, Now);
    }

    public static string Line(TeamBuild t) => $"{t.Name.En} [{t.Tier}] " + string.Join(" + ", t.Slots.Select(s => $"{s.CharacterId}:{s.Role}{(s.Alternatives.Count > 0 ? "|" + string.Join(",", s.Alternatives) : "")}"));
    public static string Groups(Build b) => string.Join(" > ", b.SubStats.Select(g => string.Join("=", g)));
}

/// <summary>Answers requests from a table, "status" or page text, and writes down what was asked.</summary>
sealed class FakeWeb : HttpMessageHandler
{
    public readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> Pages = [];
    public readonly List<HttpRequestMessage> Asked = [];

    public void Page(string url, string html, string? etag = null) => Pages[url] = r =>
    {
        if (etag is not null && r.Headers.IfNoneMatch.Any(t => t.Tag == etag)) return new(HttpStatusCode.NotModified) { RequestMessage = r };
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html), RequestMessage = r };
        if (etag is not null) response.Headers.ETag = new(etag);
        return response;
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Asked) Asked.Add(request);
        return Task.FromResult(Pages.TryGetValue(request.RequestUri!.ToString(), out var page) ? page(request) : new(HttpStatusCode.NotFound) { RequestMessage = request });
    }
}
