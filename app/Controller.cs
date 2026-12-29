using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using NtePlanner.App.Scan;
using NtePlanner.App.Ui;
using NtePlanner.App.Views;
using NtePlanner.Core.Data;
using NtePlanner.Core.Decode;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;
using NtePlanner.App.Web;

namespace NtePlanner.App;

public sealed record Settings
{
    public string? Language { get; init; }
    public DateTime LastUpdate { get; init; }
    public DateTime LastWeb { get; init; }
    public bool UpdateApp { get; init; } = true;
    /// <summary>Version that last read the sites. A newer one may understand more of them.</summary>
    public string? WebBy { get; init; }
    /// <summary>Update that was started by itself. If it did not work, the next start does not try it again.</summary>
    public string? Tried { get; init; }
}

/// <summary>The running app: loads and stores, scans and updates. Everything here runs on the window's thread.</summary>
public sealed class Controller : IActions
{
    static readonly TimeSpan UpdateEvery = TimeSpan.FromHours(12);
    /// <summary>Guides change rarely and an update reads a good hundred pages, so by itself the app asks less often.</summary>
    static readonly TimeSpan WebEvery = TimeSpan.FromDays(3);
    readonly DataStore store;
    readonly State state;
    readonly HttpClient http = Http.Create();
    readonly string settingsFile;
    readonly SiteGate gate;
    BrowserPageLoader? browser;
    Settings settings;
    IconStore icons = null!;
    Shell shell = null!;
    CancellationTokenSource? scan;
    ScanView? scanView;
    bool updating;
    string gameData = "";
    bool gameDataOk = true;

    public string DataFolder => store.Folder;
    public string? Busy { get; private set; }

    public Controller(string folder, string? updates = null)
    {
        appUpdate = updates is null ? new(http) : new(http, updates, "http");
        store = new(folder);
        settingsFile = Path.Combine(store.Folder, "settings.json");
        settings = ReadSettings();
        gate = new(http);
        L.Set(settings.Language ?? System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
        if (!File.Exists(Path.Combine(store.Folder, "catalog.json")) && typeof(Controller).Assembly.GetManifestResourceStream("seed.zip") is { } seed)
            using (seed) try { Seed.Unpack(seed, store); } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Log(e); }
        state = App.Load(store);
        UseIcons();
    }

    public Shell Show()
    {
        shell = new(state, this);
        shell.Closed += (_, _) => Close();
        shell.Show();
        KeepAppNew();
        var web = DateTime.UtcNow - settings.LastWeb > WebEvery || settings.WebBy != Version.ToString();
        if (web || DateTime.UtcNow - settings.LastUpdate > UpdateEvery || state.Catalog.Characters.Count == 0 || state.Catalog.Format != Catalog.CurrentFormat) Update(web);
        return shell;
    }

    void UseIcons()
    {
        icons = new(new GitHubFiles(http, new SourceSettings(), state.Catalog.SourceRevision, store.FileListPath), store.IconFolder);
        Art.Source = p => icons.GetAsync(p);
        Art.Forget();
    }

    Settings ReadSettings()
    {
        try { return File.Exists(settingsFile) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsFile)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Keep(Settings s)
    {
        settings = s;
        try { File.WriteAllText(settingsFile, JsonSerializer.Serialize(s)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log(e); }
    }

    public void SaveUser()
    {
        try { store.SaveUserData(state.User); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log(e); MessageBox.Show(shell, L.T("This could not be saved: ", "Das ließ sich nicht speichern: ") + e.Message, "NTE Planner"); }
    }

    public void SetLanguage(string language)
    {
        Keep(settings with { Language = language });
        L.Set(language);
        shell.Rebuild();
    }

    public void Log(Exception e)
    {
        try
        {
            var file = Path.Combine(store.Folder, "errors.txt");
            if (File.Exists(file) && new FileInfo(file).Length > 500_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:s} {e}\n\n");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    void Say(string? busy) { Busy = busy; shell.Status(); }

    // The app itself

    readonly AppUpdate appUpdate;
    readonly SemaphoreSlim looking = new(1);
    string? setup;
    public static Version Version { get; } = typeof(Controller).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    public string AppState { get; private set; } = "";
    public string? AppReady { get; private set; }
    public bool UpdateApp { get => settings.UpdateApp; set { Keep(settings with { UpdateApp = value }); if (value) CheckApp(); else shell.Rebuild(); } }

    async void KeepAppNew()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), closing.Token);
            while (true)
            {
                if (settings.UpdateApp) await LookAsync();
                await Task.Delay(TimeSpan.FromHours(12), closing.Token);
            }
        }
        catch (OperationCanceledException) { }
    }

