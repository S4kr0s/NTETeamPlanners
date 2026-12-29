using System.Text.Json.Serialization;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

/// <summary>Everything read from the websites. The app stores it as one file and hands it back at the next update.</summary>
public sealed record WebBuilds
{
    public List<Build> Builds { get; init; } = [];
    public List<TeamBuild> Teams { get; init; } = [];
    public List<TierList> TierLists { get; init; } = [];
    public List<SiteStatus> Sites { get; init; } = [];

    /// <summary>This, with everything of one site taken from <paramref name="fresh"/>.</summary>
    public WebBuilds With(BuildSource site, WebBuilds fresh) => new()
    {
        Builds = [.. Builds.Where(b => b.Source != site), .. fresh.Builds.Where(b => b.Source == site)],
        Teams = [.. Teams.Where(t => t.Source != site), .. fresh.Teams.Where(t => t.Source == site)],
        TierLists = [.. TierLists.Where(t => t.Source != site), .. fresh.TierLists.Where(t => t.Source == site)],
        Sites = [.. Sites.Where(s => s.Source != site), .. fresh.Sites.Where(s => s.Source == site)],
    };
}

[JsonConverter(typeof(JsonStringEnumConverter<SiteState>))]
public enum SiteState
{
    Ok,
    /// <summary>Some pages failed, or the site gave far less than last time and the old builds stay.</summary>
    Partly,
    NeedsUser,
    /// <summary>The site does not want to be read. The app only links to it.</summary>
    Refused,
    Failed,
}

public sealed record SiteStatus(BuildSource Source, string Name, string Url)
{
    public SiteState State { get; init; }
    public DateTime CheckedAt { get; init; }
    /// <summary>When builds were last taken over from this site.</summary>
    public DateTime? UpdatedAt { get; init; }
    public double Seconds { get; init; }
    public int Pages { get; init; }
    public int FailedPages { get; init; }
    public int Builds { get; init; }
    public int Teams { get; init; }
    public int TierLists { get; init; }
    /// <summary>True if builds of an earlier update are still in use.</summary>
    public bool KeptOld { get; init; }
    /// <summary>Names the site has and the game data does not know (yet).</summary>
    public List<string> Unknown { get; init; } = [];
    /// <summary>Technical reason in short, for the log.</summary>
    public string? Detail { get; init; }
}

public sealed record UpdateProgress(BuildSource Source, string Site, int Done, int Total);

/// <summary>One click: reads all sites side by side, each at its own pace. A site that fails never touches the others.</summary>
public sealed class BuildUpdater(SiteGate gate, IPageLoader plain, IPageLoader? browser = null, IReadOnlyList<SiteProfile>? sites = null)
{
    /// <summary>Less than this share of the last result means the reading broke, not that the site deleted its builds.</summary>
    const double LeastShare = 0.6;

