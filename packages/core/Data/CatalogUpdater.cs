using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

public enum UpdateOutcome { UpToDate, Updated, Refused, Offline }

/// <param name="Catalog">The catalog to use now: the new one, or the old one if there was no update.</param>
/// <param name="Detail">Why an update was refused or failed.</param>
public sealed record UpdateResult(UpdateOutcome Outcome, Catalog? Catalog, string Detail = "");

/// <summary>Looks for a new version of the game data and replaces the catalog when the new one is sound.</summary>
public sealed partial class CatalogUpdater(HttpClient http, DataStore store, SourceSettings? settings = null)
{
    readonly SourceSettings _settings = settings ?? new();

    public async Task<UpdateResult> UpdateAsync(IProgress<(string Step, double Fraction)>? progress = null, bool force = false, CancellationToken cancel = default)
    {
        var old = store.LoadCatalog();
        try
        {
            progress?.Report(("Version", 0));
            var (revision, version) = await NewestAsync(cancel).ConfigureAwait(false);
            // Without the commit only the version tells whether something changed.
            var same = old is not null && (revision != "" ? revision == old.SourceRevision : version == old.GameVersion);
            if (same && old!.Format == Catalog.CurrentFormat && !force) return new(UpdateOutcome.UpToDate, old);

            var files = new GitHubFiles(http, _settings, revision, store.FileListPath);
            var catalog = await CatalogBuilder.BuildAsync(files, version, revision, progress, cancel).ConfigureAwait(false);
            if (Problem(old, catalog) is { } problem && !(Problem(old, catalog, needed: true) is null && RefusedFor() > Patience)) return new(UpdateOutcome.Refused, old, problem);
            File.Delete(RefusedFile);
            store.SaveCatalog(catalog);
            return new(UpdateOutcome.Updated, catalog);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && e is HttpRequestException or IOException or TaskCanceledException or JsonException)
        {
            return new(UpdateOutcome.Offline, old, e.Message);
        }
    }

    /// <summary>
    /// A loss that lasts is a change of the game and not a mistake. After this time the new data is taken as it is, as long
    /// as everything a plan needs is there. Otherwise one section dropped by the game would stop all updates for good.
    /// </summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromDays(14);
    string RefusedFile => Path.Combine(store.Folder, "refused.txt");

    /// <summary>Since when new data has been refused without a break.</summary>
    TimeSpan RefusedFor()
    {
        if (File.Exists(RefusedFile) && DateTime.TryParse(File.ReadAllText(RefusedFile), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since)) return DateTime.UtcNow - since;
        File.WriteAllText(RefusedFile, DateTime.UtcNow.ToString("O"));
        return TimeSpan.Zero;
    }

    /// <summary>Commit and game version. The commit is empty when GitHub's API gives no answer, for example because of its hourly limit.</summary>
    public async Task<(string Revision, string Version)> NewestAsync(CancellationToken cancel = default)
    {
        var revision = "";
        try
        {
            if (await Http.GetAsync(http, $"{_settings.ApiUrl}/commits/{_settings.Branch}", cancel).ConfigureAwait(false) is { } commit)
            {
                using var doc = JsonDocument.Parse(commit);
                revision = doc.RootElement.S("sha");
            }
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && e is HttpRequestException or JsonException or TaskCanceledException) { }
        var readme = await Http.GetAsync(http, $"{_settings.FilesUrl}/{(revision == "" ? _settings.Branch : revision)}/README.md", cancel).ConfigureAwait(false);
        var match = VersionLine().Match(readme is null ? "" : Encoding.UTF8.GetString(readme));
        return (revision, match.Success ? match.Groups[1].Value.Trim() : "");
    }

    /// <summary>One count per section, so that a table that is missing, renamed or half uploaded shows as a loss.</summary>
    /// <param name="Always">Without it no plan is possible, so not even the first catalog may lack it.</param>
    /// <param name="Keep">How much of the old count must still be there.</param>
    sealed record Section(string Name, Func<Catalog, int> Count, bool Always = false, double Keep = 0.8);