    public async void CheckApp() => await LookAsync();

    /// <summary>Looks for a new version and has it ready. It is installed when the player says so, else at the next start.</summary>
    async Task LookAsync()
    {
        if (setup is not null || !await looking.WaitAsync(0)) return;
        void Tell(string text) { AppState = text; shell.AppChanged(); }
        try
        {
            Tell(L.T("Looking …", "Suche …"));
            if (await appUpdate.FindAsync(Version, closing.Token) is not { } found) { Tell(L.T("This is the newest version.", "Das ist die neueste Version.")); return; }
            var last = "";
            var progress = new Progress<double>(p => { var now = L.T($"Loading version {found.Version}: ", $"Lade Version {found.Version}: ") + $"{p:0 %}"; if (now == last || setup is not null) return; Tell(last = now); });
            var file = await Task.Run(() => appUpdate.FetchAsync(found, UpdateFolder, progress, closing.Token));
            if (file is null) { Tell(L.T("The update arrived damaged and was thrown away.", "Das Update kam beschädigt an und wurde verworfen.")); return; }
            (setup, AppReady) = (file, found.Version.ToString());
            Tell(L.T($"Version {found.Version} is ready and gets installed at the next start.", $"Version {found.Version} ist bereit und wird beim nächsten Start installiert."));
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (e is not (HttpRequestException or OperationCanceledException)) Log(e);
            Tell(L.T("No connection to GitHub.", "Keine Verbindung zu GitHub."));
        }
        finally { looking.Release(); }
    }

    public void InstallApp() { if (setup is { } file && StartSetup(file)) shell.Close(); }

    /// <summary>
    /// At the start, before the window: installs what an earlier run has loaded. True if the app has to end for it.
    /// Not when the app closes, because someone who opens it again at once would find half of its files.
    /// </summary>
    public bool InstallLoaded()
    {
        if (!settings.UpdateApp || AppUpdate.Loaded(UpdateFolder, Version) is not { } found || settings.Tried == found.Version.ToString()) return false;
        Keep(settings with { Tried = found.Version.ToString() });
        return StartSetup(found.File);
    }

    string UpdateFolder => Path.Combine(store.Folder, "update");

