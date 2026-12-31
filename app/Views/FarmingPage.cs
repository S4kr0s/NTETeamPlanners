using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NtePlanner.App.Ui;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>What the chosen characters together still need to their maximum, against one inventory.</summary>
public sealed class FarmingPage : Page
{
    /// <summary>Rows that show who needs them.</summary>
    static readonly HashSet<string> open = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What is worth planning for first. Other kinds follow, then experience and currencies.</summary>
    static readonly ItemCategory[] order = [ItemCategory.WeeklyBoss, ItemCategory.Ascension, ItemCategory.SkillMaterial, ItemCategory.EnemyDrop, ItemCategory.ArcAscension];

    readonly State state;
    readonly Shell shell;
    readonly StackPanel body = new();
    readonly ContentControl picks = new() { Focusable = false }, pills = new() { Focusable = false };
    readonly List<(string Id, Button Face)> faces = [];
    FarmingPlan plan = new();
    List<string> chosen = [];

    public FarmingPage(State state, Shell shell) : base(L.T("Farming list", "Farmliste"), Scanned(state))
    {
        this.state = state;
        this.shell = shell;
        if (state.Account is null)
        {
            Scroll.Content = Empty("\uE9D5", L.T("Nothing scanned yet", "Noch nichts gescannt"), L.T("Scan your account once. Then you see here what all your characters together still need, minus what you already own.", "Scanne einmal deinen Account. Dann siehst du hier, was alle deine Charaktere zusammen noch brauchen, abzüglich dem, was du schon hast."),
                Button(L.T("Scan account", "Account scannen"), shell.Scan, "Primary"));
            return;
        }
        if (state.Catalog.Characters.Count == 0) { Scroll.Content = Empty("\uE896", L.T("The game data is not here yet", "Die Spieldaten sind noch nicht da"), L.T("Press Update with an internet connection.", "Drücke mit Internetverbindung auf Aktualisieren.")); return; }
        Scroll.Content = body;
        Filters.Children.Add(picks);
        Filters.Children.Add(Sideways(Faces()).Pad(0, 10, 0, 4));
        Filters.Children.Add(pills);
        Refresh();
    }

    static string? Scanned(State state) => state.Account is { } a && a.ScannedAt != default
        ? L.T("scanned ", "gescannt ") + L.Ago(a.ScannedAt) + ", " + a.ScannedAt.ToLocalTime().ToString("g", L.Culture) : null;

    FarmingChoice Choice => state.User.Farming;
    void Set(FarmingChoice choice) { shell.KeepFarming(choice); Refresh(); }

