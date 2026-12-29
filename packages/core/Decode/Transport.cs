namespace NtePlanner.Core.Decode;

/// <summary>One complete message on one channel of a connection, put back together from its pieces.</summary>
/// <param name="Damaged">Pieces are missing, so only what stands on its own inside can be trusted.</param>
public sealed record Message(DateTime Time, int Channel, bool Opens, bool HasExports, bool Damaged, byte[] Data, int Bits);

/// <summary>One bunch, Unreal's unit of sending: a message or a piece of one.</summary>
sealed record Bunch(int Channel, bool Opens, bool Closes, bool Reliable, int Sequence, bool Partial, bool First, bool Last, bool HasExports, byte[] Data, int Bits);

/// <summary>Counters for the user interface, the logs and the tests. No content.</summary>
public sealed class TransportStats
{
    public int Packets, Unreadable, Repeated, Late, Missing, Bunches, Messages, LostMessages, SkippedBunches;
    /// <summary>Packets whose content ended exactly at the end mark.</summary>
    public int Clean;
}

/// <summary>
/// One direction of one connection. Puts packets back into order, throws away repeats and joins pieces.
/// Listening from the side means a packet can be missing for good: the game got it, we did not, so it is never sent again.
/// After a short wait the stream goes on without it.
/// It never goes on with another connection: see <see cref="Successor"/>.
/// </summary>
sealed class Stream(Action<Message> deliver)
{
    const int PacketRange = 1 << 14, BunchRange = 1 << 10;
    const int LongestMessage = 8 << 20;
    static readonly TimeSpan PacketWait = TimeSpan.FromMilliseconds(250);
    /// <summary>A lost packet is sent again after a round trip or two; a slow line needs up to about two seconds.</summary>
    static readonly TimeSpan BunchWait = TimeSpan.FromSeconds(3);

    readonly SortedDictionary<int, (DateTime Time, List<Bunch> Bunches)> waiting = [];
    readonly Dictionary<int, Channel> channels = [];
    /// <summary>Packets that do not belong to this connection, until it is clear whether they are strays.</summary>
    readonly List<(DateTime Time, byte[] Payload)> foreign = [];
    int next = -1, identity;
    /// <summary>The server has shaken hands again, which it does before a new connection.</summary>
    bool greeted;
    int votesShort, votesLong;

    public TransportStats Stats { get; } = new();
    public DateTime LastPacket { get; private set; }

    /// <summary>Something has started to arrive and is not finished: missing pieces or packets.</summary>
    public bool Pending => waiting.Count > 0 || channels.Values.Any(c => c.Pending);
    public bool Readable => Stats.Clean > 0 && Stats.Clean * 20 >= Stats.Packets;
    /// <summary>
    /// The first packets of a new connection between the same addresses, once there is one. This stream is over then.
    /// </summary>
    public IReadOnlyList<(DateTime Time, byte[] Payload)>? Successor { get; private set; }

    sealed class Channel
    {
        /// <summary>Next expected bunch, counted on past the range. -1 until the start is known.</summary>
        public int Next = -1;
        public int Base = -1;
        public readonly SortedDictionary<int, (DateTime Time, Bunch Bunch)> Waiting = [];
        public readonly Assembly Reliable = new(), Loose = new();
        public bool Pending => Waiting.Count > 0 || Reliable.Pieces.Count > 0;
    }

    sealed class Assembly
    {
        public readonly List<Bunch> Pieces = [];
        public int Bits;
        public int Packet;
        /// <summary>When the last piece came.</summary>
        public DateTime Time;
        public void Clear() { Pieces.Clear(); Bits = 0; }
    }

    public void Feed(DateTime time, byte[] payload)
    {
        LastPacket = time;
        Stats.Packets++;
        if (PacketReader.Read(payload, votesLong >= votesShort) is not { } packet)
        {
            Stats.Unreadable++;
            greeted |= next >= 0 && PacketReader.IsHandshake(payload);
            return;
        }
        // A whole direction uses one of the two layouts, so packets that only fit one decide for those that fit both.
        if (packet.OnlyShort) votesShort++;
        if (packet.OnlyLong) votesLong++;
        if (packet.Clean) Stats.Clean++;
        if (next < 0) (next, identity) = (packet.Sequence, packet.Identity);
        var ahead = Distance(packet.Sequence, next, PacketRange);
        if (packet.Identity != identity || (greeted ? Math.Abs(ahead) > 64 : ahead is < -256 or > 2000))
        {
            // Another connection, or a stray packet. After a handshake it is certain, else believe it when it goes on.
            foreign.Add((time, payload));
            if (greeted || foreign.Count == 3) Successor = foreign;
            return;
        }
        Stats.Late += foreign.Count;
        foreign.Clear();
        greeted = false;
        if (ahead < 0) { Stats.Repeated++; return; }
        var key = next + ahead;
        if (!waiting.TryAdd(key, (time, packet.Bunches))) { Stats.Repeated++; return; }
        Advance(time);
    }

