using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;

namespace NtePlanner.Core.Capture;

/// <summary>
/// Listens to IPv4 traffic on every active network card and hands on the datagrams of the game's own ports.
/// Read-only: nothing is sent, changed or held back. Needs administrator rights.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Listener : IDisposable
{
    static readonly TimeSpan Lookback = TimeSpan.FromSeconds(4);
    static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(250);
    /// <summary>A closed port is still listened to for a while: its last packets may arrive late.</summary>
    static readonly TimeSpan PortGrace = TimeSpan.FromSeconds(30);
    /// <summary>So long may every card be gone, for example while the WLAN reconnects.</summary>
    static readonly TimeSpan CardGrace = TimeSpan.FromSeconds(20);
    readonly ConcurrentDictionary<IPAddress, Socket> sockets = [];
    readonly BlockingCollection<UdpPacket> queue = new(200_000);
    readonly CancellationTokenSource stop = new();
    long seen, dropped;

    public long Seen => Interlocked.Read(ref seen);
    public long Dropped => Interlocked.Read(ref dropped);
    /// <summary>False when no card could be opened, usually for missing administrator rights.</summary>
    public bool Listening => !sockets.IsEmpty;
    public IReadOnlyList<string> Cards { get; }

    public Listener() => Cards = Open();

    /// <summary>Opens every active card that is not open yet; also called while listening, because cards come and go.</summary>
    List<string> Open()
    {
        var cards = new List<string>();
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return cards; }
        foreach (var nic in all)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            IPAddress[] addresses;
            try { addresses = [.. nic.GetIPProperties().UnicastAddresses.Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork)]; }
            catch (NetworkInformationException) { continue; }
            foreach (var address in addresses)
            {
                if (sockets.ContainsKey(address)) continue;
                var s = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.IP) { ReceiveBufferSize = 16 << 20 };
                try
                {
                    s.Bind(new IPEndPoint(address, 0));
                    s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.HeaderIncluded, true);
                    s.IOControl(IOControlCode.ReceiveAll, BitConverter.GetBytes(1), null);
                }
                catch (SocketException e) { s.Dispose(); cards.Add($"{nic.Name}: {e.SocketErrorCode}"); continue; }
                sockets[address] = s;
                cards.Add($"{nic.Name} {address}");
                new Thread(() => Receive(address, s)) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
            }
        }
        return cards;
    }

    void Receive(IPAddress address, Socket s)
    {
        var buffer = new byte[65536];
        while (!stop.IsCancellationRequested)
        {
            int n;
            try { n = s.Receive(buffer); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.MessageSize) { continue; }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { break; }
            Interlocked.Increment(ref seen);
            if (UdpPacket.Parse(DateTime.UtcNow, buffer.AsSpan(0, n)) is { } p && !queue.TryAdd(p)) Interlocked.Increment(ref dropped);
        }
        sockets.TryRemove(address, out _);
        s.Dispose();
    }

    /// <summary>
    /// The game's packets, in order. A new port shows up in Windows' table slightly after its first packet,
    /// so the last few seconds of other UDP packets are kept in memory and looked at again. Yields null as a
    /// regular heartbeat, however busy the network is. Ends when no card is left to listen on.
    /// </summary>
    public IEnumerable<UdpPacket?> Packets()
    {
        var recent = new Queue<UdpPacket>();
        var ports = new Dictionary<ushort, DateTime>();
        DateTime next = default, beat = default, look = DateTime.UtcNow.AddSeconds(3), alive = DateTime.UtcNow;
        while (!stop.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            if (now >= beat) { beat = now + Beat; yield return null; }
            if (now >= look)
            {
                look = now.AddSeconds(3);
                Open();
                if (Listening) alive = now;
                else if (now - alive > CardGrace) yield break;
            }
            if (now >= next)
            {
                next = now.AddMilliseconds(300);
                var open = Game.UdpPorts(Game.ProcessIds());
                var added = open.Where(p => !ports.ContainsKey(p)).ToHashSet();
                foreach (var p in open) ports[p] = now;
                foreach (var p in ports.Where(p => now - p.Value > PortGrace).Select(p => p.Key).ToArray()) ports.Remove(p);
                if (added.Count > 0)
                {
                    foreach (var old in recent.Where(p => added.Contains(p.SourcePort) || added.Contains(p.DestinationPort)).ToArray()) yield return old;
                    recent.Clear();
                }
            }
            if (!queue.TryTake(out var packet, 200)) continue;
            if (ports.ContainsKey(packet.SourcePort) || ports.ContainsKey(packet.DestinationPort)) { yield return packet; continue; }
            recent.Enqueue(packet);
            while (recent.Count > 20_000 || recent.TryPeek(out var first) && packet.Time - first.Time > Lookback) recent.Dequeue();
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        foreach (var s in sockets.Values) s.Dispose();
    }
}