    public async Task<WebBuilds> UpdateAsync(Catalog catalog, WebBuilds? previous, IProgress<UpdateProgress>? progress, CancellationToken ct, IReadOnlyCollection<BuildSource>? only = null)
    {
        previous ??= new();
        var profiles = sites ?? SiteProfile.All;
        var results = await Task.WhenAll(profiles.Select(s => only is null || only.Contains(s.Source) ? Safe(s) : Task.FromResult(Kept(previous, s))));
        var read = profiles.Select(s => s.Source).ToHashSet();
        return new()
        {
            Builds = [.. previous.Builds.Where(b => !read.Contains(b.Source)), .. results.SelectMany(r => r.Builds)],
            Teams = [.. previous.Teams.Where(t => !read.Contains(t.Source)), .. results.SelectMany(r => r.Teams)],
            TierLists = [.. previous.TierLists.Where(t => !read.Contains(t.Source)), .. results.SelectMany(r => r.TierLists)],
            Sites = [.. results.SelectMany(r => r.Sites)],
        };

        async Task<WebBuilds> Safe(SiteProfile site)
        {
            var start = DateTime.UtcNow;
            try { return await SiteAsync(site, catalog, Kept(previous, site), progress, start, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                return Keep(Kept(previous, site), Status(site, start) with { State = SiteState.Failed, Detail = e.Message });
            }
        }
    }

    static WebBuilds Kept(WebBuilds all, SiteProfile site) => new()
    {
        Builds = [.. all.Builds.Where(b => b.Source == site.Source)],
        Teams = [.. all.Teams.Where(t => t.Source == site.Source)],
        TierLists = [.. all.TierLists.Where(t => t.Source == site.Source)],
        Sites = [.. all.Sites.Where(s => s.Source == site.Source)],
    };

    static SiteStatus Status(SiteProfile site, DateTime start) => new(site.Source, site.Name, site.Home.ToString()) { CheckedAt = start, Seconds = Math.Round((DateTime.UtcNow - start).TotalSeconds, 1) };

    static WebBuilds Keep(WebBuilds old, SiteStatus status) => old with
    {
        Sites = [status with { Builds = old.Builds.Count, Teams = old.Teams.Count, TierLists = old.TierLists.Count, KeptOld = old.Builds.Count + old.Teams.Count + old.TierLists.Count > 0, UpdatedAt = old.Sites.FirstOrDefault()?.UpdatedAt }],
    };

    async Task<WebBuilds> SiteAsync(SiteProfile site, Catalog catalog, WebBuilds old, IProgress<UpdateProgress>? progress, DateTime start, CancellationToken ct)
    {
        var loader = site.Browser ? browser : plain;
        if (loader is null) return Keep(old, Status(site, start) with { State = SiteState.Failed, Detail = "no browser" });
        progress?.Report(new(site.Source, site.Name, 0, 0));
        var names = new Names(catalog);
        var reader = new PageReader(catalog, names);
        var finder = new PageFinder(site, names, reader);
        var robots = await gate.RobotsAsync(site.Home, ct);
        var (links, problem, closed) = await finder.LinksAsync(plain, loader, robots.Sitemaps, ct);
        var pages = finder.Pages(links);
        if (pages.Count == 0 || closed) return Keep(old, Status(site, start) with { State = StateOf(problem), Detail = problem?.Detail ?? "no pages found" });

        var builds = new List<Build>();
        var teams = new List<TeamBuild>();
        var tierLists = new List<TierList>();
        var ranked = new List<TeamBuild>();
        var strangers = new List<string>();
        var failed = new List<FoundPage>();
        PageResult? stop = null;
        for (var i = 0; i < pages.Count; i++)
        {
            progress?.Report(new(site.Source, site.Name, i, pages.Count));
            var result = await loader.LoadAsync(pages[i].Url, ct);
            if (result.Status is PageStatus.NeedsUser or PageStatus.Refused)
            {
                // No second knock on a closed door.
                stop = result;
                break;
            }
            if (result.Status == PageStatus.NotFound) continue;
            if (result.Status != PageStatus.Ok)
            {
                failed.Add(pages[i]);
                problem = result;
                continue;
            }
            var outline = Outline.Parse(result.Html, pages[i].Url, PageReader.HeadKind);
            if (pages[i].TierList)
            {
                var (lists, listed, unknown) = reader.TierLists(outline, site.Source, start);
                tierLists.AddRange(lists);
                ranked.AddRange(listed);
                strangers.AddRange(unknown);
            }
            if (pages[i].Team)
            {
                var about = pages[i].Character;
                teams.AddRange(reader.Teams(outline, site.Source, start, about is null ? null : catalog.Characters.GetValueOrDefault(about)?.Name.En ?? about));
            }
            else if (pages[i].Character is { } character)
            {
                var (b, t) = reader.Character(outline, character, site.Source, start);
                builds.AddRange(b);
                teams.AddRange(t);
            }
        }
        progress?.Report(new(site.Source, site.Name, pages.Count, pages.Count));
        if (stop is not null) return Keep(old, Status(site, start) with { State = StateOf(stop), Pages = pages.Count, Detail = stop.Detail });

        // The tier list knows the tier of a team that its own page may not say.
        var tiers = ranked.Where(t => t.Tier is not null).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Tier);
        teams = [.. PageReader.Merge(teams).Select(t => t.Tier is null && tiers.TryGetValue(t.Id, out var tier) ? t with { Tier = tier } : t)];
        teams.AddRange(Missing(ranked, teams));
        // A page that did not load says nothing about its content: its old builds stay.
        var missing = failed.Select(p => p.Character ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rescued = old.Builds.Where(b => missing.Contains(b.CharacterId)).ToList();
        builds.AddRange(rescued);
        var failedUrls = failed.Select(p => p.Url.ToString()).ToHashSet();
        teams.AddRange(old.Teams.Where(t => t.Url is not null && failedUrls.Contains(t.Url) && !teams.Any(n => n.Id == t.Id)));

        // The same for tier lists: a page that failed, or suddenly ranks far less, leaves the old lists in use.
        var keptLists = old.TierLists.Where(t => failedUrls.Contains(t.Url)).ToList();
        tierLists.AddRange(keptLists);
        var lostLists = Entries(tierLists) < LeastShare * Entries(old.TierLists);
        if (lostLists) (tierLists, keptLists) = (old.TierLists, old.TierLists);

        var status = Status(site, start) with
        {
            Pages = pages.Count, FailedPages = failed.Count,
            Unknown = [.. pages.Select(p => p.Character).Where(c => c is not null && !catalog.Characters.ContainsKey(c)).Select(c => c!).Concat(strangers).Distinct()],
        };
        // Compared by how much was found in total, so a lost field counts like lost builds.
        if (builds.Sum(b => b.Confidence) < LeastShare * old.Builds.Sum(b => b.Confidence) || builds.Count == 0)
            return Keep(old with { TierLists = tierLists, Teams = [.. old.Teams, .. Missing(ranked, old.Teams)] }, status with { State = old.Builds.Count > 0 ? SiteState.Partly : SiteState.Failed, Detail = $"only {builds.Count} builds readable, last time {old.Builds.Count}" });
        var lostTeams = old.Teams.Count >= 5 && teams.Count < LeastShare * old.Teams.Count;
        if (lostTeams) teams = [.. old.Teams, .. Missing(ranked, old.Teams)];
        return new()
        {
            Builds = builds,
            Teams = teams,
            TierLists = tierLists,
            Sites = [status with
            {
                State = failed.Count > 0 || lostTeams || lostLists ? SiteState.Partly : SiteState.Ok, UpdatedAt = start, Builds = builds.Count, Teams = teams.Count, TierLists = tierLists.Count,
                KeptOld = rescued.Count > 0 || lostTeams || keptLists.Count > 0, Detail = lostTeams ? "far fewer teams than last time" : lostLists ? "far fewer tier list entries than last time" : problem?.Detail,
            }],
        };
    }

    static int Entries(List<TierList> lists) => lists.Sum(l => l.Tiers.Sum(t => t.Entries.Count));

    /// <summary>Teams a tier list names that are not among the others, so every entry leads to a team.</summary>
    static List<TeamBuild> Missing(List<TeamBuild> ranked, List<TeamBuild> teams) => [.. PageReader.Merge(ranked).Where(r => !teams.Any(t => t.Id == r.Id))];

    static SiteState StateOf(PageResult? problem) => problem?.Status switch
    {
        PageStatus.NeedsUser => SiteState.NeedsUser,
        PageStatus.Refused => SiteState.Refused,
        _ => SiteState.Failed,
    };
}
