using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

static class CatalogCommands
{
    public static async Task<int> Build(string folder)
    {
        var store = new DataStore(folder);
        using var http = Http.Create();
        var result = await new CatalogUpdater(http, store).UpdateAsync(new Printer(), force: true);
        Console.Error.WriteLine();
        if (result.Outcome != UpdateOutcome.Updated)
        {
            Console.Error.WriteLine($"{result.Outcome}: {result.Detail}");
            return 1;
        }
        var c = result.Catalog!;
        Console.WriteLine($"{c.GameVersion} {c.SourceRevision}");
        Console.WriteLine($"{c.Characters.Count} characters ({c.Characters.Values.Count(x => x.Released)} released), {c.OtherForms.Count} other forms, {c.Arcs.Count} arcs, {c.Gear.Count} gear, {c.Sets.Count} sets, {c.Items.Count} items, {c.Stats.Count} stats, {c.GameBuilds.Count} recommendations, {c.Recipes.Count} recipes");
        foreach (var group in c.Items.Values.GroupBy(i => i.Category).OrderBy(g => g.Key)) Console.WriteLine($"  {group.Key}: {group.Count()}");
        Console.WriteLine($"{c.Warnings.Count} warnings");
        foreach (var warning in c.Warnings) Console.WriteLine($"  {warning}");
        return 0;
    }

    public static async Task<int> Seed(string zip, bool pictures)
    {
        var folder = Directory.CreateTempSubdirectory("nteplanner-seed-").FullName;
        try
        {
            if (await Build(folder) != 0) return 1;
            var store = new DataStore(folder);
            var catalog = store.LoadCatalog()!;
            using var http = Http.Create();
            var icons = new IconStore(new GitHubFiles(http, new SourceSettings(), catalog.SourceRevision, store.FileListPath), store.IconFolder);
            var missing = !pictures ? [] : await NtePlanner.Core.Data.Seed.LoadIconsAsync(catalog, icons, new Printer());
            Console.Error.WriteLine();
            NtePlanner.Core.Data.Seed.Pack(store, zip);
            Console.WriteLine($"{(pictures ? NtePlanner.Core.Data.Seed.Icons(catalog).Count : 0)} icons, {missing.Count} missing, {new FileInfo(zip).Length / 1_000_000.0:0.0} MB");
            foreach (var path in missing) Console.WriteLine($"  {path}");
            return 0;
        }
        finally { Directory.Delete(folder, true); }
    }

