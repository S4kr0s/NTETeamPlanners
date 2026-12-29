using System.Diagnostics;
using NtePlanner.Core.Capture;
using NtePlanner.Core.Data;
using NtePlanner.Core.Decode;

static class Decoding
{
    /// <summary>Plays recordings in order, says when the login would have counted as complete, and writes the account into a data folder of the app, using its catalog.</summary>
    public static int Replay(string folder, string[] files)
    {
        var store = new DataStore(folder);
        var reader = new AccountReader(store.LoadCatalog() is { } catalog ? new CatalogIds(catalog) : null);
        DateTime? start = null, complete = null;
        var packets = 0;
        var clock = new Stopwatch();
        foreach (var p in files.SelectMany(Pcap.Read).OrderBy(p => p.Time))
        {
            start ??= p.Time;
            packets++;
            clock.Start();
            reader.Feed(p);
            if (complete is null && reader.IsComplete(p.Time)) complete = p.Time;
            clock.Stop();
        }
        clock.Start();
        reader.Finish();
        var account = reader.Build();
        clock.Stop();
        var progress = reader.Progress;
        Console.WriteLine($"{packets} packets in {clock.Elapsed.TotalMilliseconds:0} ms");
        Console.WriteLine($"complete after {(complete - start)?.TotalSeconds.ToString("0.0") ?? "-"} s, last new thing at {(progress.LastNew - start)?.TotalSeconds:0.0} s");
        Console.WriteLine($"{account.Characters.Count} characters, {account.Arcs.Count} arcs, {account.Gear.Count} gear, {account.Items.Count} items, {account.Teams.Count} teams");
        Console.WriteLine($"skills of {account.Characters.Count(c => c.Skills.Count > 0)}, bond of {account.Characters.Count(c => c.Bond is not null)}, stats of {account.Characters.Count(c => c.Stats.Count > 0)} characters");
        Console.WriteLine($"worn: {account.Arcs.Count(a => a.CharacterId is not null)} arcs, {account.Gear.Count(g => g.CharacterId is not null)} gear, {account.Gear.Count(g => g.Cells.Count > 0)} with cells; locked {account.Gear.Count(g => g.Locked == true)}");
        Console.WriteLine($"gaps: {(account.Gaps.Count == 0 ? "none" : string.Join("; ", account.Gaps.Select(g => g.En)))}");
        store.SaveAccount(account);
        return 0;
    }

    /// <summary>Every list of records in a recording: when, how many were announced, how many were read.</summary>
    public static int Batches(string file, string tables)
    {
        var ids = new TableIds(tables);
        var reader = new AccountReader(ids);
        DateTime? start = null;
        reader.BatchRead += (c, m, b, batch) =>
        {
            var kinds = batch.Records.GroupBy(r => r.GetType().Name.Replace("Record", "")).Select(g => $"{g.Count()} {g.Key}");
            var odd = batch.Records.Where(r => r.Count != 0 && ids.KindOf(r.Id) is var k && k != (r switch { CharacterRecord => IdKind.Character, ArcRecord => IdKind.Arc, GearRecord => IdKind.Gear, _ => IdKind.Item })).Select(r => $"{r.Id}:{ids.KindOf(r.Id)}");
            Console.WriteLine($"{c.Number} {(m.Time - start!.Value).TotalSeconds,6:0.0}s ch{m.Channel} {(b.Unpacked ? "packed" : "plain ")} announced {batch.Announced} read {string.Join(", ", kinds)}{(batch.Incomplete > 0 ? $", INCOMPLETE {batch.Incomplete}" : "")} {(batch.Records.Count(r => r.Count == 0) is > 0 and var z ? $"zero {z}" : "")} {string.Join(" ", odd)}");
        };
        foreach (var p in Pcap.Read(file)) { start ??= p.Time; reader.Feed(p); }
        reader.Finish();
        foreach (var s in reader.Stores)
        {
            Console.WriteLine($"flags: locked {s.Records.Values.OfType<GearRecord>().Count(g => g.Locked)}, discarded {s.Records.Values.OfType<GearRecord>().Count(g => g.Discarded)}");
            Console.WriteLine($"store: {s.Records.Count} records, {s.Count<CharacterRecord>()} characters, {s.Count<ArcRecord>()} arcs, {s.Count<GearRecord>()} gear, {s.Plain} items; missing {s.Missing}, incomplete {s.Incomplete}, last new {(s.LastNew - start)?.TotalSeconds:0.0} s");
            foreach (var g in s.Records.Values.OfType<CharacterRecord>().GroupBy(c => c.Id).Where(g => g.Count() > 1)) Console.WriteLine($"  twice: {g.Key}");
            var c = s.Records.Values.OfType<CharacterRecord>().ToList();
            Console.WriteLine($"  character instances {string.Join(" ", c.Select(x => $"{x.Id}={(uint)x.Instance}/{x.Instance >> 32}"))}");
        }
        return 0;
    }

    public static int Transport(string file)
    {
        var reader = new Connections();
        var kinds = new Dictionary<int, (int Count, long Bits, int Largest)>();
        reader.Received += (c, m) =>
        {
            var k = kinds.GetValueOrDefault(m.Channel);
            kinds[m.Channel] = (k.Count + 1, k.Bits + m.Bits, Math.Max(k.Largest, m.Bits));
        };
        foreach (var p in Pcap.Read(file)) reader.Feed(p);
        reader.Finish();
        foreach (var c in reader.All)
        {
            var s = c.Stats;
            Console.WriteLine($"{c.Name}: {s.Packets} packets, {s.Clean} read to the end mark ({100.0 * s.Clean / Math.Max(1, s.Packets):0.00} %), {s.Unreadable} unreadable, {s.Repeated} repeated, {s.Missing} missing");
            Console.WriteLine($"  {s.Bunches} bunches, {s.Messages} messages, {s.LostMessages} damaged messages, {s.SkippedBunches} bunches given up");
        }
        foreach (var (channel, k) in kinds.OrderByDescending(k => k.Value.Bits).Take(12))
            Console.WriteLine($"  channel {channel}: {k.Count} messages, {k.Bits / 8} bytes, largest {k.Largest / 8}");
        return 0;
    }
}