    /// <summary>The setup waits until this app has closed, and opens the new one.</summary>
    bool StartSetup(string file)
    {
        try { using var p = Process.Start(new ProcessStartInfo(file, "/SILENT /UPDATE=1") { UseShellExecute = true }); return true; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { Log(e); return false; }
    }

    // Update

    public IReadOnlyList<(string Name, string State, bool Ok, Action? Fix)> Sources =>
        [(L.T("Game data", "Spieldaten"), gameData.Length > 0 ? gameData : state.Catalog.GameVersion, gameDataOk && state.Catalog.Characters.Count > 0, null),
         .. SiteProfile.All.Select(p => state.Web.Sites.FirstOrDefault(s => s.Source == p.Source) is { } s ? Describe(s) : (p.Name, L.T("not read yet", "noch nicht gelesen"), false, (Action?)null))];

    (string, string, bool, Action?) Describe(SiteStatus s)
    {
        var found = L.T($"{s.Builds} builds, {s.Teams} teams, {s.TierLists} tier lists", $"{s.Builds} Builds, {s.Teams} Teams, {s.TierLists} Tier-Listen") + (s.UpdatedAt is { } at ? ", " + L.Ago(at) : "");
        return s.State switch
        {
            SiteState.Ok => (s.Name, found, true, null),
            SiteState.NeedsUser => (s.Name, L.T("the site wants to see a person, please open it once", "die Seite will einen Menschen sehen, bitte einmal öffnen"), false, () => LetIn(s.Source)),
            SiteState.Refused => (s.Name, L.T("does not want to be read, only linked", "will nicht gelesen werden, nur verlinkt"), false, () => Links.Open(s.Url)),
            SiteState.Partly => (s.Name, found + L.T(", some pages failed", ", einige Seiten fehlen"), false, null),
            _ => (s.Name, s.KeptOld ? found + L.T(", old data", ", alter Stand") : L.T("not reachable", "nicht erreichbar"), false, null),
        };
    }

    public void Update() => Update(true);

    async void Update(bool web)
    {
        if (updating) return;
        updating = true;
        try
        {
            Say(L.T("Looking for updates …", "Suche nach Updates …"));
            var progress = new Progress<(string Step, double Fraction)>(p => { if (updating) Say(L.T("Game data ", "Spieldaten ") + $"{p.Fraction:0 %}"); });
            var result = await Task.Run(() => new CatalogUpdater(http, store).UpdateAsync(progress));
            gameDataOk = result.Outcome is UpdateOutcome.UpToDate or UpdateOutcome.Updated;
            gameData = result.Outcome switch
            {
                UpdateOutcome.Offline => L.T("no connection, using the saved data", "keine Verbindung, nutze die gespeicherten Daten"),
                UpdateOutcome.Refused => L.T("the new data was incomplete, using the old data", "die neuen Daten waren unvollständig, nutze die alten") + $" ({result.Detail})",
                _ => result.Catalog?.GameVersion ?? "",
            };
            if (result.Outcome == UpdateOutcome.Updated && result.Catalog is { } catalog) { state.Catalog = catalog; UseIcons(); state.Touch(); }
            if (gameDataOk) Keep(settings with { LastUpdate = DateTime.UtcNow });
            // A new game version brings new characters, so their guides are due as well.
            if (web || result.Outcome == UpdateOutcome.Updated) await ReadSites(null);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception e) { Log(e); gameDataOk = false; gameData = e.Message; }
        finally { EndUpdate(); }
    }

    void EndUpdate()
    {
        updating = false;
        Busy = scan is null ? null : Busy;
        state.Touch();
    }

    async Task ReadSites(BuildSource? only)
    {
        if (state.Catalog.Characters.Count == 0) return;
        if (browser?.Broken == true) { browser.Dispose(); browser = null; }
        browser ??= new(gate, Path.Combine(store.Folder, "browser"));
        var sites = new Dictionary<BuildSource, (int Done, int Total)>();
        var progress = new Progress<UpdateProgress>(p =>
        {
            sites[p.Source] = (p.Done, p.Total);
            if (updating) Say(L.T("Builds ", "Builds ") + $"{(double)sites.Values.Sum(s => s.Done) / Math.Max(1, sites.Values.Sum(s => s.Total)):0 %}");
        });
        var updater = new BuildUpdater(gate, new HttpPageLoader(http, gate, Path.Combine(store.Folder, "pages")), browser);
        var (catalog, old) = (state.Catalog, state.Web);
        // The sites take very different times. Each is stored as soon as it is done, so closing the app loses little.
        async Task One(BuildSource site)
        {
            var fresh = await Task.Run(() => updater.UpdateAsync(catalog, old, progress, closing.Token, [site]));
            state.Web = state.Web.With(site, fresh);
            store.SaveWeb(state.Web);
            state.Touch();
        }
        await Task.WhenAll((only is { } o ? [o] : SiteProfile.All.Select(s => s.Source)).Select(One));
        if (only is null) Keep(settings with { LastWeb = DateTime.UtcNow, WebBy = Version.ToString() });
    }

    readonly CancellationTokenSource closing = new();

    /// <summary>Shows the site, waits for the person to get past its check, then reads it.</summary>
    async void LetIn(BuildSource source)
    {
        if (updating) return;
        updating = true;
        try
        {
            browser ??= new(gate, Path.Combine(store.Folder, "browser"));
            var home = SiteProfile.All.First(s => s.Source == source).Home;
            Say(L.T("Opening the site …", "Öffne die Seite …"));
            var first = await browser.LoadAsync(home, closing.Token);
            if (first.Status != PageStatus.NeedsUser || await browser.ShowToUserAsync(closing.Token)) await ReadSites(source);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log(e); }
        finally { EndUpdate(); }
    }

    /// <summary>The window is closing: end what still runs, or the process would stay.</summary>
    void Close()
    {
        closing.Cancel();
        scan?.Cancel();
        browser?.Dispose();
        Application.Current.Shutdown();
    }

    // Scan

    public async void Scan()
    {
        if (scan is not null) { OpenScan(); return; }
        var stop = scan = new();
        scanView = new(state, () => stop.Cancel(), () => { shell.CloseSheet(); shell.Go("characters"); }, Scan);
        OpenScan();
        try
        {
            Step(ScanStep.Permission);
            var reader = new AccountReader(new CatalogIds(state.Catalog));
            var view = scanView;
            var heard = false;
            var next = DateTime.MinValue;
            // The packets stay off the window's thread, only the numbers come over.
            var account = await Task.Run(async () =>
            {
                await foreach (var packet in Helper.Packets(stop.Token))
                {
                    if (!heard) { heard = true; await shell.Dispatcher.InvokeAsync(() => { if (!stop.IsCancellationRequested) Listening(); }); }
                    if (packet is not null) reader.Feed(packet);
                    var now = DateTime.UtcNow;
                    if (now < next) continue;
                    next = now.AddMilliseconds(250);
                    var progress = reader.Progress;
                    _ = shell.Dispatcher.InvokeAsync(() => { if (view.Step is ScanStep.Done or ScanStep.Failed) return; if (progress.LastNew is not null) Step(ScanStep.Reading); view.Count(progress); });
                    if (reader.IsComplete(now)) { reader.Finish(); return reader.Build(); }
                }
                return null;
            }, stop.Token);
            if (account is null) { Step(ScanStep.Failed, L.T("Listening stopped unexpectedly.", "Das Mithören wurde unerwartet beendet.")); return; }
            stop.Token.ThrowIfCancellationRequested();
            state.Account = account;
            state.Touch();
            view.Gaps = account.Gaps;
            view.Count(new(account.Characters.Count, account.Arcs.Count, account.Gear.Count, account.Items.Count, null));
            try { store.SaveAccount(account); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log(e); Step(ScanStep.Failed, L.T("Your account was read, but it could not be saved: ", "Dein Account wurde gelesen, ließ sich aber nicht speichern: ") + e.Message); return; }
            Step(ScanStep.Done);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { shell.CloseSheet(); }
        catch (OperationCanceledException) { Step(ScanStep.Failed, L.T("The listener did not start.", "Das Mithören ist nicht gestartet.")); }
        catch (Helper.Refused) { Step(ScanStep.Failed, L.T("Windows needs your permission to listen on the network card.", "Zum Mithören an der Netzwerkkarte braucht Windows deine Erlaubnis.")); }
        catch (Helper.NoCard) { Step(ScanStep.Failed, L.T("No network card could be opened.", "Keine Netzwerkkarte ließ sich öffnen.")); }
        catch (IOException e) { Log(e); Step(ScanStep.Failed, L.T("Listening stopped unexpectedly.", "Das Mithören wurde unerwartet beendet.")); }
        catch (Exception e) { Log(e); Step(ScanStep.Failed, e.Message); }
        finally { scan = null; stop.Dispose(); if (!updating) Busy = null; shell.Status(); }
    }

    /// <summary>Only now, so that the login cannot be missed.</summary>
    void Listening()
    {
        if (GameStart.Running) Step(ScanStep.LogInAgain);
        else Step(GameStart.Start() ? ScanStep.LogIn : ScanStep.StartGame);
    }

    void OpenScan() { if (scanView is not null) shell.OpenSheet(L.T("Scan account", "Account scannen"), scanView, 640); }

    void Step(ScanStep step, string? text = null)
    {
        if (scanView is null || scanView.Step == step && text is null) return;
        scanView.Go(step, text);
        if (step is ScanStep.Done or ScanStep.Failed)
        {
            // The sheet may have been closed while waiting; the result is shown all the same.
            if (!shell.SheetOpen) OpenScan();
            if (!updating) Say(null);
            return;
        }
        Say( step == ScanStep.Reading ? L.T("Reading account …", "Lese Account …") : L.T("Waiting for you to enter the game …", "Warte, bis du im Spiel bist …"));
    }
}
