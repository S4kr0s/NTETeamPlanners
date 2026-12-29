using System.Globalization;
using System.Text;
using NtePlanner.Core.Capture;
using NtePlanner.Core.Decode;

/// <summary>Searches a recording for things whose place is not known yet. Output is private account data: keep it out of the repo.</summary>
static class Explore
{
    sealed record Part(int Number, double Time, Message Message, int Index, Block Block)
    {
        public string Where => $"#{Number}{(Index > 0 ? $".{Index}" : "")} {Time,6:0.0}s ch{Message.Channel}{(Message.Opens ? " open" : "")} {Block.Bits}b";
    }

    public static int Run(string file, string[] args)
    {
        var parts = Read(file);
        switch (args)
        {
            case ["messages", .. var rest]:
                foreach (var p in parts.Where(p => rest.Length == 0 || p.Message.Channel == int.Parse(rest[0]))) Console.WriteLine($"{p.Where} {Names(p, 12)}");
                return 0;
            case ["texts", .. var rest]:
                foreach (var g in parts.SelectMany(p => Search.Texts(p.Block.Data, p.Block.Bits).Select(t => (p, t)))
                    .Where(x => x.t.Value.Length >= 3 && (rest.Length == 0 || x.t.Value.Contains(rest[0], StringComparison.OrdinalIgnoreCase)))
                    .GroupBy(x => x.t.Value).OrderBy(g => g.Key))
                    Console.WriteLine($"{g.Key}  x{g.Count()}  channels {string.Join(",", g.Select(x => x.p.Message.Channel).Distinct().Order())}  first {g.First().p.Where} @{g.First().t.Start}");
                return 0;
            case ["values", .. var rest]:
                foreach (var p in parts)
                    foreach (var t in Search.Texts(p.Block.Data, p.Block.Bits))
                    {
                        if (rest.Length > 0 && !t.Value.Contains(rest[0], StringComparison.OrdinalIgnoreCase)) continue;
                        // A named value: text, counter, size in bytes, that many bytes.
                        var r = new BitReader(p.Block.Data, p.Block.Bits, t.End);
                        if (r.UInt() > 1000) continue;
                        var size = r.Int();
                        if (r.Failed || size is < 0 or > 1 << 20 || size * 8L > r.Left) continue;
                        var raw = r.Take(size * 8);
                        Console.WriteLine($"{p.Where} {t.Value} [{size}] {Show(raw)}");
                    }
                return 0;
            case ["number", var text, .. var rest]:
                var number = long.Parse(text, CultureInfo.InvariantCulture);
                foreach (var width in rest.Length > 0 ? rest.Select(int.Parse).ToArray() : [32])
                    foreach (var p in parts)
                    {
                        var at = Find(p.Block, (ulong)number, width);
                        if (at.Count > 0) Console.WriteLine($"{p.Where} {width} bits at {string.Join(" ", at.Take(12))} {Names(p, 5)}");
                    }
                return 0;
            case ["together", .. var words]:
                // Messages that hold several of the given texts or numbers (numbers as 32 bit), closest groups first.
                var hits = new List<(int Span, string Line)>();
                foreach (var p in parts)
                {
                    var texts = Search.Texts(p.Block.Data, p.Block.Bits);
                    var all = words.SelectMany((w, i) => texts.Where(t => t.Value.Equals(w, StringComparison.OrdinalIgnoreCase)).Select(t => (At: t.Start, i))
                        .Concat(long.TryParse(w, out var n) ? Find(p.Block, (ulong)n, 32).Select(a => (At: a, i)) : [])).OrderBy(x => x.At).ToList();
                    var best = (Span: int.MaxValue, From: 0);
                    for (var i = 0; i < all.Count; i++)
                    {
                        var seen = new HashSet<int>();
                        for (var j = i; j < all.Count; j++)
                            if (seen.Add(all[j].i) && seen.Count == words.Length) { if (all[j].At - all[i].At < best.Span) best = (all[j].At - all[i].At, all[i].At); break; }
                    }
                    if (best.Span < int.MaxValue) hits.Add((best.Span, $"{p.Where} within {best.Span} bits from {best.From} {Names(p, 6)}"));
                }
                foreach (var h in hits.OrderBy(h => h.Span).Take(40)) Console.WriteLine(h.Line);
                return 0;
            case ["message", var which, .. var rest]:
                var part = parts.First(p => $"{p.Number}{(p.Index > 0 ? $".{p.Index}" : "")}" == which);
                Console.WriteLine(part.Where);
                Dump(part.Block, rest.Length > 0 ? int.Parse(rest[0]) : 0, rest.Length > 1 ? int.Parse(rest[1]) : int.MaxValue);
                return 0;
            case ["attributes", .. var rest]:
                // Runs of property number (one packed byte, rising) and 32-bit float, as Unreal sends changed properties.
                foreach (var p in parts.Where(p => p.Message.Channel > 4 && (rest.Length == 0 || $"{p.Number}" == rest[0])))
                    for (var at = 0; at + 200 < p.Block.Bits; at++)
                    {
                        var r = new BitReader(p.Block.Data, p.Block.Bits, at);
                        var run = new List<string>();
                        uint last = 0;
                        while (true)
                        {
                            var handle = r.Packed();
                            var value = r.Float();
                            if (r.Failed || handle <= last || handle - last > 60 || !float.IsFinite(value) || value != 0 && Math.Abs(value) is < 0.0001f or > 1e7f) break;
                            run.Add($"{handle}={value:0.####}");
                            last = handle;
                        }
                        if (run.Count < 5) continue;
                        Console.WriteLine($"{p.Where} @{at} {string.Join(" ", run)}");
                        at += run.Count * 40;
                    }
                return 0;
            case ["read", var which, var from, .. var types]:
                // Reads fields one after another: i, l, u16, b (bit), f, p (packed), n (name), t (text), or a number of bits to skip.
                var target = parts.First(p => $"{p.Number}{(p.Index > 0 ? $".{p.Index}" : "")}" == which);
                var reader = new BitReader(target.Block.Data, target.Block.Bits, int.Parse(from));
                foreach (var t in types)
                {
                    var at = reader.Position;
                    object value = t switch
                    {
                        "i" => reader.Int(), "l" => reader.Long(), "u16" => reader.UShort(), "u8" => reader.Byte(), "b" => reader.Bit(), "f" => reader.Float(),
                        "p" => reader.Packed(), "n" => reader.Name(), "t" => reader.Text(), _ => reader.Take(int.Parse(t)).Length,
                    };
                    Console.Write($"{at}:{t}={(reader.Failed ? "FAILED" : value)} ");
                }
                Console.WriteLine($"→ {reader.Position}");
                return 0;
            default:
                Console.Error.WriteLine("explore <pcap> messages [channel] | texts [part] | values [part of name] | number <n> [bits ...] | together <text or number> ... | message <n> [from bit] [bits] | attributes [n] | read <n> <from bit> <i|l|u16|u8|b|f|p|n|t|bits> ...");
                return 2;
        }
    }

