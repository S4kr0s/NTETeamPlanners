using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NtePlanner.Core.Web;

public sealed record FoundPage(Uri Url, string? Character, bool Team)
{
    /// <summary>The page may rank characters, items or teams in tiers.</summary>
    public bool TierList { get; init; }
}

/// <summary>Finds a site's build pages through its sitemap and overview pages.</summary>
public sealed partial class PageFinder(SiteProfile site, Names names, PageReader reader)
{
    const int MostSitemaps = 40, FewestCharacters = 5, MostTierLists = 8;

    [GeneratedRegex("href\\s*=\\s*[\"']([^\"'#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Href();

    /// <summary>All addresses the site lists. "Closed" if a page asked for a person: then no other page is tried. Sitemaps are made for programs, so they are asked for plainly on every site.</summary>
    public async Task<(List<Uri> Links, PageResult? Problem, bool Closed)> LinksAsync(IPageLoader plain, IPageLoader pages, IEnumerable<Uri> sitemaps, CancellationToken ct)
    {
        var links = new HashSet<Uri>();
        PageResult? problem = null;
        var closed = false;
        var open = new Queue<Uri>(sitemaps.DefaultIfEmpty(new(site.Home, "/sitemap.xml")));
        for (var read = 0; open.Count > 0 && read < MostSitemaps; read++)
        {
            var map = await plain.LoadAsync(open.Dequeue(), ct);
            if (map.Status != PageStatus.Ok)
            {
                problem ??= map;
                continue;
            }
            foreach (var (url, isMap) in Locations(map.Html))
                if (isMap) open.Enqueue(url);
                else links.Add(url);
        }
        var few = Characters(links).Count < FewestCharacters;
        if (few || TierLists(links).Count == 0)
            foreach (var page in site.Overviews.Prepend(site.Home))
            {
                var result = await pages.LoadAsync(page, ct);
                if (result.Status != PageStatus.Ok)
                {
                    closed = result.Status == PageStatus.NeedsUser;
                    if (few || closed) problem = result;
                    if (result.Status is PageStatus.NeedsUser or PageStatus.Refused) break;
                    continue;
                }
                foreach (Match m in Href().Matches(result.Html))
                    if (Uri.TryCreate(result.Url, System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), out var url) && url.Host == site.Home.Host) links.Add(new(url.GetLeftPart(UriPartial.Path)));
            }
        return ([.. links.Concat(site.TierPages).Where(l => l.Host == site.Home.Host)], problem, closed);
    }

    static IEnumerable<(Uri Url, bool Map)> Locations(string xml)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException) { yield break; }
        var maps = doc.Root?.Name.LocalName == "sitemapindex";
        foreach (var e in doc.Root?.Elements().Elements().Where(e => e.Name.LocalName == "loc") ?? [])
            if (Uri.TryCreate(e.Value.Trim(), UriKind.Absolute, out var url)) yield return (url, maps);
    }

    /// <summary>The pages worth loading, one build page per character.</summary>
    public List<FoundPage> Pages(IReadOnlyCollection<Uri> links)
    {
        var characters = Characters(links);
        if (characters.Count < FewestCharacters) characters = Guess(links);
        var teams = links.Select(l => (Url: l, Match: site.TeamPage?.Match(l.AbsolutePath))).Where(x => x.Match?.Success == true)
            .Select(x => new FoundPage(x.Url, x.Match!.Groups["name"].Success ? NameOf(x.Match.Groups["name"].Value) : null, true)).DistinctBy(p => p.Url);
        var pages = characters.Concat(teams).ToList();
        foreach (var url in TierLists(links))
        {
            var known = pages.FindIndex(p => p.Url == url);
            if (known < 0) pages.Add(new(url, null, false) { TierList = true });
            else pages[known] = pages[known] with { TierList = true };
        }
        return pages;
    }

    /// <summary>Addresses that say "tier list", and overviews of all teams, which sites also sort by tier. Of translations the shortest address counts.</summary>
    List<Uri> TierLists(IEnumerable<Uri> links) =>
        [.. links.Where(l => l.AbsolutePath.StartsWith(site.Home.AbsolutePath.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
            .Select(l => (Url: l, Name: Words.Key(Uri.UnescapeDataString(l.AbsolutePath.Trim('/').Split('/')[^1]))))
            .Where(x => IsTierList(x.Name)).GroupBy(x => x.Name).Select(g => (g.FirstOrDefault(x => site.TierPages.Contains(x.Url)) is { Url: not null } known ? known : g.MinBy(x => x.Url.AbsolutePath.Length)).Url)
            .OrderByDescending(site.TierPages.Contains).ThenBy(u => u.AbsolutePath.Length).Take(MostTierLists)];

    static bool IsTierList(string name) => $" {name} " is var n && name.Split(' ').Length <= 6
        && (n.Contains(" tier list") || n.Contains(" tierlist") || n.Contains(" team") && Lexicon.TopicOf(name, true) == Topic.Team);

    List<FoundPage> Characters(IEnumerable<Uri> links) =>
        [.. links.Select(l => (Url: l, Match: site.CharacterPage.Match(l.AbsolutePath))).Where(x => x.Match.Success)
            .Select(x => new FoundPage(x.Url, NameOf(x.Match.Groups["name"].Value), false)).DistinctBy(p => p.Character)];

    // The site has new addresses: per character the shortest address below the game's home that is about builds.
    List<FoundPage> Guess(IEnumerable<Uri> links) =>
        [.. links.Where(l => l.AbsolutePath.StartsWith(site.Home.AbsolutePath, StringComparison.OrdinalIgnoreCase))
            .Select(l => (Url: l, Id: reader.CharacterOfLink(l.ToString()))).Where(x => x.Id is not null)
            .GroupBy(x => x.Id!).Select(g => new FoundPage(g.OrderByDescending(x => x.Url.AbsolutePath.Contains("build", StringComparison.OrdinalIgnoreCase)).ThenBy(x => x.Url.AbsolutePath.Length).First().Url, g.Key, false))];

    /// <summary>Character id for a name in an address. A name the catalog does not know yet becomes its own id.</summary>
    string NameOf(string slug)
    {
        var words = Words.Of(Uri.UnescapeDataString(slug));
        var hits = names.Find(NameKind.Character, words);
        if (hits.Count > 0 && hits[0].From == 0 && hits[^1].To == words.Count) return hits[0].Id;
        var name = string.Join(' ', words.Select(w => char.ToUpperInvariant(w.Text[0]) + w.Text[1..]));
        names.AddCharacter(name);
        return name;
    }
}
