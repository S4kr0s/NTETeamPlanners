using System.Text.Json;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.Cli;

/// <summary>Reads one website (or the pages saved by an earlier run) and prints what was understood.</summary>
static class WebCommand
{
    /// <summary>The tier lists of one saved page.</summary>
    public static int Tiers(string data, string page)
    {
        if (new DataStore(data).LoadCatalog() is not { } catalog) return 1;
        string Name(string id) => catalog.Find(id)?.Name.En ?? id;
        var (lists, teams, unknown) = new PageReader(catalog, new Names(catalog)).TierLists(Outline.Parse(File.ReadAllText(page), new("https://page.test/"), PageReader.HeadKind), BuildSource.Prydwen, DateTime.UtcNow);
        foreach (var l in lists)
        {
            Console.WriteLine($"{l.Kind} \"{l.Title}\" {l.Mode} updated {l.UpdatedAt:yyyy-MM-dd}");
            foreach (var t in l.Tiers) Console.WriteLine($"  {t.Label}: " + string.Join("; ", t.Entries.Select(e => l.Kind == TierListKind.Teams && teams.FirstOrDefault(x => x.Id == e.Id) is { } team
                ? $"{team.Name.En} ({string.Join(", ", team.Slots.Select(s => string.Join("|", s.Alternatives.Prepend(s.CharacterId).Select(Name))))})" : $"{Name(e.Id)} {e.Role} {e.Note}")));
        }
        Console.WriteLine($"unknown: {string.Join(", ", unknown)}");
        return 0;
    }

