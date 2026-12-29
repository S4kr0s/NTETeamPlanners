using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using NtePlanner.App.Ui;
using NtePlanner.Core.Data;

namespace NtePlanner.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        switch (e.Args)
        {
            case [Scan.Helper.Argument, var pipe]:
                Shutdown(Scan.Helper.Run(pipe));
                break;
            case ["--render", var data, var output, ..]:
                Snapshot.Run(this, data, output, e.Args[3..]);
                break;
            case ["--check-listener", var report]:
                CheckListener(report);
                break;
            case ["--quit"]:
                Shutdown(Quit());
                break;
            default:
                // "--updates <address>" asks there for updates instead of GitHub, for tests.
                Open(e.Args is ["--updates", var address] ? address : null);
                break;
        }
    }

    /// <summary>Developer tool: runs the elevated listener for some seconds and writes down how it went.</summary>
    async void CheckListener(string report)
    {
        var text = "";
        try
        {
            using var stop = new CancellationTokenSource();
            var (beats, packets, clock) = (0, 0, Stopwatch.StartNew());
            await foreach (var p in Scan.Helper.Packets(stop.Token))
            {
                if (beats + packets == 0) text += $"first sign after {clock.ElapsedMilliseconds} ms\n";
                if (p is null) beats++; else packets++;
                if (clock.Elapsed > TimeSpan.FromSeconds(6)) break;
            }
            text += $"{beats} heartbeats, {packets} game packets";
        }
        catch (Exception e) { text += e; }
        File.WriteAllText(report, text);
        Shutdown();
    }

    static Mutex? single;

    const string QuitName = @"Local\NTEPlanner.Quit";

    /// <summary>For the setup: asks the running app to close and waits until its files are free. 0 if they are.</summary>
    static int Quit()
    {
        if (EventWaitHandle.TryOpenExisting(QuitName, out var quit)) using (quit) quit.Set();
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(20); Thread.Sleep(200))
            if (Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Length < 2) return 0;
        return 1;
    }

    void Open(string? updates)
    {
        single = new(true, @"Local\NTEPlanner", out var first);
        if (!first)
        {
            foreach (var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                if (p.MainWindowHandle != 0) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); }
            Shutdown();
            return;
        }
        var controller = new Controller(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NTE Planner"), updates);
        // One view that fails must not take the app down with it.
        DispatcherUnhandledException += (_, x) => { controller.Log(x.Exception); x.Handled = MainWindow?.IsVisible == true; };
        if (controller.InstallLoaded()) { Shutdown(); return; }
        MainWindow = controller.Show();
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(() => MainWindow?.Close()), null, Timeout.Infinite, true);
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint window, int command);

    public static State Load(DataStore store) => new()
    {
        Catalog = store.LoadCatalog() ?? new(), Account = store.LoadAccount(), Web = store.LoadWeb(), User = store.LoadUserData(),
    };
}
