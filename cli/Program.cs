using NtePlanner.Cli;
using NtePlanner.Core.Capture;
using NtePlanner.Core.Web;

switch (args)
{
    case ["record", var folder, ..]:
        Record(folder);
        return 0;
    case ["info", var file]:
        foreach (var g in Pcap.Read(file).GroupBy(p => (p.Source, p.SourcePort, p.Destination, p.DestinationPort)).OrderByDescending(g => g.Sum(p => p.Payload.Length)))
            Console.WriteLine($"{Ip(g.Key.Source)}:{g.Key.SourcePort} -> {Ip(g.Key.Destination)}:{g.Key.DestinationPort}  {g.Count()} packets, {g.Sum(p => p.Payload.Length)} bytes, {(g.Last().Time - g.First().Time).TotalSeconds:0.0} s");
        return 0;
    case ["catalog", "build", var folder]:
        return await CatalogCommands.Build(folder);
    case ["catalog", "show", var folder, var character]:
        return CatalogCommands.Show(folder, character);
    case ["catalog", "plan", var folder, var character, .. var arc]:
        return CatalogCommands.Plan(folder, character, arc.FirstOrDefault());
    case ["seed", var zip, .. var how]:
        return await CatalogCommands.Seed(zip, how is ["pictures"]);
    case ["web-tiers", var folder, var page]:
        return WebCommand.Tiers(folder, page);
    case ["replay", var folder, .. var files] when files.Length > 0:
        return Decoding.Replay(folder, files);
    case ["transport", var file]:
        return Decoding.Transport(file);
    case ["batches", var file, var tables]:
        return Decoding.Batches(file, tables);
    case ["explore", var file, .. var rest]:
        return Explore.Run(file, rest);
    case ["web-outline", var page]:
        foreach (var b in Outline.Parse(File.ReadAllText(page), new("https://example.com/"), PageReader.HeadKind).Blocks) Console.WriteLine($"{b.Kind}{(b.Level > 0 ? b.Level : "")}\t{b.Text}\t{b.Link}");
        return 0;
    case ["web", var folder, var site, .. var character]:
        return await WebCommand.RunAsync(folder, site, character.FirstOrDefault());
    default:
        Console.Error.WriteLine("""
            nteplanner-cli record <folder> | info <file>
              catalog build <folder> | catalog show <folder> <character> | catalog plan <folder> <character> [arc] | seed <zip> [pictures]
              replay <data folder> <file> … | transport <file> | batches <file> <tables> | explore <file> …
              web <data folder> <site> [character] | web-outline <page> | web-tiers <data folder> <page>
            """);
        return 2;
}

static string Ip(uint a) => $"{a >> 24}.{a >> 16 & 255}.{a >> 8 & 255}.{a & 255}";

// Keeps the first three minutes of every new game connection, one file each.
static void Record(string folder)
{
    if (!OperatingSystem.IsWindows()) return;
    Directory.CreateDirectory(folder);
    using var log = new StreamWriter(Path.Combine(folder, "record.log"), true) { AutoFlush = true };
    using var listener = new Listener();
    log.WriteLine($"{DateTime.Now:s} listening on {string.Join(", ", listener.Cards)}");
    var files = new Dictionary<string, (FileStream File, DateTime Start, int In, int Out)>();
    var report = DateTime.UtcNow.AddSeconds(20);
    foreach (var p in listener.Packets())
    {
        if (DateTime.UtcNow > report)
        {
            log.WriteLine($"{DateTime.Now:s} seen {listener.Seen}, dropped {listener.Dropped}, " + string.Join("; ", files.Select(f => $"{f.Key} in {f.Value.In} out {f.Value.Out}")));
            foreach (var f in files.Values) f.File.Flush();
            report = DateTime.UtcNow.AddMinutes(1);
        }
        if (p is null || p.SourcePort is 53 or 443 || p.DestinationPort is 53 or 443) continue;
        var outgoing = p.Source >> 24 is 10 or 192 or 172;
        var key = outgoing ? $"{p.SourcePort}-{Ip(p.Destination)}-{p.DestinationPort}" : $"{p.DestinationPort}-{Ip(p.Source)}-{p.SourcePort}";
        if (!files.TryGetValue(key, out var e))
        {
            e = (new FileStream(Path.Combine(folder, $"{DateTime.Now:MMdd-HHmmss}-{key}.pcap"), FileMode.Create, FileAccess.Write, FileShare.Read), p.Time, 0, 0);
            Pcap.WriteHeader(e.File);
            log.WriteLine($"{DateTime.Now:s} new connection {key}");
        }
        if (p.Time - e.Start < TimeSpan.FromMinutes(3)) Pcap.Write(e.File, p);
        files[key] = outgoing ? e with { Out = e.Out + 1 } : e with { In = e.In + 1 };
    }
}
