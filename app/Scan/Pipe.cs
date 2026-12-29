using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using NtePlanner.Core.Capture;

namespace NtePlanner.App.Scan;

/// <summary>
/// Listening to the network card needs administrator rights, the app itself does not. So a second copy of this
/// exe is started with those rights for the time of a scan. It only listens and hands packets back through a
/// private pipe; decoding and storing happen here.
/// </summary>
public static partial class Helper
{
    public const string Argument = "--listen";

    /// <summary>The elevated side. Ends when the app closes the pipe.</summary>
    public static int Run(string pipe)
    {
        try
        {
            using var stream = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            stream.Connect(10_000);
            // Packets only go to the app itself, not to another program that opened a pipe.
            if (!GetNamedPipeServerProcessId(stream.SafePipeHandle, out var app) || !SameExe(app)) return 1;
            using var listener = new Listener();
            using var writer = new BinaryWriter(stream);
            // The app never writes; a finished read means it is gone.
            _ = Task.Run(async () => { try { _ = await stream.ReadAsync(new byte[1]); } catch (IOException) { } listener.Dispose(); });
            writer.Write(listener.Listening);
            writer.Flush();
            if (!listener.Listening) return 0;
            foreach (var p in listener.Packets())
            {
                if (p is null) { writer.Write((ushort)0); writer.Flush(); continue; }
                if (p.Payload.Length == 0) continue;
                writer.Write((ushort)p.Payload.Length);
                writer.Write(p.Time.Ticks);
                writer.Write(p.Source);
                writer.Write(p.Destination);
                writer.Write(p.SourcePort);
                writer.Write(p.DestinationPort);
                writer.Write(p.Payload);
            }
            return 0;
        }
        catch (Exception e) when (e is IOException or TimeoutException or ObjectDisposedException) { return 0; }
    }

    static bool SameExe(int id)
    {
        try { using var p = Process.GetProcessById(id); return string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafeHandle pipe, out int id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafeHandle pipe, out int id);

    public sealed class Refused : Exception;
    public sealed class NoCard : Exception;

    /// <summary>Starts the elevated copy and yields its packets; null marks a quiet moment.</summary>
    public static async IAsyncEnumerable<UdpPacket?> Packets([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken stop)
    {
        var name = "NTEPlanner-" + Guid.NewGuid().ToString("N");
        // Only this Windows user may open the pipe.
        var rights = new PipeSecurity();
        rights.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        rights.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        await using var server = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 20, 1 << 16, rights);
        Process? child;
        try { child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Argument} {name}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new Refused(); }
        using (child)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            await server.WaitForConnectionAsync(limit.Token);
            if (child is null || !GetNamedPipeClientProcessId(server.SafePipeHandle, out var peer) || peer != child.Id) throw new IOException("Another program answered on the pipe.");
            var head = new byte[22];
            await server.ReadExactlyAsync(head.AsMemory(0, 1), stop);
            if (head[0] == 0) throw new NoCard();
            while (true)
            {
                try { await server.ReadExactlyAsync(head.AsMemory(0, 2), stop); }
                catch (EndOfStreamException) { yield break; }
                var size = BitConverter.ToUInt16(head);
                if (size == 0) { yield return null; continue; }
                await server.ReadExactlyAsync(head.AsMemory(2, 20), stop);
                var payload = new byte[size];
                await server.ReadExactlyAsync(payload, stop);
                yield return new(new DateTime(BitConverter.ToInt64(head, 2), DateTimeKind.Utc), BitConverter.ToUInt32(head, 10), BitConverter.ToUInt32(head, 14), BitConverter.ToUInt16(head, 18), BitConverter.ToUInt16(head, 20), payload);
            }
        }
    }
}