    StackPanel Faces()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 8) };
        var known = state.Catalog.Characters.Values.Where(c => c.Released || state.Owned(c.Id) is not null).Select(state.Played);
        var unknown = state.Account!.Characters.Where(o => state.Catalog.Find(o.Id) is null).Select(o => state.Character(o.Id));
        foreach (var c in known.Concat(unknown).OrderByDescending(c => state.Owned(c.Id) is not null).ThenByDescending(c => c.Rarity).ThenBy(c => L.T(c.Name)))
        {
            var own = state.Owned(c.Id);
            var b = Button(new Art(c.Icon, 46), () => Set(FarmingList.Toggle(Choice, c.Id, state.User.SavedBuilds, state.Account!, state.Catalog)), "Plain", L.T(c.Name))
                .Tip(L.T(c.Name) + (own is null ? L.T(", not owned: from level 1", ", fehlt: ab Level 1") : L.T($", level {own.Level}", $", Level {own.Level}")));
            b.Padding = new(3);
            faces.Add((state.Catalog.MainId(c.Id), b));
            row.Children.Add(b);
        }
        return row;
    }

    void Refresh()
    {
        chosen = FarmingList.Selected(Choice, state.User.SavedBuilds, state.Account!, state.Catalog);
        plan = FarmingList.For(chosen, state.Account!, state.Catalog, Choice.Scope, Choice.UseBoxes);
        foreach (var (id, face) in faces)
        {
            var on = chosen.Contains(id, StringComparer.OrdinalIgnoreCase);
            face.Background = on ? Theme.AccentSoft : Brushes.Transparent;
            face.BorderBrush = on ? Theme.Accent : Brushes.Transparent;
            face.Opacity = on ? 1 : 0.45;
            Mark(face, on);
        }
        DrawFilters();
        DrawBody();
    }

    void DrawFilters()
    {
        var c = Choice;
        List<(FarmingPick, string)> options = [(FarmingPick.TopRank, L.T("My S-rank", "Meine S-Ränge")), (FarmingPick.Owned, L.T("All mine", "Alle meine")), (FarmingPick.Goals, L.T("Saved goals", "Gespeicherte Ziele"))];
        if (c.Pick == FarmingPick.Own) options.Add((FarmingPick.Own, L.T("Own choice", "Eigene")));
        picks.Content = Split(Row(12, Kit.Choice(options, c.Pick, p => { if (p != c.Pick) Set(c with { Pick = p }); }),
            Hint(chosen.Count == 1 ? L.T("1 character", "1 Charakter") : L.T($"{chosen.Count} characters", $"{chosen.Count} Charaktere"))), CopyButton());
        var s = c.Scope;
        pills.Content = Wrap(6,
        [
            Toggle(L.T("Arc", "Arkus"), s.Arc, () => Set(c with { Scope = s with { Arc = !s.Arc } })),
            Toggle(L.T("Console", "Konsole"), s.Console, () => Set(c with { Scope = s with { Console = !s.Console } })),
            Toggle(L.T("Awakening", "Erwachen"), s.Awakening, () => Set(c with { Scope = s with { Awakening = !s.Awakening } })),
            Toggle(L.T("City abilities", "Stadt-Fähigkeiten"), s.CityAbilities, () => Set(c with { Scope = s with { CityAbilities = !s.CityAbilities } })),
            new Border { Width = 10 },
            Toggle(L.T("Apply selection boxes", "Auswahlkisten einrechnen"), c.UseBoxes, () => Set(c with { UseBoxes = !c.UseBoxes })),
            Toggle(L.T("Show finished", "Fertige zeigen"), c.ShowFinished, () => Set(c with { ShowFinished = !c.ShowFinished })),
        ]);
    }

    Button CopyButton()
    {
        var name = L.T("Copy as text", "Als Text kopieren");
        var text = Say(name, 12.5, weight: FontWeights.SemiBold);
        Button b = null!;
        b = Button(Row(7, Symbol("\uE8C8", 13), text), () =>
        {
            try { Clipboard.SetDataObject(AsText(), true); text.Text = L.T("Copied", "Kopiert"); }
            // Another program can hold the clipboard.
            catch (ExternalException) { text.Text = L.T("Clipboard is busy, try again", "Zwischenablage belegt, nochmal versuchen"); }
            var back = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            back.Tick += (_, _) => { back.Stop(); text.Text = name; };
            back.Start();
        }, name: name);
        b.Padding = new(11, 5, 12, 5);
        b.IsEnabled = chosen.Count > 0;
        b.VerticalAlignment = VerticalAlignment.Center;
        return b;
    }

    // The list

    /// <summary>Nothing to farm for a finished one. It stays in sight while it still has to be crafted.</summary>
    bool Visible(FarmingFamily f, FarmingItem i) => Choice.ShowFinished || i.Left > 0 || f.Done && i.Craftable > 0;

    void DrawBody()
    {
        body.Children.Clear();
        if (chosen.Count == 0)
        {
            body.Children.Add(Choice.Pick == FarmingPick.Goals
                ? Empty("\uE734", L.T("No goals saved yet", "Noch keine Ziele gespeichert"), L.T("Save a build for a character, or choose characters above.", "Speichere einen Build für einen Charakter, oder wähle oben Charaktere aus."), Button(L.T("Browse builds", "Builds ansehen"), () => shell.Go("builds"), "Primary"))
                : Empty("\uE716", L.T("Nobody selected", "Niemand ausgewählt"), L.T("Click the characters above that you want to bring to their maximum.", "Klick oben die Charaktere an, die du auf ihr Maximum bringen willst.")));
            return;
        }
        Missing();
        var categories = order.Concat(plan.Families.Select(f => f.Category).Order()).Distinct();
        var sections = categories.Select(c => (Name: InventoryPage.CategoryName(c), Cards: plan.Families.Where(f => f.Category == c).Select(Family).OfType<UIElement>().ToList()))
            .Append((L.T("Experience", "Erfahrung"), plan.Experience.Where(e => e.Left > 0 || Choice.ShowFinished).Select(Experience).ToList()))
            .Append((InventoryPage.CategoryName(ItemCategory.Currency), plan.Currencies.Where(i => i.Left > 0 || Choice.ShowFinished).Select(i => (UIElement)Panel(ItemRow(i))).ToList()))
            .Where(s => s.Item2.Count > 0).ToList();
        if (plan.NothingLeft)
        {
            var (title, text) = plan.NotRead.Count > 0 ? (L.T("Nothing left of what the scan could read", "Nichts mehr offen von dem, was der Scan lesen konnte"), L.T("Scan again to be sure about the rest.", "Scanne nochmal, um beim Rest sicher zu sein."))
                : plan.Boxes.Any(b => b.Used.Count > 0) ? (L.T("Nothing left to farm", "Nichts mehr zu farmen"), L.T("Your selection boxes cover the rest, as shown below.", "Deine Auswahlkisten decken den Rest, siehe unten."))
                : (L.T("Nothing left to farm", "Nichts mehr zu farmen"), plan.Families.Any(f => f.Crafts.Count > 0) ? L.T("You only have to craft what is shown below.", "Du musst nur noch herstellen, was unten steht.") : L.T("You own everything these characters need.", "Du hast alles, was diese Charaktere brauchen."));
            body.Children.Add(sections.Count == 0 && plan.Boxes.All(b => b.Used.Count == 0) ? Empty("\uE73E", title, text)
                : Card(Row(12, Symbol("\uE73E", 20, Theme.Good), Column(2, Title(title, 15), Hint(text, true))), 14, Theme.GoodSoft).Pad(0, 0, 0, 16));
        }
        foreach (var (name, cards) in sections) Section(name, null, cards);
        Boxes();
    }

    void Section(string name, string? hint, IEnumerable<UIElement> cards)
    {
        body.Children.Add(Row(10, Title(name, 15), hint is null ? null : Hint(hint)).Pad(0, 4, 0, 10));
        var tiles = Columns(350, 12);
        tiles.Margin = new(0, 0, 0, 18);
        foreach (var c in cards) tiles.Children.Add(c);
        body.Children.Add(tiles);
    }

    /// <summary>What the numbers below do not contain, first of all.</summary>
    void Missing()
    {
        var lines = new List<UIElement>();
        if (plan.NotRead.Count > 0) lines.Add(Hint(L.T("Not counted, because the scan did not read it: ", "Nicht mitgezählt, weil der Scan es nicht gelesen hat: ") + string.Join(", ", plan.NotRead.Select(L.T)), true));
        if (state.Account!.Gaps.Count > 0) lines.Add(Hint(L.T("Missing in the last scan: ", "Fehlt im letzten Scan: ") + string.Join(", ", state.Account.Gaps.Select(L.T)), true));
        if (lines.Count > 0) body.Children.Add(Card(Split2(Symbol("\uE7BA", 18, Theme.Warn), Column(6, [.. lines])), 14, Theme.WarnSoft).Pad(0, 0, 0, 16));
    }

    static Border Panel(params UIElement?[] rows) => Card(Column(4, rows), 8, Theme.Panel);

    UIElement? Family(FarmingFamily f)
    {
        var rows = f.Items.Where(i => Visible(f, i)).ToList();
        return rows.Count == 0 ? null : Panel([.. rows.Select(ItemRow), f.Crafts.Count == 0 ? null : Crafts(f)]);
    }

    UIElement ItemRow(FarmingItem i)
    {
        var item = state.Item(i.ItemId);
        var detail = Who(i.By, i.Fees);
        if (item.Sources.Count > 0) detail.Children.Add(Split2(Symbol("\uE707", 13, Theme.Muted), Hint(string.Join(" · ", item.Sources.Select(L.T)), true)).Pad(0, 8));
        return Line(i.ItemId, item.Icon, item.Rarity, L.T(item.Name), Numbers(i.Need, i.Have, i.Craftable, i.FromBoxes), i.Left, i.Craftable > 0, detail, Tips.Item(item, i.Have));
    }

    UIElement Experience(FarmingExp e)
    {
        var best = e.Items.Count > 0 ? state.Item(e.Items[0].ItemId) : null;
        var detail = Who(e.By, 0);
        if (e.Items.Any(i => i.Count > 0)) detail.Children.Add(Row(8, [Hint(L.T("You have", "Du hast")), .. e.Items.Where(i => i.Count > 0).Select(i => (UIElement)Small(i.ItemId, L.Short(i.Count)))]).Pad(0, 8));
        var pieces = best is null || e.Left == 0 ? "" : "\n≈ " + L.N((e.Left + best.Exp - 1) / best.Exp) + " × " + L.T(best.Name);
        return Panel(Line("exp " + e.Category, best?.Icon, best?.Rarity ?? Rarity.White, InventoryPage.CategoryName(e.Category), Numbers(e.Need, e.Have, 0, e.FromBoxes) + pieces, e.Left, false, detail, null));
    }

    static string Numbers(long need, long have, long craftable, long boxes) => string.Join(" · ", new[]
    {
        L.T($"{L.N(need)} needed", $"{L.N(need)} nötig"), L.T($"{L.N(have)} owned", $"{L.N(have)} im Besitz"),
        craftable == 0 ? null : L.T($"{L.N(craftable)} craftable", $"{L.N(craftable)} herstellbar"), boxes == 0 ? null : L.T($"{L.N(boxes)} from boxes", $"{L.N(boxes)} aus Kisten"),
    }.OfType<string>());

    /// <summary>Picture, name and numbers, and large what is left. A click shows who needs it.</summary>
    static UIElement Line(string key, string? icon, Rarity rarity, string name, string numbers, long left, bool craft, StackPanel detail, object? tip)
    {
        var title = Say(name, 13.5, weight: FontWeights.SemiBold);
        var result = left > 0 ? Big(L.N(left), 22, Theme.Warn) : craft ? Say(L.T("craft", "herstellen"), 13, Theme.Accent, FontWeights.SemiBold) : Symbol("\uE73E", 18, Theme.Good);
        var arrow = Symbol("", 10, Theme.Faint);
        void Show() { var on = open.Contains(key); detail.Visibility = on ? Visibility.Visible : Visibility.Collapsed; arrow.Text = on ? "\uE70E" : "\uE70D"; }
        detail.Margin = new(66, 2, 10, 8);
        Show();
        var button = Button(Split(Split2(ItemTile(icon, rarity, 46).Tip(tip), Column(2, title, Hint(numbers, true)).At(HorizontalAlignment.Left)), Row(10, result, arrow).Pad(12)), () => { if (!open.Remove(key)) open.Add(key); Show(); }, "Plain",
            left > 0 ? L.T($"{name}, {L.N(left)} left", $"{name}, noch {L.N(left)}") : name);
        button.Padding = new(6);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return Column(0, button, detail);
    }

    /// <summary>The left part keeps its size, the right one takes the space.</summary>
    static DockPanel Split2(FrameworkElement left, FrameworkElement right)
    {
        var d = new DockPanel();
        left.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new(12, right.Margin.Top, right.Margin.Right, right.Margin.Bottom);
        d.Children.Add(left);
        d.Children.Add(right);
        return d;
    }

    StackPanel Who(List<Share> by, long fees)
    {
        var chips = by.Select(s =>
        {
            var c = state.Played(state.Character(s.CharacterId));
            return Pill(new Art(c.Icon, 24), L.T(c.Name), s.Count);
        }).ToList();
        if (fees > 0) chips.Add(Pill(Symbol("\uE90F", 13, Theme.Muted), L.T("Crafting", "Herstellen"), fees));
        if (chips.Count == 0) chips.Add(Hint(L.T("Nobody needs it directly, only for crafting.", "Braucht niemand direkt, nur zum Herstellen.")));
        return Column(0, Wrap(6, chips));

        static UIElement Pill(UIElement picture, string name, long count) => new Border { Background = Theme.Raised, CornerRadius = new(14), Padding = new(6, 2, 10, 2), Child = Row(6, picture, Hint(name), Big(L.N(count), 13)) };
    }

    UIElement Small(string id, string count)
    {
        var item = state.Item(id);
        return Row(5, ItemTile(item.Icon, item.Rarity, 26), Big(count, 13)).Tip(L.T(item.Name)).Name(L.T(item.Name));
    }

    /// <summary>"Make 20 of these, then 11 of those", with its price.</summary>
    UIElement Crafts(FarmingFamily f)
    {
        var steps = new List<UIElement> { Symbol("\uE90F", 13, Theme.Accent), Say(L.T("Craft", "Herstellen"), 12.5, Theme.Accent, FontWeights.SemiBold) };
        foreach (var c in f.Crafts)
        {
            if (steps.Count > 2) steps.Add(Symbol("\uE72A", 10, Theme.Muted));
            steps.Add(Small(c.ItemId, "×" + L.N(c.Count)));
        }
        steps.AddRange(f.Fees.Select(c => Row(4, new Art(state.Item(c.ItemId).Icon, 18), Hint(L.N(c.Count))).Tip(L.T("Price: ", "Kosten: ") + L.N(c.Count) + " " + L.T(state.Item(c.ItemId).Name))));
        return new Border { BorderBrush = Theme.Line, BorderThickness = new(0, 1, 0, 0), Padding = new(12, 8, 8, 4), Child = Wrap(8, steps) };
    }

    // Selection boxes

    void Boxes()
    {
        if (plan.NothingLeft && plan.Boxes.All(b => b.Used.Count == 0)) return;
        var name = L.T("Selection boxes", "Auswahlkisten");
        // A catalog from before the boxes were read. It is replaced with the next update.
        if (!state.Catalog.Items.Values.Any(i => i.Choices is not null)) { body.Children.Add(Row(10, Title(name, 15), Hint(L.T("press Update to load what is in them", "drücke auf Aktualisieren, um ihren Inhalt zu laden"))).Pad(0, 4, 0, 10)); return; }
        if (plan.Boxes.Count == 0) return;
        Section(name, Choice.UseBoxes ? L.T("counted above", "oben eingerechnet") : L.T("not counted above", "oben nicht eingerechnet"), plan.Boxes.Select(Box));
    }

    UIElement Box(FarmingBox b)
    {
        var item = state.Item(b.ItemId);
        var used = b.Used.Sum(u => u.Boxes);
        var text = b.Choices.Count == 0 ? Say(L.T("contents unknown", "Inhalt unbekannt"), 12, Theme.Warn)
            : Hint(Choice.UseBoxes ? L.T($"{L.N(used)} of {L.N(b.Count)} used", $"{L.N(used)} von {L.N(b.Count)} benutzt") : L.T($"{L.N(b.Count)} owned, each gives one of these", $"{L.N(b.Count)} im Besitz, je eins davon"));
        var choices = b.Choices.Select(c =>
        {
            var i = state.Item(c.ItemId);
            var use = b.Used.FirstOrDefault(u => State.Same(u.ItemId, c.ItemId));
            var help = b.Useful.Contains(c.ItemId, StringComparer.OrdinalIgnoreCase);
            var tile = ItemTile(i.Icon, i.Rarity, 40, c.Count > 1 ? "×" + L.Short(c.Count) : null, dim: !help);
            var tip = Column(6, Tips.Item(i, state.Have(i.Id)), use is null ? help ? null : Hint(L.T("You do not need this.", "Das brauchst du nicht.")) : Say(L.T($"{L.N(use.Boxes)} boxes give {L.N(use.Count)}", $"{L.N(use.Boxes)} Kisten geben {L.N(use.Count)}"), 12.5, Theme.Good));
            return (UIElement)Column(2, tile, use is null ? null : Big("+" + L.Short(use.Count), 12.5, Theme.Good).At(HorizontalAlignment.Center)).Tip(tip).Name(L.T(i.Name));
        }).ToList();
        foreach (var c in choices) ((FrameworkElement)c).VerticalAlignment = VerticalAlignment.Top;
        return Card(Column(10, Split2(ItemTile(item.Icon, item.Rarity, 46, L.Short(b.Count)), Column(2, Say(L.T(item.Name), 13.5, weight: FontWeights.SemiBold, wrap: true), text)), choices.Count == 0 ? null : Wrap(6, choices)), 14, Theme.Panel);
    }

    // As text

    string AsText()
    {
        var t = new StringBuilder();
        t.AppendLine(L.T("NTE farming list", "NTE-Farmliste") + ": " + string.Join(", ", chosen.Select(id => L.T(state.Character(id).Name))));
        if (Scanned(state) is { } scanned) t.AppendLine(scanned);
        void Group(string name, IEnumerable<string> lines)
        {
            var all = lines.ToList();
            if (all.Count > 0) t.AppendLine().AppendLine(name).AppendJoin(Environment.NewLine, all.Select(l => "- " + l)).AppendLine();
        }
        string Of(string id, long count) => $"{L.N(count)} × {L.T(state.Item(id).Name)}";
        foreach (var c in order.Concat(plan.Families.Select(f => f.Category).Order()).Distinct())
            Group(InventoryPage.CategoryName(c), plan.Families.Where(f => f.Category == c).SelectMany(f => f.Items).Where(i => i.Left > 0).Select(i => Of(i.ItemId, i.Left)));
        Group(L.T("Experience", "Erfahrung"), plan.Experience.Where(e => e.Left > 0).Select(e => $"{L.N(e.Left)} {InventoryPage.CategoryName(e.Category)}"));
        Group(InventoryPage.CategoryName(ItemCategory.Currency), plan.Currencies.Where(i => i.Left > 0).Select(i => Of(i.ItemId, i.Left)));
        if (plan.NothingLeft) t.AppendLine().AppendLine(L.T("Nothing left to farm", "Nichts mehr zu farmen"));
        Group(L.T("Already taken off, craft it from what you have", "Schon abgezogen, stell es aus deinem Bestand her"), plan.Families.SelectMany(f => f.Crafts).Select(c => Of(c.ItemId, c.Count)));
        Group(L.T("Already taken off, choose it from your boxes", "Schon abgezogen, wähle es aus deinen Kisten"), plan.Boxes.SelectMany(b => b.Used.Select(u => $"{Of(u.ItemId, u.Count)} ({L.N(u.Boxes)} × {L.T(state.Item(b.ItemId).Name)})")));
        Group(L.T("Not counted, because the scan did not read it", "Nicht mitgezählt, weil der Scan es nicht gelesen hat"), plan.NotRead.Select(L.T));
        return t.ToString().TrimEnd();
    }
}
