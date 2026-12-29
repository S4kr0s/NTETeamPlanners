using NtePlanner.Core.Capture;

namespace NtePlanner.Core.Decode;

/// <summary>
/// What the servers send to this PC, sorted by connection. Packets the PC sends are left out.
/// All other traffic of the PC comes by here too, so what is silent or no game is forgotten.
/// </summary>
public sealed class Connections
{
    /// <summary>A game server sends several times a second, even when nothing happens.</summary>
    static readonly TimeSpan Silence = TimeSpan.FromSeconds(60), UnreadableSilence = TimeSpan.FromSeconds(10);
    const int MostOpen = 256, MostKept = 64;

    public sealed class Connection
    {
        internal Stream Stream { get; init; } = null!;
        public required string Name { get; init; }
        /// <summary>Counts up in the order in which connections began.</summary>
        public required int Number { get; init; }
        public required DateTime Started { get; init; }
        public TransportStats Stats => Stream.Stats;
        public bool Readable => Stream.Readable;
        public bool Pending => Stream.Readable && Stream.Pending;
        internal bool Ignored => Stats.Packets > 200 && !Stream.Readable;
        internal DateTime LastPacket { get; set; }
        internal (uint, ushort, ushort) Key { get; init; }
        internal bool Over { get; set; }
    }

    readonly Dictionary<(uint, ushort, ushort), Connection> open = [];
    readonly List<Connection> all = [];
    int count;
    DateTime last, swept;

    public event Action<Connection, Message>? Received;
    /// <summary>The connection is over. Nothing more comes from it.</summary>
    public event Action<Connection>? Closed;
    /// <summary>The open ones and the latest of those that are over and brought something, in the order in which they began.</summary>
    public IReadOnlyList<Connection> All => all;

    public void Feed(UdpPacket p)
    {
        last = p.Time;
        if (Private(p.Source) && !Private(p.Destination)) return;
        Sweep(p.Time);
        var c = open.GetValueOrDefault((p.Source, p.SourcePort, p.DestinationPort)) ?? Open(p, p.Time);
        c.LastPacket = p.Time;
        if (c.Ignored) return;
        c.Stream.Feed(p.Time, p.Payload);
        if (c.Stream.Successor is not { } packets) return;
        Close(c, p.Time);
        c = Open(p, packets[0].Time);
        c.LastPacket = p.Time;
        foreach (var (time, payload) in packets) c.Stream.Feed(time, payload);
    }

    /// <summary>Lets waiting pieces and silent connections run out of time when nothing arrives any more.</summary>
    public void Idle(DateTime now)
    {
        foreach (var c in open.Values) c.Stream.Advance(now);
        Sweep(now);
    }

    public void Finish()
    {
        foreach (var c in open.Values) c.Stream.Finish(last);
    }

    Connection Open(UdpPacket p, DateTime started)
    {
        if (open.Count >= MostOpen) Close(open.Values.MinBy(c => (c.Readable, c.LastPacket))!, p.Time);
        Connection? self = null;
        self = new()
        {
            Stream = new(m => Received?.Invoke(self!, m)),
            Name = $"{p.Source >> 24}.{p.Source >> 16 & 255}.{p.Source >> 8 & 255}.{p.Source & 255}:{p.SourcePort}",
            Number = count++,
            Started = started,
            Key = (p.Source, p.SourcePort, p.DestinationPort),
        };
        open[self.Key] = self;
        all.Add(self);
        return self;
    }

    void Close(Connection c, DateTime now)
    {
        c.Stream.Finish(now);
        open.Remove(c.Key);
        c.Over = true;
        if (c.Stats.Messages == 0) all.Remove(c);
        else if (all.Count(x => x.Over) > MostKept) all.Remove(all.First(x => x.Over));
        Closed?.Invoke(c);
    }

    void Sweep(DateTime now)
    {
        if (now >= swept && now - swept < TimeSpan.FromSeconds(1)) return;
        swept = now;
        foreach (var c in open.Values.Where(c => now - c.LastPacket >= (c.Readable ? Silence : UnreadableSilence)).ToList()) Close(c, now);
    }

    static bool Private(uint a) => a >> 24 is 10 or 127 || a >> 16 == 0xC0A8 || a >> 20 == 0xAC1;
}