    /// <summary>Gives up on packets and pieces that will not come any more. Also called when nothing arrives.</summary>
    public void Advance(DateTime now)
    {
        while (waiting.Count > 0)
        {
            var (key, value) = First(waiting);
            // Keys keep counting past the range, only the comparison with new packets wraps around.
            if (key != next && now - value.Time < PacketWait && waiting.Count < 256) break;
            if (key > next) Stats.Missing += key - next;
            waiting.Remove(key);
            next = key + 1;
            foreach (var b in value.Bunches) Take(b, key, value.Time);
        }
        foreach (var c in channels.Values)
        {
            Drain(c, now);
            Expire(c.Reliable, now);
            Expire(c.Loose, now);
        }
    }

    /// <summary>The rest of a message is lost when nothing more of it comes.</summary>
    void Expire(Assembly a, DateTime now)
    {
        if (a.Pieces.Count > 0 && now - a.Time >= BunchWait) Release(a, true);
    }

    public void Finish(DateTime now)
    {
        Advance(now + BunchWait + PacketWait);
        foreach (var c in channels.Values) { Release(c.Reliable, true); Release(c.Loose, true); }
        channels.Clear();
        waiting.Clear();
    }

    static (int Key, T Value) First<T>(SortedDictionary<int, T> d)
    {
        foreach (var e in d) return (e.Key, e.Value);
        throw new InvalidOperationException();
    }

    static int Distance(int value, int from, int range) => (value - from % range + range + range / 2) % range - range / 2;

    void Take(Bunch b, int packet, DateTime time)
    {
        Stats.Bunches++;
        if (!channels.TryGetValue(b.Channel, out var c)) channels[b.Channel] = c = new();
        if (!b.Reliable) { Join(c.Loose, b, packet, time); return; }
        if (c.Next < 0)
        {
            // Without the opening bunch the start is unknown: it may come late, or we joined late. Drain decides.
            if (c.Base < 0) c.Base = b.Sequence + BunchRange;
            var key = c.Base + Distance(b.Sequence, c.Base, BunchRange);
            if (!c.Waiting.TryAdd(key, (time, b))) Stats.Repeated++;
            if (b.Opens) c.Next = key;
            Drain(c, time);
            return;
        }
        var ahead = Distance(b.Sequence, c.Next, BunchRange);
        if (ahead < 0) { Stats.Repeated++; return; }
        if (ahead == 0)
        {
            c.Next++;
            Join(c.Reliable, b, 0, time);
            if (c.Waiting.Count > 0) Drain(c, time);
        }
        else if (!c.Waiting.TryAdd(c.Next + ahead, (time, b))) Stats.Repeated++;
    }

    void Drain(Channel c, DateTime now)
    {
        while (c.Waiting.Count > 0)
        {
            var (key, value) = First(c.Waiting);
            if (c.Next < 0)
            {
                if (now - value.Time < BunchWait && c.Waiting.Count < 400) return;
                c.Next = key;
            }
            if (key < c.Next) { c.Waiting.Remove(key); Stats.Repeated++; continue; }
            if (key > c.Next)
            {
                if (now - value.Time < BunchWait && c.Waiting.Count < 400) return;
                Stats.SkippedBunches += key - c.Next;
                Release(c.Reliable, true);
                // Tells the reader that something is missing here, even if nothing of it is left.
                Deliver(value.Bunch.Channel, false, false, true, [], 0, now);
            }
            c.Waiting.Remove(key);
            c.Next = key + 1;
            Join(c.Reliable, value.Bunch, 0, value.Time);
        }
    }

    void Join(Assembly a, Bunch b, int packet, DateTime time)
    {
        if (!b.Partial) { Release(a, true); Deliver(b.Channel, b.Opens, b.HasExports, false, b.Data, b.Bits, time); return; }
        if (b.First) Release(a, true);
        // Pieces of unreliable messages must follow each other packet by packet.
        else if (a.Pieces.Count == 0 || !b.Reliable && packet - a.Packet > 1) { Release(a, true); Lost(b, time); return; }
        a.Pieces.Add(b);
        a.Bits += b.Bits;
        a.Packet = packet;
        a.Time = time;
        if (b.Last) Release(a, false);
        else if (a.Bits > LongestMessage) Release(a, true);
    }