    static readonly Section[] Sections =
    [
        new("characters", c => c.Characters.Count, true),
        new("arcs", c => c.Arcs.Count, true),
        new("items", c => c.Items.Count, true),
        new("gear", c => c.Gear.Count, true),
        new("sets", c => c.Sets.Count, true),
        new("stats", c => c.Stats.Count, true),
        new("translated names", c => c.Characters.Values.Select(x => x.Name).Concat(c.Arcs.Values.Select(x => x.Name)).Concat(c.Items.Values.Select(x => x.Name)).Count(n => n.De is not null), true),
        // What the upgrades are made of. Without these something unfinished looks finished.
        new("ascensions", c => c.Characters.Values.Sum(x => x.Ascensions.Count), true),
        new("skill steps", c => c.Characters.Values.Sum(x => x.Skills.Sum(s => s.Steps.Count)), true),
        new("arc ascensions", c => c.Arcs.Values.Sum(x => x.Ascensions.Count), true),
        new("experience levels", c => c.ExpTables.Values.Sum(x => x.Length), true),
        new("experience items", c => c.Items.Values.Count(x => x.Exp > 0), true),
        // Costs are counted apart from the steps: a step without its costs looks free.
        new("ascension costs", c => c.Characters.Values.Sum(x => x.Ascensions.Sum(a => a.Cost.Count)), true),
        new("skill costs", c => c.Characters.Values.Sum(x => x.Skills.Sum(s => s.Steps.Sum(t => t.Cost.Count))), true),
        new("arc ascension costs", c => c.Arcs.Values.Sum(x => x.Ascensions.Sum(a => a.Cost.Count)), true),
        new("experience item costs", c => c.Items.Values.Sum(x => x.UseCost.Count), true),
        new("awakenings", c => c.Characters.Values.Sum(x => x.Awakenings.Count)),
        new("awakening costs", c => c.Characters.Values.Sum(x => x.Awakenings.Sum(a => a.Cost.Count))),
        new("resonances", c => c.Characters.Values.Sum(x => x.Resonances.Count)),
        new("city ability levels", c => c.Characters.Values.Sum(x => x.CityAbilities.Sum(a => a.Levels.Count))),
        new("city ability costs", c => c.Characters.Values.Sum(x => x.CityAbilities.Sum(a => a.Levels.Sum(l => l.Cost.Count)))),
        new("arc refinements", c => c.Arcs.Values.Sum(x => x.Refinements.Count)),
        new("arc refinement costs", c => c.Arcs.Values.Sum(x => x.Refinements.Sum(r => r.Cost.Count))),
        new("arc stats", c => c.Arcs.Values.Sum(x => x.Stats.Count)),
        new("other forms", c => c.OtherForms.Count),
        new("elements", c => c.Elements.Count),
        new("arc types", c => c.ArcTypes.Count),
        new("bond levels", c => c.Characters.Values.Sum(x => x.MaxBond)),
        new("consoles", c => c.Characters.Values.Count(x => x.Grid.Length > 0)),
        new("console bonuses", c => c.Characters.Values.Count(x => x.GridBonus is not null)),
        new("gear main stats", c => c.Gear.Values.Sum(x => x.MainStats.Count)),
        new("gear shapes", c => c.Gear.Values.Count(x => x.Shape.Count > 0)),
        new("set shapes", c => c.Sets.Values.Sum(x => x.ShapeIds.Count)),
        new("set bonuses", c => c.Sets.Values.Sum(x => x.Bonuses.Count(b => b.Description.En != ""))),
        new("skill texts", c => c.Characters.Values.Sum(x => x.Skills.Count(s => s.Description.En != ""))),
        new("awakening texts", c => c.Characters.Values.Sum(x => x.Awakenings.Count(a => a.Description.En != ""))),
        new("arc effect texts", c => c.Arcs.Values.Sum(x => x.Effects.Count(e => e.En != ""))),
        new("item sources", c => c.Items.Values.Count(x => x.Sources.Count > 0)),
        new("pictures", c => Seed.Icons(c).Count),
        new("recommendations", c => c.GameBuilds.Count),
        new("recommended arcs", c => c.GameBuilds.Count(b => b.Arcs.Count > 0)),
        new("recommended sets", c => c.GameBuilds.Count(b => b.Sets.Count > 0)),
        new("recommended stats", c => c.GameBuilds.Sum(b => b.MainStats.Count + b.SubStats.Count)),
        new("recommended skill levels", c => c.GameBuilds.Sum(b => b.SkillLevels.Count)),
        new("recommended layouts", c => c.GameBuilds.Count(b => b.Layout.Count > 0)),
        new("recipes", c => c.Recipes.Count),
        new("box contents", c => c.Items.Values.Sum(x => x.Choices?.Count ?? 0)),
        new("learned forms", c => c.LearnedForms.Count),
        new("gifts", c => c.Gifts.Count),
        // Offers for a limited time end without anything being wrong.
        new("gift prices", c => c.Gifts.Count(g => g.Offers.Count > 0), Keep: 0.5),
    ];

    /// <summary>Incomplete data must not replace a good catalog. Null if the new one has all that the old one had.</summary>
    internal static string? Problem(Catalog? old, Catalog fresh, bool needed = false)
    {
        foreach (var section in Sections.Where(s => s.Always || !needed))
        {
            var now = section.Count(fresh);
            var before = old is null ? 0 : section.Count(old);
            if (now == 0 && (section.Always || before > 0)) return $"no {section.Name}";
            if (now < section.Keep * before) return $"only {now} {section.Name} instead of {before}";
        }
        return null;
    }

    [GeneratedRegex(@"Version:\s*(.+)", RegexOptions.IgnoreCase)] private static partial Regex VersionLine();
}
