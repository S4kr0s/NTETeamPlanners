using System.Buffers.Binary;

namespace NtePlanner.Core.Capture;

/// <summary>One IPv4 UDP datagram as seen on the network card.</summary>
public sealed record UdpPacket(DateTime Time, uint Source, uint Destination, ushort SourcePort, ushort DestinationPort, byte[] Payload)
{
    /// <summary>Reads a raw IPv4 packet. Fragments and anything but UDP give null.</summary>
    public static UdpPacket? Parse(DateTime time, ReadOnlySpan<byte> ip)
    {
        if (ip.Length < 28 || ip[0] >> 4 != 4 || ip[9] != 17) return null;
        var header = (ip[0] & 15) * 4;
        var total = BinaryPrimitives.ReadUInt16BigEndian(ip[2..]);
        // Checksum offloading can leave the length empty on packets we send ourselves.
        if (total != 0 && total < ip.Length) ip = ip[..total];
        if (ip.Length < 28 || (BinaryPrimitives.ReadUInt16BigEndian(ip[6..]) & 0x3FFF) != 0 || header < 20 || ip.Length < header + 8) return null;
        var udp = ip[header..];
        var length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(udp[4..]), udp.Length);
        if (length < 8) return null;
        return new(time, BinaryPrimitives.ReadUInt32BigEndian(ip[12..]), BinaryPrimitives.ReadUInt32BigEndian(ip[16..]),
            BinaryPrimitives.ReadUInt16BigEndian(udp), BinaryPrimitives.ReadUInt16BigEndian(udp[2..]), udp[8..length].ToArray());
    }

    public byte[] ToIp()
    {
        var b = new byte[28 + Payload.Length];
        b[0] = 0x45; b[8] = 64; b[9] = 17;
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(2), (ushort)b.Length);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(12), Source);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), Destination);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(20), SourcePort);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(22), DestinationPort);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(24), (ushort)(8 + Payload.Length));
        Payload.CopyTo(b, 28);
        return b;
    }
}

/// <summary>Plain pcap files with raw IPv4 packets, readable by Wireshark.</summary>
public static class Pcap
{
    const uint Magic = 0xA1B2C3D4;
    const int RawIp = 101;

    public static void WriteHeader(Stream s)
    {
        Span<byte> h = stackalloc byte[24];
        h.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(h, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(h[4..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(h[6..], 4);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 65535);
        BinaryPrimitives.WriteInt32LittleEndian(h[20..], RawIp);
        s.Write(h);
    }

    public static void Write(Stream s, UdpPacket p)
    {
        var ip = p.ToIp();
        var micros = (p.Time.ToUniversalTime() - DateTime.UnixEpoch).Ticks / 10;
        Span<byte> h = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(h, (uint)(micros / 1_000_000));
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], (uint)(micros % 1_000_000));
        BinaryPrimitives.WriteInt32LittleEndian(h[8..], ip.Length);
        BinaryPrimitives.WriteInt32LittleEndian(h[12..], ip.Length);
        s.Write(h);
        s.Write(ip);
    }

    public static IEnumerable<UdpPacket> Read(string path)
    {
        using var s = File.OpenRead(path);
        var h = new byte[24];
        s.ReadExactly(h);
        if (BinaryPrimitives.ReadUInt32LittleEndian(h) != Magic || BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(20)) != RawIp)
            throw new InvalidDataException("Not a recording made by this app.");
        var r = new byte[16];
        while (s.ReadAtLeast(r, 16, false) == 16)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(8));
            if (size is < 0 or > 65535) yield break;
            var data = new byte[size];
            if (s.ReadAtLeast(data, size, false) < size) yield break;
            var time = DateTime.UnixEpoch.AddSeconds(BinaryPrimitives.ReadUInt32LittleEndian(r)).AddTicks(BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(4)) * 10L);
            if (UdpPacket.Parse(time, data) is { } p) yield return p;
        }
    }
}
