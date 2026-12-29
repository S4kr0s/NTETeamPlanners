using System.Text;
using NtePlanner.Core.Capture;

namespace NtePlanner.Tests.Decode;

/// <summary>Writes bits, lowest first: the counterpart of the reader. All data in these tests is made up.</summary>
sealed class BitWriter
{
    readonly List<byte> data = [];
    public int Count { get; private set; }
    public byte[] Data => [.. data];

    public BitWriter Bits(ulong value, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if ((Count & 7) == 0) data.Add(0);
            if ((value >> i & 1) != 0) data[^1] |= (byte)(1 << (Count & 7));
            Count++;
        }
        return this;
    }

    public BitWriter Bit(bool value) => Bits(value ? 1u : 0, 1);
    public BitWriter U16(int value) => Bits((ulong)value, 16);
    public BitWriter Int(long value) => Bits((uint)value, 32);
    public BitWriter Long(ulong value) => Bits(value, 64);
    public BitWriter Float(float value) => Bits(BitConverter.SingleToUInt32Bits(value), 32);
    public BitWriter Packed(uint value)
    {
        do { Bits((value & 127) << 1 | (value > 127 ? 1u : 0), 8); value >>= 7; } while (value > 0);
        return this;
    }
    public BitWriter Text(string value)
    {
        if (value.Length == 0) return Int(0);
        if (value.Any(c => c > 126))
        {
            Int(-value.Length - 1);
            foreach (var c in value) Bits(c, 16);
            return Bits(0, 16);
        }
        Int(value.Length + 1);
        foreach (var b in Encoding.Latin1.GetBytes(value)) Bits(b, 8);
        return Bits(0, 8);
    }
    public BitWriter Name(string? value, int number = 0) => value is null ? Bit(true).Packed(0) : Bit(false).Text(value).Int(number);
    public BitWriter Add(byte[] source, int bits, int from = 0)
    {
        for (var i = from; i < from + bits; i++) Bits((ulong)(source[i >> 3] >> (i & 7) & 1), 1);
        return this;
    }
}

/// <summary>Records as the game sends them since 1.6.</summary>
static class Fake
{
    public static readonly long Day = new DateTime(2026, 5, 4, 10, 0, 0).Ticks;
    public static ulong Id(uint n) => n | (ulong)(n + 7) << 32;

    public static BitWriter Head(this BitWriter w, string id, ulong instance, int count = 1, int number = 0, long? acquired = null) =>
        w.Name(id, number).Long(instance).Int(count).Long(0).Bits((ulong)(acquired ?? Day), 64).Long(0);

    public static BitWriter Item(this BitWriter w, string id, uint n, int count, int number = 0) =>
        w.Head(id, Id(n), count, number).U16(0).U16(0).U16(0).Bits(0, 64).Bits(0, 64);

    public static BitWriter Arc(this BitWriter w, string id, uint n, int level = 80, int ascension = 6, int refinement = 1, ulong wearer = 0, int shift = 0) =>
        w.Head(id, Id(n)).Bits(0, shift).U16(0).U16(1).Int(level).Int(ascension).Int(refinement).Bit(true).Long(wearer).Bits(0, 80);

    public static BitWriter Gear(this BitWriter w, string id, uint n, int level = 20, ulong wearer = 0, bool locked = false, string[]? main = null, (string, float)[]? sub = null, int extra = 16, int shift = 0)
    {
        main ??= ["AtkAdd", "HPMaxAdd"];
        sub ??= [("CritBase", 0.05f), ("AtkUp", 0.025f)];
        w.Head(id, Id(n)).Bits(0, shift).U16(0).U16(0).U16(1).Int(level).Long(wearer).Int(0).Bit(locked).Bit(false).U16(0).Bits(0, extra).U16(main.Length);
        foreach (var m in main) w.Name(m);
        w.U16(sub.Length);
        foreach (var (s, v) in sub) w.Name(s).Float(v);
        return w.Bits(0, 160);
    }

    public static BitWriter Character(this BitWriter w, string id, uint n, int level = 80, int ascension = 6, int awakening = 2, ulong arc = 0,
        (string, int)[]? skills = null, string[]? passives = null, (string, int)[]? city = null, (string Id, uint N, (int, int)[] Cells)[]? modules = null, long? acquired = null, int shift = 0)
    {
        w.Head(id, Id(n), 1, 0, acquired).Bits(0, shift).U16(1).Int(level).Int(ascension).Long(arc).Int(awakening);
        w.Float(1).Float(20000 + n).Float(100).Float(50).Float(0).Int(1655955456).Float(10).Float(100).Bit(false).Int(3600);
        skills ??= [("GA_Test_Melee", 10), ("GA_Test_Skill", 7)];
        w.U16(skills.Length);
        foreach (var (s, l) in skills) w.Name(s).Name("Ability.Melee").Int(l);
        w.U16(7).U16(7);
        for (var i = 0; i < 6; i++) w.Int(-1).Name(null).Long(0).Bit(false).Int(0).Int(i).Int(0);
        foreach (var m in modules ?? [])
            for (var i = 0; i < m.Cells.Length; i++) w.Int(1).Name(m.Id).Long(Id(m.N)).Bit(i == 0).Int(m.Cells[i].Item1).Int(m.Cells[i].Item2).Int(0);
        // The cartridge is listed like a cell but without "first".
        w.Int(1).Name("Set_orange").Long(Id(99)).Bit(false).Int(0).Int(0).Int(0);
        w.U16(passives?.Length ?? 0);
        foreach (var p in passives ?? []) w.Name(p[..^2], p[^1] - '0' + 1);
        w.U16(city?.Length ?? 0);
        foreach (var (c, l) in city ?? []) w.Name(c).Int(l);
        return w.Bits(0, 200);
    }

