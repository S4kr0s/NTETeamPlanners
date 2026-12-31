using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NtePlanner.App.Ui;
using NtePlanner.App.Views;
using NtePlanner.Core.Model;
using NtePlanner.Core.Data;

namespace NtePlanner.App;

/// <summary>
/// Developer tool: draws pages into PNG files without showing a window.
/// --render &lt;data folder&gt; &lt;output folder&gt; [lang=de] [size=1440x900] page[:argument][+button …] …
/// "farming+Show_finished" presses that button first, by the name screen readers use.
/// </summary>
static class Snapshot
{
    sealed class NoActions(string folder) : IActions
    {
        public void Scan() { }
        public void Update() { }
        public void SaveUser() { }
        public void SetLanguage(string language) { }
        public string DataFolder => folder;
        public string? Busy => null;
        public string? AppReady => Environment.GetEnvironmentVariable("NTE_READY");
        public string AppState => "";
        public bool UpdateApp { get; set; } = true;
        public void CheckApp() { }
        public void InstallApp() { }
        public IReadOnlyList<(string, string, bool, Action?)> Sources => [];
    }

    public static async void Run(Application app, string data, string output, string[] pages)
    {
        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(output);
            var store = new DataStore(data);
            var state = App.Load(store);
            var icons = new IconStore(new GitHubFiles(Http.Create(), new SourceSettings(), state.Catalog.SourceRevision, store.FileListPath), store.IconFolder);
            Art.Source = p => icons.GetAsync(p);
            var failed = new System.Collections.Concurrent.ConcurrentQueue<string>();
            Art.Failed = (p, e) => failed.Enqueue($"{p}: {e.GetType().Name} {e.Message}");
            var size = new Size(1440, 900);
            foreach (var p in pages)
            {
                if (p.StartsWith("lang=")) { L.Set(p[5..]); continue; }
                if (p.StartsWith("size=")) { var s = p[5..].Split('x'); size = new(int.Parse(s[0]), int.Parse(s[1])); continue; }
                var steps = p.Split('+');
                var name = steps[0].Split(':');
                var shell = new Shell(state, new NoActions(data));
                var view = (FrameworkElement)shell.Frame();
                shell.Content = null;
                // The window passes these on by inheritance; without it they are set here.
                System.Windows.Documents.TextElement.SetFontFamily(view, Theme.Body);
                System.Windows.Documents.TextElement.SetForeground(view, Theme.Text);
                if (name[0] is "materials") shell.OpenMaterials(state.Character(name[1]));
                else if (name[0] is "scan") { var v = new ScanView(state, () => { }, () => { }, () => { }); v.Go(Enum.Parse<ScanStep>(name[1]), ""); v.Count(new(25, 252, 1854, 284, null)); shell.OpenSheet(L.T("Scan account", "Account scannen"), v, 640); }
                else if (name[0] is "goal") { var c = state.Character(name[1]); if (state.LinkedBuild(c.Id) is null && state.Builds.FirstOrDefault(b => State.Same(b.CharacterId, c.Id)) is { } b) shell.SaveBuild(b); shell.OpenBuild(c); }
                else if (name[0] is "compare") shell.OpenBuild(state.Character(name[1]));
                else if (name[0] is "buildsof") { shell.OpenCharacter(name[1]); shell.ShowBuilds(state.Character(name[1])); }
                else if (name[0] is "several") { var c = state.Character(name[1]); foreach (var b in state.Builds.Where(b => State.Same(b.CharacterId, c.Id)).DistinctBy(b => b.Source).Take(3).ToList()) shell.SaveBuild(b); shell.OpenCharacter(c.Id); if (name.Length > 2) { if (name[2] == "saved") shell.Go("saved"); else shell.OpenBuild(c); } }
                else if (name[0] is "character") shell.OpenCharacter(name[1]);
                else { if (name is ["tiers", var kind]) TierListsPage.Open(Enum.Parse<TierListKind>(kind)); shell.Go(name[0]); }
                await Settle();
                foreach (var step in steps[1..])
                {
                    Press(view, step.Replace('_', ' '));
                    await Settle();
                }
                view.Measure(size); view.Arrange(new(size)); view.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(view);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                await using var f = File.Create(Path.Combine(output, $"{string.Join('-', name.Concat(steps[1..]))}-{L.Language}{(size.Width == 1440 ? "" : "-" + size.Width)}.png"));
                png.Save(f);

                async Task Settle()
                {
                    do
                    {
                        view.Measure(size); view.Arrange(new(size)); view.UpdateLayout();
                        await Task.Delay(400);
                        await view.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    } while (Art.Pending > 0);
                }
            }
            await File.WriteAllLinesAsync(Path.Combine(output, "pictures.txt"), failed);
            app.Shutdown(0);
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(output, "error.txt"), e.ToString()); app.Shutdown(1); }
    }

    /// <summary>Presses the first button whose name begins with this, as a click would.</summary>
    static void Press(DependencyObject view, string name)
    {
        var found = All(view).OfType<System.Windows.Controls.Button>().FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"no button {name}");
        found.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, found));

        static IEnumerable<DependencyObject> All(DependencyObject o) =>
            Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(o)).Select(i => VisualTreeHelper.GetChild(o, i)).SelectMany(c => All(c).Prepend(c));
    }
}