    void Lost(Bunch b, DateTime time)
    {
        if (b.Last) Stats.LostMessages++;
        // A piece without its beginning can still hold whole records.
        Deliver(b.Channel, b.Opens, false, true, b.Data, b.Bits, time);
    }

    void Release(Assembly a, bool damaged)
    {
        if (a.Pieces.Count == 0) return;
        var first = a.Pieces[0];
        var data = new byte[a.Bits + 7 >> 3];
        var at = 0;
        foreach (var p in a.Pieces) { Append(data, at, p.Data, p.Bits); at += p.Bits; }
        var bits = a.Bits;
        var exports = a.Pieces.Any(p => p.HasExports);
        a.Clear();
        if (damaged) Stats.LostMessages++;
        Deliver(first.Channel, first.Opens, exports, damaged, data, bits, LastPacket);
    }

    void Deliver(int channel, bool opens, bool exports, bool damaged, byte[] data, int bits, DateTime time)
    {
        if (!damaged) Stats.Messages++;
        if (bits > 0 || damaged) deliver(new(time, channel, opens, exports, damaged, data, bits));
    }

    static void Append(byte[] target, int at, byte[] source, int bits)
    {
        var shift = at & 7;
        var to = at >> 3;
        var size = bits + 7 >> 3;
        if (shift == 0) { source.AsSpan(0, size).CopyTo(target.AsSpan(to)); return; }
        for (var i = 0; i < size; i++)
        {
            target[to + i] |= (byte)(source[i] << shift);
            if (to + i + 1 < target.Length) target[to + i + 1] |= (byte)(source[i] >> 8 - shift);
        }
    }
}

/// <summary>Reads one UDP payload into its bunches.</summary>
static class PacketReader
{
    /// <param name="Identity">Numbers of the server's run and of this player's connection. Together they tell connections between the same addresses apart.</param>
    public sealed record Packet(int Identity, int Sequence, List<Bunch> Bunches, bool Clean, bool OnlyShort, bool OnlyLong);

    public static Packet? Read(ReadOnlySpan<byte> data, bool preferLong)
    {
        // The packet ends with a 1 bit from the encryption layer and before it a 1 bit from the connection.
        var end = Mark(data, data.Length * 8);
        if (end < 80) return null;
        end = Mark(data, end);
        var r = new BitReader(data, end);
        var identity = (int)r.Bits(5);
        if (r.Bit()) return null; // handshake
        var words = (int)r.Bits(4) + 1;
        r.Skip(14);
        var sequence = (int)r.Bits(14);
        r.Skip(words * 32);
        var extra = false;
        if (r.Bit()) { r.Skip(10); extra = r.Bit(); }
        if (r.Failed) return null;
        if (!extra)
        {
            var only = Bunches(r);
            return only is null ? null : new(identity, sequence, only, true, false, false);
        }
        // Newer servers put 8 more bits here. Whether they are there is only visible by what fits.
        var brief = Bunches(r);
        r.Skip(8);
        var full = r.Failed ? null : Bunches(r);
        if (brief is null && full is null) return null;
        return new(identity, sequence, (preferLong ? full ?? brief : brief ?? full)!, true, full is null, brief is null);
    }

    public static bool IsHandshake(ReadOnlySpan<byte> data) => data.Length >= 30 && (data[0] & 0x20) != 0;

    static int Mark(ReadOnlySpan<byte> data, int bits)
    {
        for (var i = bits - 1; i >= 0; i--)
        {
            if ((i & 7) == 7 && data[i >> 3] == 0) { i -= 7; continue; }
            if ((data[i >> 3] >> (i & 7) & 1) != 0) return i;
        }
        return 0;
    }

    static List<Bunch>? Bunches(BitReader r)
    {
        var list = new List<Bunch>(4);
        while (r.Left > 0)
        {
            bool opens = false, closes = false, first = false, last = false;
            if (r.Bit())
            {
                opens = r.Bit();
                closes = r.Bit();
                if (closes) r.Skip(4);
            }
            r.Skip(1);
            var reliable = r.Bit();
            var channel = r.Packed();
            var exports = r.Bit();
            r.Skip(1);
            var partial = r.Bit();
            var sequence = reliable ? (int)r.Bits(10) : 0;
            if (partial) { first = r.Bit(); r.Skip(1); last = r.Bit(); }
            if (reliable || opens) r.Name();
            var bits = (int)r.Bits(13);
            if (r.Failed || channel > 32767 || bits > r.Left) return null;
            list.Add(new((int)channel, opens, closes, reliable, sequence, partial, first, last, exports, r.Take(bits), bits));
        }
        return list;
    }
}