    public static async Task<int> RunAsync(string data, string site, string? character)
    {
        var store = new DataStore(data);
        if (store.LoadCatalog() is not { } catalog)
        {
            Console.Error.WriteLine("no catalog there, make one with: catalog build <data folder>");
            return 1;
        }
        var profile = SiteProfile.All.FirstOrDefault(p => p.Source.ToString().Equals(site, StringComparison.OrdinalIgnoreCase) || p.Name.StartsWith(site, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            Console.Error.WriteLine($"sites: {string.Join(", ", SiteProfile.All.Select(p => p.Source.ToString().ToLowerInvariant()))}");
            return 2;
        }
        var folder = Path.Combine(data, "web");
        Directory.CreateDirectory(folder);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var gate = new SiteGate(http);
        IPageLoader loader = new HttpPageLoader(http, gate, Path.Combine(folder, "cache"));
        // Second run on the same pages without asking the site again.
        if (Environment.GetEnvironmentVariable("NTE_OFFLINE") == "1") loader = new Saved(Path.Combine(folder, "pages"));
        else loader = new Saving(loader, Path.Combine(folder, "pages"));
        var previous = store.LoadWeb();
        var progress = new Progress<UpdateProgress>(p => Console.Error.Write($"\r{p.Site} {p.Done}/{p.Total}   "));
        var result = await new BuildUpdater(gate, loader).UpdateAsync(catalog, previous, progress, default, [profile.Source]);
        Console.Error.WriteLine();
        // Saved pages are for trying the reader, their result stays beside the real one.
        if (Environment.GetEnvironmentVariable("NTE_OFFLINE") == "1") File.WriteAllText(Path.Combine(folder, $"offline-{profile.Source}.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions(DataStore.Options) { WriteIndented = true }));
        else store.SaveWeb(result);

        string Character(string id) => catalog.Characters.TryGetValue(id, out var c) ? c.Name.En : $"?{id}";
        string Stat(string id) => catalog.Stats[id].Name.En;
        string Picks(List<Pick> picks, Func<string, string> name) => string.Join(" > ", picks.Select(p => name(p.Id) + (p.Note is null ? "" : $" [{p.Note}]")));
        var wanted = character is null ? null : Words.Key(character);
        var builds = result.Builds.Where(b => b.Source == profile.Source && (wanted is null || Words.Key(Character(b.CharacterId)).Contains(wanted))).OrderBy(b => Character(b.CharacterId)).ToList();
        foreach (var b in builds)
        {
            var skills = catalog.Characters.GetValueOrDefault(b.CharacterId)?.Skills ?? [];
            Console.WriteLine($"\n{Character(b.CharacterId)} ({b.CharacterId})  {b.Name.En}  tier {b.Tier ?? "-"}  roles {string.Join(", ", b.Roles)}  updated {b.UpdatedAt:yyyy-MM-dd}  sure {b.Confidence:0.00}  {b.Url}");
            Console.WriteLine($"  arcs    {Picks(b.Arcs, id => catalog.Arcs.TryGetValue(id, out var a) ? a.Name.En : $"?{id}")}");
            Console.WriteLine($"  sets    {Picks(b.Sets, id => catalog.Sets.TryGetValue(id, out var s) ? s.Name.En : $"?{id}")}");
            Console.WriteLine($"  main    {string.Join(" > ", b.MainStats.Select(Stat))}");
            Console.WriteLine($"  sub     {string.Join(" > ", b.SubStats.Select(g => string.Join(" = ", g.Select(Stat))))}");
            Console.WriteLine($"  skills  {string.Join(" > ", b.SkillPriority.Select(id => skills.FirstOrDefault(s => s.Id == id)?.Name.En ?? id))}");
            Console.WriteLine($"  awaken  {string.Join(" > ", b.Awakenings.Select(a => $"A{a}"))}");
            if (b.StatGoals.Count > 0) Console.WriteLine($"  goals   {string.Join(", ", b.StatGoals.Select(g => $"{Stat(g.StatId)} {g.Value}"))}");
        }
        Console.WriteLine();
        foreach (var t in result.Teams.Where(t => t.Source == profile.Source && (wanted is null || t.Slots.Any(s => Words.Key(Character(s.CharacterId)).Contains(wanted)))))
            Console.WriteLine($"team {t.Tier ?? "-",-5} {t.Name.En,-34} {string.Join(" + ", t.Slots.Select(s => Character(s.CharacterId) + (s.Role is null ? "" : $" ({s.Role})") + (s.Alternatives.Count == 0 ? "" : $" or {string.Join("/", s.Alternatives.Select(Character))}")))}");
        foreach (var list in result.TierLists.Where(t => t.Source == profile.Source))
        {
            string Name(string id) => list.Kind switch
            {
                TierListKind.Arcs => catalog.Arcs.TryGetValue(id, out var a) ? a.Name.En : $"?{id}",
                TierListKind.Sets => catalog.Sets.TryGetValue(id, out var s) ? s.Name.En : $"?{id}",
                TierListKind.Teams => result.Teams.FirstOrDefault(t => t.Id == id) is { } t ? $"{t.Name.En} [{string.Join(", ", t.Slots.Select(s => Character(s.CharacterId)))}]" : $"?{id}",
                _ => Character(id),
            };
            Console.WriteLine($"\ntier list {list.Kind}: \"{list.Title}\"  mode {list.Mode ?? "-"}  updated {list.UpdatedAt:yyyy-MM-dd}  {list.Tiers.Sum(t => t.Entries.Count)} entries  {list.Url}");
            foreach (var tier in list.Tiers)
                Console.WriteLine($"  {tier.Label,-5} {string.Join(", ", tier.Entries.Select(e => Name(e.Id) + (e.Role is null ? "" : $" ({e.Role})") + (e.Note is null ? "" : $" [{e.Note}]")))}");
        }
        var status = result.Sites.Single(s => s.Source == profile.Source);
        Console.WriteLine($"\n{status}");
        Console.WriteLine($"unknown: {string.Join(", ", status.Unknown)}");
        if (builds.Count > 0)
        {
            string Rate(Func<Build, bool> has) => $"{builds.Count(has)}/{builds.Count}";
            Console.WriteLine($"found: arcs {Rate(b => b.Arcs.Count > 0)}, sets {Rate(b => b.Sets.Count > 0)}, main {Rate(b => b.MainStats.Count > 0)}, sub {Rate(b => b.SubStats.Count > 0)}, skills {Rate(b => b.SkillPriority.Count > 0)} (all four {Rate(b => b.SkillPriority.Count == 4)}), awakenings {Rate(b => b.Awakenings.Count > 0)}, tier {Rate(b => b.Tier is not null)}, roles {Rate(b => b.Roles.Count > 0)}, date {Rate(b => b.UpdatedAt is not null)}");
        }
        return 0;
    }

    static string FileOf(string folder, Uri url) => Path.Combine(folder, string.Concat((url.Host + url.PathAndQuery).Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + ".html");

    sealed class Saving(IPageLoader inner, string folder) : IPageLoader
    {
        public async Task<PageResult> LoadAsync(Uri url, CancellationToken ct)
        {
            var result = await inner.LoadAsync(url, ct);
            Directory.CreateDirectory(folder);
            if (result.Status == PageStatus.Ok) await File.WriteAllTextAsync(FileOf(folder, url), result.Html, ct);
            return result;
        }
    }

    sealed class Saved(string folder) : IPageLoader
    {
        public Task<PageResult> LoadAsync(Uri url, CancellationToken ct) => Task.FromResult(File.Exists(FileOf(folder, url))
            ? new PageResult(url, PageStatus.Ok, File.ReadAllText(FileOf(folder, url)), FromCache: true)
            : new PageResult(url, PageStatus.NotFound));
    }
}