    static List<Part> Read(string file)
    {
        var parts = new List<Part>();
        var connections = new Connections();
        DateTime? start = null;
        var number = 0;
        connections.Received += (_, m) =>
        {
            number++;
            var time = (m.Time - start!.Value).TotalSeconds;
            parts.Add(new(number, time, m, 0, new(m.Data, m.Bits, false)));
            var i = 0;
            foreach (var b in Search.Packed(m.Data, m.Bits)) parts.Add(new(number, time, m, ++i, b));
        };
        foreach (var p in Pcap.Read(file)) { start ??= p.Time; connections.Feed(p); }
        connections.Finish();
        return parts;
    }

    static string Names(Part p, int count)
    {
        var all = Search.Texts(p.Block.Data, p.Block.Bits).Where(t => t.Value.Length >= 3).ToList();
        return string.Join(" ", all.Take(count).Select(t => t.Value)) + (all.Count > count ? $" … {all.Count}" : "");
    }

    static List<int> Find(Block b, ulong value, int width)
    {
        var found = new List<int>();
        for (var at = 0; at + width <= b.Bits; at++)
            if (new BitReader(b.Data, b.Bits, at).Bits(width) == value) found.Add(at);
        return found;
    }

    static string Show(byte[] raw) => raw.Length switch
    {
        1 => $"{raw[0]}",
        4 => $"{BitConverter.ToInt32(raw)} / {BitConverter.ToSingle(raw):0.####}",
        8 => $"{BitConverter.ToInt64(raw)} / {BitConverter.ToDouble(raw):0.####}",
        _ => Convert.ToHexString(raw.AsSpan(0, Math.Min(raw.Length, 48))) + "  " + string.Join(" ", Search.Texts(raw, raw.Length * 8).Take(20).Select(t => t.Value)),
    };

    /// <summary>Texts in place, and what lies between them as bits (lowest first).</summary>
    static void Dump(Block b, int from, int count)
    {
        var end = (int)Math.Min(b.Bits, (long)from + count);
        var at = from;
        foreach (var t in Search.Texts(b.Data, b.Bits).Where(t => t.Value.Length >= 3 && t.Start >= from && t.Start < end))
        {
            if (t.Start < at) continue;
            Gap(b, at, t.Start);
            Console.WriteLine($"{t.Start,8}  \"{t.Value}\"");
            at = t.End;
        }
        Gap(b, at, end);
    }

    static void Gap(Block b, int from, int to)
    {
        for (var at = from; at < to; at += 128)
        {
            var line = new StringBuilder($"{at,8}  ");
            for (var i = at; i < Math.Min(to, at + 128); i++)
            {
                line.Append(new BitReader(b.Data, b.Bits, i).Bit() ? '1' : '0');
                if ((i - from) % 32 == 31) line.Append(' ');
            }
            Console.WriteLine(line);
        }
    }
}