    public static int Show(string folder, string character)
    {
        var catalog = new DataStore(folder).LoadCatalog();
        var c = catalog?.Find(character);
        if (catalog is null || c is null) { Console.Error.WriteLine("not found"); return 1; }
        string Name(string item) => catalog.Items.GetValueOrDefault(item)?.Name.En ?? item;
        string Costs(IEnumerable<Cost> costs) => string.Join(", ", costs.Select(x => $"{x.Count:#,0} {Name(x.ItemId)}"));
        string Needs(IEnumerable<Requirement> r) => string.Concat(r.Select(x => $"\n    needs [{x.Kind}] {x.Description.En} | {x.Description.De}"));

        Console.WriteLine($"{c.Id} {c.Name.En} | {c.Name.De}  {c.Rarity} {catalog.Elements.GetValueOrDefault(c.ElementId)?.Name.En} {catalog.ArcTypes.GetValueOrDefault(c.ArcTypeId)?.Name.En}  released {c.Released} {c.ReleasesAt}  {string.Join(", ", c.Tags.Select(t => t.Name.En))}");
        foreach (var a in c.Ascensions) Console.WriteLine($"  ascension {a.Stage}: to level {a.MaxLevel}, hunter {a.HunterLevel}: {Costs(a.Cost)}");
        foreach (var s in c.Skills)
        {
            Console.WriteLine($"  {s.Kind} {s.Id} {s.Name.En} | {s.Name.De}, max {s.MaxLevel}{Needs(s.Requirements)}\n    {s.Description.En.Replace("\n", "\n    ")}");
            foreach (var step in s.Steps) Console.WriteLine($"    -> {step.ToLevel} (ascension {step.NeedsAscension}, awakening {step.NeedsAwakening}): {Costs(step.Cost)}");
        }
        foreach (var a in c.Awakenings.Concat(c.Resonances)) Console.WriteLine($"  awakening {a.Order} {a.Name.En} | {a.Name.De}: {Costs(a.Cost)}{Needs(a.Requirements)}\n    {a.Description.En.Replace("\n", "\n    ")}");
        foreach (var a in c.CityAbilities)
            foreach (var l in a.Levels) Console.WriteLine($"  city {a.Name.En} {l.Level}: {l.Description.En} ({Costs(l.Cost)}){Needs(l.Requirements)}");
        foreach (var row in c.Grid) Console.WriteLine("  " + string.Concat(row.Select(x => x < 0 ? " ." : " #")));
        Console.WriteLine($"  {c.GridBonus?.En} | {c.GridBonus?.De}");
        foreach (var b in catalog.GameBuilds.Where(b => b.CharacterId == c.Id))
        {
            Console.WriteLine($"  game: arcs {string.Join(" > ", b.Arcs.Select(a => catalog.Arcs.GetValueOrDefault(a.Id)?.Name.En))}; set {string.Join(", ", b.Sets.Select(x => catalog.Sets[x.Id].Name.En))}; main {Stats(b.MainStats)}; sub {Stats(b.SubStats.SelectMany(x => x))}");
            Console.WriteLine($"    level {b.Level}, arc {b.ArcLevel}, gear {b.GearLevel}, skills {string.Join(", ", b.SkillLevels.Select(x => $"{x.Key} {x.Value}"))}");
            Console.WriteLine($"    layout {string.Join("; ", b.Layout.Select(m => $"{m.GearId} {string.Concat(m.Cells.Select(x => $"({x.Row},{x.Column})"))}"))}");
            foreach (var arc in b.Arcs.Select(a => catalog.Arcs.GetValueOrDefault(a.Id)).OfType<Arc>())
                Console.WriteLine($"    {arc.Name.En} | {arc.Name.De}: {arc.Effects.FirstOrDefault()?.En} | {arc.Effects.LastOrDefault()?.De} [{string.Join(", ", arc.Stats.Select(x => $"{x.StatId} {x.Low}-{x.High}"))}]{Needs(arc.Requirements)}");
        }
        return 0;
        string Stats(IEnumerable<string> ids) => string.Join(", ", ids.Select(i => catalog.Stats.GetValueOrDefault(i)?.Name.En ?? i));
    }

    /// <summary>What a new character with this arc needs to the maximum.</summary>
    public static int Plan(string folder, string character, string? arc)
    {
        var catalog = new DataStore(folder).LoadCatalog();
        if (catalog?.Find(character) is not { } c) { Console.Error.WriteLine("not found"); return 1; }
        var needs = Planner.For(null, null, [], catalog, new Target { CharacterId = c.Id, ArcId = arc });
        string Name(string item) => catalog.Items.GetValueOrDefault(item)?.Name.En ?? item;
        string Costs(IEnumerable<Cost> costs) => string.Join(", ", costs.Select(x => $"{x.Count:#,0} {Name(x.ItemId)}"));
        Console.WriteLine($"{c.Id} {c.Name.En}{(arc is null ? "" : $" with {catalog.Arcs.GetValueOrDefault(arc)?.Name.En ?? arc}")}");
        foreach (var part in needs.Parts) Console.WriteLine($"  {part.Kind} {part.Name.En} {part.From} -> {part.To}: {(part.Exp > 0 ? $"{part.Exp:#,0} EXP " : "")}{Costs(part.Cost)}");
        foreach (var exp in needs.Exp) Console.WriteLine($"  {exp.Category} {exp.Exp:#,0}: {Costs(exp.Items)} for {Costs(exp.UseCost)}, {exp.Surplus:#,0} too much");
        Console.WriteLine("  total");
        foreach (var item in needs.Items) Console.WriteLine($"    {item.Need,10:#,0} {Name(item.ItemId)}");
        foreach (var text in needs.NotRead) Console.WriteLine($"  not read: {text.En}");
        return 0;
    }

    sealed class Printer : IProgress<(string Step, double Fraction)>
    {
        public void Report((string Step, double Fraction) value) => Console.Error.Write($"\r{value.Fraction,5:0%} {value.Step,-60}");
    }
}
