using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using NtePlanner.App.Ui;
using NtePlanner.App.Views;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App;

/// <summary>What the window can ask the app to do.</summary>
public interface IActions
{
    void Scan();
    void Update();
    void SaveUser();
    void SetLanguage(string language);
    string DataFolder { get; }
    /// <summary>Text for the header while something runs in the background, else null.</summary>
    string? Busy { get; }
    /// <summary>Version of the app that is downloaded and waits, else null.</summary>
    string? AppReady { get; }
    string AppState { get; }
    bool UpdateApp { get; set; }
    void CheckApp();
    void InstallApp();
    /// <summary>Per source, how the last update went.</summary>
    IReadOnlyList<(string Name, string State, bool Ok, Action? Fix)> Sources { get; }
}

/// <summary>Window with side bar, head line, the current page and sheets on top of it.</summary>
public sealed class Shell : Window
{
    readonly State state;
    readonly IActions actions;
    readonly StackPanel nav = new() { Margin = new(10, 6, 10, 10) };
    readonly ContentControl page = new() { Focusable = false };
    readonly ContentControl status = new() { Focusable = false };
    readonly Grid sheets = new();
    DockPanel root = null!;
    Button size = null!;
    string current = "characters";

    public Shell(State state, IActions actions)
    {
        this.state = state;
        this.actions = actions;
        Title = "NTE Planner";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        // On a small screen no larger than what the task bar leaves free.
        var room = SystemParameters.WorkArea;
        MinWidth = Math.Min(900, room.Width);
        MinHeight = Math.Min(560, room.Height);
        Width = Math.Min(1440, room.Width);
        Height = Math.Min(900, room.Height);
        Background = Theme.Window;
        Foreground = Theme.Text;
        FontFamily = Theme.Body;
        FontSize = 13;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowChrome.SetWindowChrome(this, new() { CaptionHeight = 56, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), CornerRadius = new(0), UseAeroCaptionButtons = false });
        Content = Frame();
        state.Changed += Rebuild;
        Closed += (_, _) => state.Changed -= Rebuild;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && sheets.Children.Count > 0) { CloseSheet(); e.Handled = true; }
            else if (Back is not null && !SheetOpen && (e.Key is Key.Escape or Key.Back)) { GoBack(); e.Handled = true; }
            else if (current == "character" && sheets.Children.Count == 0 && (e.Key is Key.Escape or Key.Back)) { Go("characters"); e.Handled = true; }
            else if (current == "character" && sheets.Children.Count == 0 && (e.Key is Key.Left or Key.Right)) { Step(e.Key == Key.Left ? -1 : 1); e.Handled = true; } };
        Rebuild();
    }

    /// <summary>The whole inside, so it can also be drawn without a window.</summary>
    public UIElement Frame()
    {
        if (frame is not null) return frame;
        root = new DockPanel { Background = Theme.Window };
        var top = new DockPanel { Height = 56 };
        DockPanel.SetDock(top, Dock.Top);
        var buttons = Row(0, Caption("\uE921", L.T("Minimize", "Minimieren"), () => WindowState = WindowState.Minimized), size = Caption("\uE922", L.T("Maximize", "Maximieren"), () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized), Caption("\uE8BB", L.T("Close", "Schließen"), Close));
        buttons.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(buttons);
        DockPanel.SetDock(status, Dock.Right);
        status.Margin = new(0, 0, 14, 0);
        status.VerticalAlignment = VerticalAlignment.Center;
        WindowChrome.SetIsHitTestVisibleInChrome(status, true);
        top.Children.Add(status);
        top.Children.Add(Row(10, new Border { Width = 26, Height = 26, CornerRadius = new(8), Background = Theme.Accent, Child = Big("N", 17, Theme.OnAccent).At(HorizontalAlignment.Center) }, Big("NTE Planner", 16)).Pad(18));
        root.Children.Add(top);
        var side = new Border { Width = 206, Child = nav };
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(new Border { Background = Theme.Of("#19181F"), BorderBrush = Theme.Line, BorderThickness = new(1, 1, 0, 0), CornerRadius = new(16, 0, 0, 0), Child = page });
        StateChanged += (_, _) =>
        {
            var full = WindowState == WindowState.Maximized;
            root.Margin = full ? new(7) : new(0);
            var name = full ? L.T("Restore", "Verkleinern") : L.T("Maximize", "Maximieren");
            size.Content = Symbol(full ? "\uE923" : "\uE922", 10);
            size.Name(name).Tip(name);
        };
        return frame = Layers(root, sheets);
    }
    UIElement? frame;

    Button Caption(string glyph, string name, Action click)
    {
        var b = Glyph(glyph, name, click, 10);
        b.Width = 46;
        b.Height = 34;
        SetCorner(b, new(0));
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    string? character;
    public void OpenCharacter(string id) { character = id; Go("character"); }
    /// <summary>To the next or previous character of the overview.</summary>
    public void Step(int by)
    {
        var order = CharactersPage.Order.Count > 0 ? CharactersPage.Order : [.. state.Account?.Characters.Select(c => c.Id) ?? []];
        if (current != "character" || order.Count == 0) return;
        OpenCharacter(order[((order.FindIndex(o => State.Same(o, character)) + by) % order.Count + order.Count) % order.Count]);
    }

    public void Go(string name) => Go(name, null);
    void Go(string name, Place? back) { current = name; Back = back; CloseSheet(); Rebuild(); }

    public sealed record Place(string Page, string? Character);
    /// <summary>Where the page of builds or of one goal was opened from.</summary>
    public Place? Back { get; private set; }
    /// <summary>From a page that itself has a way back, that one stays.</summary>
    Place Here => Back ?? new(current, current == "character" ? character : null);
    public void GoBack()
    {
        if (Back is not { } to) return;
        if (to.Character is { } id) OpenCharacter(id); else Go(to.Page);
    }

    public string NameOf(string page) => page switch
    {
        "characters" => L.T("Characters", "Charaktere"), "teams" => L.T("My teams", "Meine Teams"), "inventory" => L.T("Inventory", "Inventar"), "bonds" => L.T("Bonds", "Bindungen"),
        "builds" => "Builds", "lineups" => L.T("Team ideas", "Team-Ideen"), "tiers" => L.T("Tier lists", "Tier-Listen"), "saved" => L.T("Saved", "Gespeichert"), "farming" => L.T("Farming list", "Farmliste"), _ => L.T("Settings", "Einstellungen"),
    };

    string shown = "";
    public void Rebuild()
    {
        var offset = shown == current && page.Content is Views.Page old ? old.Offset : 0;
        shown = current;
        nav.Children.Clear();
        Group("Account");
        Entry("characters", "\uE716", NameOf("characters"));
        Entry("teams", "\uE902", NameOf("teams"));
        Entry("inventory", "\uE7B8", NameOf("inventory"));
        Entry("bonds", "\uEB51", NameOf("bonds"));
        Group("Guide");
        Entry("builds", "\uE8FD", NameOf("builds"));
        Entry("lineups", "\uE8D4", NameOf("lineups"));
        Entry("tiers", "\uE8CB", NameOf("tiers"));
        Group(L.T("Goals", "Ziele"));
        Entry("saved", "\uE734", NameOf("saved"), state.User.SavedBuilds.Count + state.User.SavedTeams.Count);
        Entry("farming", "\uE9D5", NameOf("farming"));
        nav.Children.Add(new Border { Height = 18 });
        Entry("settings", "\uE713", NameOf("settings"));
        Status();
        page.Content = current switch
        {
            "character" when character is not null => new CharacterView(state, this, state.Character(character)),
            "teams" => new TeamsPage(state, this),
            "inventory" => new InventoryPage(state),
            "bonds" => new BondsPage(state, this),
            "builds" => new BuildsPage(state, this),
            "lineups" => new TeamBuildsPage(state, this),
            "tiers" => new TierListsPage(state, this),
            "saved" => new SavedPage(state, this),
            "farming" => new FarmingPage(state, this),
            "goal" when state.User.SavedBuilds.FirstOrDefault(b => b.Id == goal) is { } b => new GoalPage(state, this, b),
            "settings" => new SettingsPage(state, actions),
            _ => new CharactersPage(state, this),
        };
        (page.Content as Views.Page)?.Restore(offset);
    }

    void Group(string text) => nav.Children.Add(Say(text, 11.5, Theme.Faint, FontWeights.SemiBold).Pad(12, 14, 0, 6));

    void Entry(string name, string glyph, string text, int count = 0)
    {
        var on = name == current || name == "characters" && (current == "character" || current == "goal" && Back?.Character is not null) || name == "saved" && current == "goal" && Back?.Character is null;
        var b = Button(Row(12, Symbol(glyph, 16, on ? Theme.Accent : Theme.Muted), Say(text, 13.5, on ? Theme.Text : Theme.Muted, on ? FontWeights.SemiBold : FontWeights.Normal), count == 0 ? null : Chip(count.ToString(), Theme.Muted, size: 11)), () => Go(name), "Plain", text);
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        b.Background = on ? Theme.Raised : Brushes.Transparent;
        b.BorderBrush = on ? Theme.Line : Brushes.Transparent;
        b.Margin = new(0, 1, 0, 1);
        nav.Children.Add(b);
    }

    /// <summary>News about the app's own update.</summary>
    public void AppChanged() { Status(); (page.Content as SettingsPage)?.AppChanged(); }

    /// <summary>Refreshes only the head line, for progress texts.</summary>
    public void Status()
    {
        var busy = actions.Busy;
        var scanned = state.Account is { } a && a.ScannedAt != default ? L.T("Scanned ", "Gescannt ") + L.Ago(a.ScannedAt) : null;
        var update = Button(Row(7, Symbol("\uE72C", 13), Say(L.T("Update", "Aktualisieren"), 13, weight: FontWeights.SemiBold)), actions.Update, name: L.T("Update", "Aktualisieren")).Tip(L.T("Fetch the latest game data, builds and teams", "Neueste Spieldaten, Builds und Teams holen"));
        update.IsEnabled = busy is null;
        var fresh = actions.AppReady is { } v ? Button(Row(7, Symbol("\uE896", 13, Theme.Good), Say(L.T($"Version {v}: restart", $"Version {v}: neu starten"), 13, weight: FontWeights.SemiBold)), actions.InstallApp, name: L.T("Install the new version", "Neue Version installieren")).Tip(L.T("The new version is loaded. The app closes, installs it and comes back.", "Die neue Version ist geladen. Die App schließt sich, installiert sie und kommt wieder.")) : null;
        if (fresh is not null) fresh.Background = Theme.GoodSoft;
        status.Content = Row(12, fresh, Hint(busy ?? scanned ?? ""), update,
            Button(Row(8, Symbol("\uE768", 13), Say(L.T("Scan account", "Account scannen"), 13, Theme.OnAccent, FontWeights.SemiBold)), actions.Scan, "Primary", L.T("Scan account", "Account scannen")));
    }

    // Sheets

    public bool SheetOpen => sheets.Children.Count > 0;
    IInputElement? before;

    public void OpenSheet(string title, UIElement content, double width = 760, UIElement? actionsRow = null)
    {
        if (!SheetOpen) before = Keyboard.FocusedElement;
        sheets.Children.Clear();
        var shade = new Border { Background = Theme.Of("#99000000") };
        shade.MouseLeftButtonDown += (_, _) => CloseSheet();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content, FocusVisualStyle = null, Padding = new(0, 0, 10, 0) };
        var d = new DockPanel();
        var head = Split(Big(title, 20), Row(8, actionsRow, Glyph("\uE8BB", L.T("Close", "Schließen"), CloseSheet, 11))).Pad(0, 0, 0, 14);
        DockPanel.SetDock(head, Dock.Top);
        d.Children.Add(head);
        d.Children.Add(scroll);
        var card = Card(d, 20, Theme.Panel, 20);
        card.MaxWidth = width;
        card.Margin = new(24, 70, 24, 24);
        card.VerticalAlignment = VerticalAlignment.Top;
        card.BorderBrush = Theme.LineStrong;
        sheets.Children.Add(shade);
        sheets.Children.Add(card);
        // The keyboard stays inside the sheet until it closes.
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.None);
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        scroll.Focus();
    }

    public void CloseSheet()
    {
        if (!SheetOpen) return;
        sheets.Children.Clear();
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Continue);
        before?.Focus();
        before = null;
    }

    public void OpenMaterials(Character c) => OpenSheet(L.T($"Materials for {L.T(c.Name)}", $"Materialien für {L.T(c.Name)}"), MaterialsPanel.Make(state, c), 980);

    string? goal;
    /// <summary>The character against its build in use; without one, the builds to choose from.</summary>
    public void OpenBuild(Character c) { if (state.LinkedBuild(c.Id) is { } b) OpenBuild(b); else ShowBuilds(c); }
    public void OpenBuild(Build b) { goal = b.Id; Go("goal", Here); }

    public void ShowBuilds(Character c)
    {
        var from = current == "builds" ? Back : Here;
        BuildsPage.Focus(c.Id);
        Go("builds", from);
    }

    // Saving

    void Save() { actions.SaveUser(); state.Touch(); }

    /// <summary>Only the page itself shows it, so nothing else is rebuilt.</summary>
    public void KeepFarming(FarmingChoice choice) { state.User.Farming = choice; actions.SaveUser(); }

    public void Scan() => actions.Scan();

    /// <summary>Saves the build and makes it the character's goal.</summary>
    public void SaveBuild(Build b)
    {
        if (!state.IsSaved(b)) state.User.SavedBuilds.Add(b);
        state.User.CharacterBuilds[state.Catalog.MainId(b.CharacterId)] = b.Id;
        Save();
    }

    public void ForgetBuild(Build b)
    {
        state.User.SavedBuilds.RemoveAll(s => s.Id == b.Id);
        foreach (var k in state.User.CharacterBuilds.Where(x => x.Value == b.Id).Select(x => x.Key).ToList()) 
        {
            // The next saved build of the character takes over.
            if (state.SavedBuilds(b.CharacterId).FirstOrDefault() is { } next) state.User.CharacterBuilds[k] = next.Id;
            else state.User.CharacterBuilds.Remove(k);
        }
        CloseSheet();
        if (current == "goal" && goal == b.Id) { if (state.LinkedBuild(b.CharacterId) is { } other) goal = other.Id; else { Save(); GoBack(); return; } }
        Save();
    }

    public void SaveTeam(TeamBuild t)
    {
        if (state.User.SavedTeams.RemoveAll(s => s.Id == t.Id) == 0) state.User.SavedTeams.Add(t);
        else foreach (var k in state.User.TeamBuilds.Where(x => x.Value == t.Id).Select(x => x.Key).ToList()) state.User.TeamBuilds.Remove(k);
        Save();
    }

    public void DeleteTeam(OwnedTeam t) { state.User.OwnTeams.Remove(t); state.User.TeamBuilds.Remove(t.Name); Save(); }

    public void EditTeam(OwnedTeam? old)
    {
        var chosen = old?.CharacterIds.ToList() ?? [];
        var name = new TextBox { Text = old?.Name ?? L.T("Team ", "Team ") + (state.User.OwnTeams.Count + 1), Width = 260, HorizontalAlignment = HorizontalAlignment.Left }.Name(L.T("Team name", "Teamname"));
        var body = Column(16, name);
        Button save = null!;
        void Ready() => save.IsEnabled = name.Text.Trim().Length > 0 && chosen.Count > 0;
        name.TextChanged += (_, _) => Ready();
        void Draw()
        {
            if (body.Children.Count > 1) body.Children.RemoveAt(1);
            var mine = state.Account is null ? state.Catalog.Characters.Values.Where(c => c.Released) : state.Account.Characters.Select(o => state.Character(o.Id));
            var faces = mine.OrderByDescending(c => c.Rarity).ThenBy(c => L.T(c.Name)).Select(c =>
            {
                var on = chosen.Any(x => State.Same(x, c.Id));
                var b = TeamsPage.Slot(state, c, null, null, () => { if (chosen.RemoveAll(x => State.Same(x, c.Id)) == 0 && chosen.Count < 4) chosen.Add(c.Id); Draw(); Ready(); });
                b.BorderBrush = on ? Theme.Accent : Brushes.Transparent;
                b.Background = on ? Theme.AccentSoft : Brushes.Transparent;
                return (UIElement)b;
            });
            var wrap = Wrap(6, faces);
            wrap.Margin = new(0, 16, -6, 0);
            body.Children.Add(wrap);
        }
        Draw();
        save = Button(L.T("Save", "Speichern"), () =>
        {
            var label = name.Text.Trim();
            if (label.Length == 0 || chosen.Count == 0) return;
            string? goal = null;
            if (old is not null) { state.User.OwnTeams.Remove(old); state.User.TeamBuilds.Remove(old.Name, out goal); }
            // Links hang on the name, so it has to be unique.
            var unique = label;
            for (var i = 2; state.User.OwnTeams.Concat(state.Account?.Teams ?? []).Any(t => t.Name == unique); i++) unique = $"{label} ({i})";
            state.User.OwnTeams.Add(new(unique, chosen, false));
            if (goal is not null) state.User.TeamBuilds[unique] = goal;
            CloseSheet();
            Save();
        }, "Primary");
        Ready();
        OpenSheet(old is null ? L.T("New team", "Neues Team") : L.T("Edit team", "Team bearbeiten"), body, 860, save);
        name.Focus();
    }

    public void LinkTeam(OwnedTeam t)
    {
        var saved = state.User.SavedTeams.Select(s => s.Id).ToHashSet();
        var list = state.User.SavedTeams.Concat(state.WebTeams.Where(w => !saved.Contains(w.Id)))
            .Select(w => (w, Common: w.Slots.Count(s => t.CharacterIds.Contains(s.CharacterId, StringComparer.OrdinalIgnoreCase) || s.Alternatives.Any(a => t.CharacterIds.Contains(a, StringComparer.OrdinalIgnoreCase)))))
            .Where(x => x.Common > 0).OrderByDescending(x => x.Common).Take(12);
        var body = Column(10, [.. list.Select(x =>
        {
            var b = Button(Row(12, SourceMark.Of(x.w.Source), Row(4, [.. x.w.Slots.Select(s => new Art(state.Character(s.CharacterId).Icon, 44))]), Say(L.T(x.w.Name), 13.5, weight: FontWeights.SemiBold), Hint($"{x.Common} / {x.w.Slots.Count}")), () =>
            {
                if (!saved.Contains(x.w.Id)) state.User.SavedTeams.Add(x.w);
                state.User.TeamBuilds[t.Name] = x.w.Id;
                CloseSheet();
                Save();
            }, name: L.T(x.w.Name));
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            return (UIElement)b;
        })]);
        OpenSheet(L.T($"Goal for {t.Name}", $"Ziel für {t.Name}"), body.Children.Count == 0 ? Hint(L.T("No recommended team has any of these characters.", "Kein empfohlenes Team enthält einen dieser Charaktere.")) : body);
    }
}
