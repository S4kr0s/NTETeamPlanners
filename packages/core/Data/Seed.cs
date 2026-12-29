using System.IO.Compression;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>Start content for a first start without internet: the catalog, the file list and all pictures in one zip.</summary>
public static class Seed
{
    /// <summary>Every picture the catalog names.</summary>
    public static List<string> Icons(Catalog catalog)
    {
        var characters = catalog.Characters.Values.Concat(catalog.OtherForms.Values).ToList();
        return [.. characters.SelectMany(c => (IEnumerable<string?>)[c.Icon, c.Portrait, .. c.Tags.Select(t => t.Icon), .. c.Skills.Select(s => s.Icon),
                .. c.Awakenings.Concat(c.Resonances).Select(a => a.Icon), .. c.CityAbilities.Select(a => a.Icon)])
            .Concat(catalog.LearnedForms.Values.Select(f => f.Icon))
            .Concat(catalog.Arcs.Values.Select(a => a.Icon))
            .Concat(catalog.Sets.Values.Select(s => s.Icon))
            .Concat(catalog.Gear.Values.Select(g => g.Icon))
            .Concat(catalog.Items.Values.Select(i => i.Icon))
            .Concat(catalog.Stats.Values.Select(s => s.Icon))
            .Concat(catalog.Elements.Values.Concat(catalog.ArcTypes.Values).Select(l => l.Icon))
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Loads all pictures into the store. Returns the paths that have none.</summary>
    public static async Task<List<string>> LoadIconsAsync(Catalog catalog, IconStore icons, IProgress<(string Step, double Fraction)>? progress = null)
    {
        var all = Icons(catalog);
        var done = 0;
        var files = await Task.WhenAll(all.Select(async path =>
        {
            var file = await icons.GetAsync(path).ConfigureAwait(false);
            progress?.Report(("Icons", (double)Interlocked.Increment(ref done) / all.Count));
            return (path, file);
        })).ConfigureAwait(false);
        return [.. files.Where(f => f.file is null).Select(f => f.path)];
    }

    /// <summary>Packs what a store holds, without any account data.</summary>
    public static void Pack(DataStore store, string zip) => Files.Write(zip, stream =>
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var file in (string[])[Path.Combine(store.Folder, "catalog.json"), store.FileListPath])
            if (File.Exists(file)) archive.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.SmallestSize);
        if (Directory.Exists(store.IconFolder)) foreach (var icon in Directory.GetFiles(store.IconFolder, "*.png").Order(StringComparer.Ordinal))
            archive.CreateEntryFromFile(icon, "icons/" + Path.GetFileName(icon), CompressionLevel.NoCompression);
    });

    /// <summary>Fills an empty store. Files that are already there stay. The catalog comes last: once it is there, everything is.</summary>
    public static void Unpack(Stream zip, DataStore store)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        foreach (var entry in archive.Entries.Where(e => e.Name != "").OrderBy(e => e.FullName == "catalog.json"))
        {
            var target = Path.Combine(entry.FullName.StartsWith("icons/", StringComparison.Ordinal) ? store.IconFolder : store.Folder, entry.Name);
            if (File.Exists(target)) continue;
            using var from = entry.Open();
            Files.Write(target, from.CopyTo);
        }
    }
}
