using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NtePlanner.Core.Capture;

/// <summary>Finds the running game from the outside: its process id and its open UDP ports. Never opens the process.</summary>
[SupportedOSPlatform("windows")]
public static partial class Game
{
    public const string ProcessName = "HTGame";

    public static int[] ProcessIds()
    {
        var list = Process.GetProcessesByName(ProcessName);
        try { return [.. list.Select(p => p.Id)]; }
        finally { foreach (var p in list) p.Dispose(); }
    }

    public static HashSet<ushort> UdpPorts(int[] pids)
    {
        var ports = new HashSet<ushort>();
        if (pids.Length == 0) return ports;
        var size = 0;
        GetExtendedUdpTable(null, ref size, false, 2, 1, 0);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            size += 4096;
            var buffer = new byte[size];
            var code = GetExtendedUdpTable(buffer, ref size, false, 2, 1, 0);
            if (code == 122) continue;
            if (code != 0) break;
            var count = BitConverter.ToInt32(buffer);
            for (var i = 0; i < count; i++)
            {
                var row = buffer.AsSpan(4 + i * 12, 12);
                if (Array.IndexOf(pids, BitConverter.ToInt32(row[8..])) >= 0) ports.Add(BinaryPrimitives.ReadUInt16BigEndian(row[4..]));
            }
            break;
        }
        return ports;
    }

    [LibraryImport("iphlpapi.dll")]
    private static partial int GetExtendedUdpTable([Out] byte[]? table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, int reserved);
}