    public static BitWriter Team(this BitWriter w, string name, params (string Id, uint N)[] members)
    {
        w.Bit(false).Text(name).Bits(0, 64).U16(4);
        for (var i = 0; i < 4; i++) if (i < members.Length) w.Name(members[i].Id).Long(Id(members[i].N)); else w.Name(null).Long(0);
        return w;
    }

    public static BitWriter Bond(this BitWriter w, string id, int level) =>
        w.Text(id).Int(level * 900).Int(level).Int(0).Bits(0, 8).Text("None").Text("None").Int(0).Int(3).Bits(1, 8).Bits(1, 8).Bits(0, 8).Int(0);

    /// <summary>A list in a packed envelope at an odd position, as the login uses it.</summary>
    public static BitWriter Envelope(BitWriter list, int shift = 13)
    {
        var packed = Lz4Pack(list.Data);
        var w = new BitWriter().Bits(0x1A5F, shift).U16(packed.Length + 11).Bits(3, 8).Bits(1, 8).Int(list.Count).Int(0x5EED);
        foreach (var b in packed) w.Bits(b, 8);
        return w.Bits(0, 8).Bits(5, 105);
    }

    /// <summary>A small greedy packer, so that the tests have real back references.</summary>
    public static byte[] Lz4Pack(byte[] data)
    {
        var output = new List<byte>();
        var last = new Dictionary<uint, int>();
        int at = 0, start = 0;
        void Length(int n) { for (n -= 15; n >= 0; n -= 255) output.Add((byte)Math.Min(n, 255)); }
        while (at + 12 < data.Length)
        {
            var key = BitConverter.ToUInt32(data, at);
            var hit = last.TryGetValue(key, out var from) && at - from < 65536;
            last[key] = at;
            if (!hit) { at++; continue; }
            var match = 4;
            while (at + match < data.Length - 5 && data[from + match] == data[at + match]) match++;
            var literals = at - start;
            output.Add((byte)(Math.Min(literals, 15) << 4 | Math.Min(match - 4, 15)));
            if (literals >= 15) Length(literals);
            output.AddRange(data[start..at]);
            output.Add((byte)(at - from)); output.Add((byte)(at - from >> 8));
            if (match - 4 >= 15) Length(match - 4);
            at += match;
            start = at;
        }
        var rest = data.Length - start;
        output.Add((byte)(Math.Min(rest, 15) << 4));
        if (rest >= 15) Length(rest);
        output.AddRange(data[start..]);
        return [.. output];
    }
}

/// <summary>A game server that turns messages into packets.</summary>
sealed class FakeServer(ushort port = 30000, int packet = 16380, int bunch = 1020, bool longInfo = true, int identity = 0b01010)
{
    readonly Dictionary<int, int> sequences = [];
    readonly HashSet<int> open = [];
    public DateTime Time = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    public List<UdpPacket> Sent { get; } = [];

    public FakeServer Send(BitWriter message, int channel = 3, int piece = 6000, bool reliable = true)
    {
        var pieces = (message.Count + piece - 1) / piece;
        for (var i = 0; i < pieces; i++)
        {
            var w = new BitWriter();
            var opens = open.Add(channel);
            w.Bit(opens);
            if (opens) w.Bit(true).Bit(false);
            w.Bit(false).Bit(reliable).Packed((uint)channel).Bit(false).Bit(false).Bit(pieces > 1);
            if (reliable)
            {
                var s = sequences.GetValueOrDefault(channel, bunch);
                sequences[channel] = s + 1;
                w.Bits((ulong)(s & 1023), 10);
            }
            if (pieces > 1) w.Bit(i == 0).Bit(false).Bit(i == pieces - 1);
            if (reliable || opens) w.Bit(true).Packed(102);
            var bits = Math.Min(piece, message.Count - i * piece);
            w.Bits((ulong)bits, 13).Add(message.Data, bits, i * piece);
            Packet(w);
        }
        return this;
    }

    public UdpPacket Packet(BitWriter bunches)
    {
        var w = new BitWriter().Bits((ulong)identity, 5).Bit(false).Bits(1, 4).Bits(77, 14).Bits((ulong)(packet++ & 16383), 14).Bits(0, 64);
        w.Bit(true).Bits(500, 10).Bit(longInfo);
        if (longInfo) w.Bits(33, 8);
        return Datagram(w.Add(bunches.Data, bunches.Count).Bit(true).Bit(true));
    }

    /// <summary>What the server answers before a new connection.</summary>
    public FakeServer Handshake()
    {
        for (var i = 0; i < 2; i++) Datagram(new BitWriter().Bits((ulong)identity, 5).Bit(true).Bits(0x5A5A5A5A5A5A, 48).Bits(0x1234567890ABCDEF, 64).Bits(0x1234567890ABCDEF, 64).Bits(0x5A5A5A5A5A5A, 64).Bits(0x1234567890ABCDEF, 64).Bits(1, 64).Bit(true));
        return this;
    }

    public UdpPacket Datagram(BitWriter w)
    {
        Time = Time.AddMilliseconds(5);
        var p = new UdpPacket(Time, 0x22000001, 0xC0A80002, port, 50000, w.Data);
        Sent.Add(p);
        return p;
    }
}
