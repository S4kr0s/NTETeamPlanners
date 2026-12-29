using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>The character against its build: what is open, which modules to swap, what it costs.</summary>
public static class ComparePanel
{
    public static FrameworkElement Make(State state, Shell shell, Build b)
    {
        var c = state.Character(b.CharacterId);
        if (Checks.Compare(state, c, b) is not { } result) return BuildCard.Make(state, shell, b);

        var all = result.Differences.Where(d => d.Kind is not (DifferenceKind.SubStats or DifferenceKind.GearLevel) || d.Ok == false).ToList();
        var open = all.Where(d => d.Ok != true).OrderBy(d => d.Ok is null).ToList();
        var fine = all.Where(d => d.Ok == true).ToList();
        var left = Column(8, [
            Title(open.Count == 0 ? L.T("Nothing open", "Nichts offen") : open.All(d => d.Ok is null) ? L.T("Not in the scan", "Nicht im Scan") : L.T($"{open.Count(d => d.Ok == false)} to do", $"{open.Count(d => d.Ok == false)} offen"), 15),
            .. open.Select(d => Line(state, c, d)),
            fine.Count == 0 ? null : Title(L.T("Already right", "Passt schon"), 15).Pad(0, 10, 0, 0),
            fine.Count == 0 ? null : Wrap(8, fine.Select(d => (UIElement)Column(3, Layers(Picture(state, c, d, 40), Mark(true).At(HorizontalAlignment.Right, VerticalAlignment.Top)).Wide(44).At(HorizontalAlignment.Center), Say(What(d), 10.5, Theme.Muted).At(HorizontalAlignment.Center)).Wide(76).Tip(L.T(d.Text)))),
        ]);
        var linked = state.LinkedBuild(c.Id)?.Id == b.Id;
        var head = Split(((FrameworkElement)BuildCard.Source(b.Source, b.Url)).At(HorizontalAlignment.Left), Row(4,
            linked ? Chip(L.T("In use", "Aktiv"), Theme.Good, Theme.GoodSoft) : Button(L.T("Use", "Nutzen"), () => shell.SaveBuild(b)),
            Button(L.T("Remove", "Entfernen"), () => shell.ForgetBuild(b), "Plain")));
        var top = new Grid();
        top.ColumnDefinitions.Add(new());
        top.ColumnDefinitions.Add(new() { Width = new(470) });
        var right = Card(Column(12, head, BuildCard.Body(state, b)), 14);
        right.VerticalAlignment = VerticalAlignment.Top;
        right.Margin = new(18, 0, 0, 0);
        Grid.SetColumn(right, 1);
        top.Children.Add(left);
        top.Children.Add(right);
        // Below each other when there is no room for both.
        top.RowDefinitions.Add(new() { Height = GridLength.Auto });
        top.RowDefinitions.Add(new() { Height = GridLength.Auto });
        top.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 820;
            if (narrow == (Grid.GetRow(right) == 1)) return;
            Grid.SetRow(right, narrow ? 1 : 0);
            Grid.SetColumn(right, narrow ? 0 : 1);
            top.ColumnDefinitions[1].Width = new(narrow ? 0 : 470);
            right.Margin = narrow ? new(0, 16, 0, 0) : new(18, 0, 0, 0);
        };

        var body = Column(20, top);
        if (result.Better.Count > 0) body.Children.Add(Column(10, Title(L.T("Better pieces you already own", "Bessere Teile, die du schon hast"), 15), Wrap(12, result.Better.OrderBy(x => x.WornBy is not null).Take(6).Select(x => Swap(state, b, x)))).Pad(0, 20));
        if (result.Gear.Count > 0) body.Children.Add(Column(10, Row(10, Title(L.T("Equipped now", "Aktuell angelegt"), 15), b.SubStats.Count == 0 ? null : Hint(L.T("green = wanted by the build", "grün = vom Build gewünscht"))),
            Wrap(10, result.Gear.Select(r => (UIElement)GearCard.Make(state, r.Gear, b, 182, small: true)))).Pad(0, 20));
        body.Children.Add(Column(10, Title(L.T("Materials still needed", "Noch nötiges Material"), 15), MaterialsPanel.List(state, Planner.ForBuild(b, state.Account!, state.Catalog, c.Id))).Pad(0, 20));
        return body;
    }

    static Border Mark(bool? ok) => new()
    {
        Width = 18, Height = 18, CornerRadius = new(9), Background = ok switch { true => Theme.Good, false => Theme.Warn, _ => Theme.LineStrong },
        Child = (ok is null ? Big("?", 11) : Symbol(ok == true ? "\uE73E" : "\uE711", 9, Theme.OnAccent)).At(HorizontalAlignment.Center),
    };

    static UIElement Line(State state, Character c, Difference d)
    {
        var (what, value) = d.Kind switch
        {
            DifferenceKind.NotOwned => (L.T("Character", "Charakter"), ""),
            DifferenceKind.Arc => (L.T("Arc", "Arkus"), ""),
            DifferenceKind.Set => (L.T("Cartridge set", "Kassetten-Set"), Steps(d)),
            DifferenceKind.Module => (L.T("Module shape", "Modulform"), Steps(d)),
            DifferenceKind.MainStat => (L.T("Main stat", "Hauptwert"), ""),
            DifferenceKind.SubStats => (L.T("No wanted sub stat", "Kein gewünschter Nebenwert"), ""),
            DifferenceKind.GearLevel => (L.T("Module level", "Modul-Level"), Steps(d)),
            DifferenceKind.ArcLevel => (L.T("Arc level", "Arkus-Level"), Steps(d)),
            DifferenceKind.Skill => (L.T("Ability", "Fähigkeit"), Steps(d)),
            DifferenceKind.Awakening => (L.T("Awakening", "Erwachen"), ""),
            DifferenceKind.StatGoal => (L.T("Stat goal", "Zielwert"), d.Id is null || d.Want is null ? "" : (d.Have is { } h ? Format.Stat(state.Stat(d.Id), h) : "?") + " → " + Format.Stat(state.Stat(d.Id), d.Want.Value)),
            DifferenceKind.Requirement => (L.T("For full effect", "Für volle Wirkung"), Steps(d)),
            _ => ("", Steps(d)),
        };
        var name = Say(L.T(d.Text), 13.5, weight: FontWeights.SemiBold, wrap: true);
        var line = new DockPanel();
        var picture = Layers(Picture(state, c, d, 42), Mark(d.Ok).At(HorizontalAlignment.Right, VerticalAlignment.Top)).Wide(48);
        line.Children.Add(picture);
        var number = Big(value, 15, d.Ok == false ? Theme.Warn : Theme.Muted).Pad(10);
        DockPanel.SetDock(number, Dock.Right);
        line.Children.Add(number);
        line.Children.Add(Column(1, Hint(d.Ok is null ? what + L.T(" (not in the scan)", " (nicht im Scan)") : what), name).At(HorizontalAlignment.Left).Pad(10));
        return Card(line, 10);
    }

    /// <summary>One word under a small picture.</summary>
    static string What(Difference d) => d.Kind switch
    {
        DifferenceKind.Arc => L.T("Arc", "Arkus"), DifferenceKind.ArcLevel => L.T("Arc level", "Arkus-Lv"), DifferenceKind.Set => "Set", DifferenceKind.Module => L.T("Module", "Modul"),
        DifferenceKind.MainStat => L.T("Main stat", "Hauptwert"), DifferenceKind.SubStats => L.T("Sub stats", "Nebenwerte"), DifferenceKind.GearLevel => L.T("Module lv", "Modul-Lv"),
        DifferenceKind.Skill => L.T("Ability", "Fähigkeit"), DifferenceKind.Awakening => L.T("Awakening", "Erwachen"), DifferenceKind.StatGoal => L.T("Goal", "Zielwert"),
        DifferenceKind.Requirement => L.T("Condition", "Bedingung"), _ => "Level",
    };

    static string Steps(Difference d) => d.Want is not { } want ? "" : $"{(d.Have is { } h ? L.Short((long)h) : "?")} → {L.Short((long)want)}";

    static FrameworkElement Picture(State state, Character c, Difference d, double size)
    {
        var id = d.Id ?? "";
        var gear = state.Account?.Gear.FirstOrDefault(g => g.InstanceId == id);
        UIElement Disc(string? icon) => new Border { Width = size, Height = size, CornerRadius = new(size / 2), Background = Theme.Raised, Child = new Art(icon, size * 0.66, Theme.Text) };
        UIElement OfGear(GearItem g) => ItemTile(g.Icon, g.Rarity, size);
        return (FrameworkElement)(d.Kind switch
        {
            DifferenceKind.Arc or DifferenceKind.ArcLevel => ItemTile(state.Arc(id).Icon, state.Arc(id).Rarity, size),
            DifferenceKind.Set => new Art(state.Catalog.Sets.GetValueOrDefault(id)?.Icon, size),
            DifferenceKind.MainStat or DifferenceKind.SubStats or DifferenceKind.GearLevel when gear is not null => OfGear(state.Gear(gear.Id)),
            DifferenceKind.Module => OfGear(state.Gear(id)),
            DifferenceKind.Skill => Disc(c.Skills.FirstOrDefault(s => State.Same(s.Id, id))?.Icon),
            DifferenceKind.Awakening => Disc(c.Awakenings.FirstOrDefault(a => a.Order == (int)(d.Want ?? 0))?.Icon),
            DifferenceKind.StatGoal => Disc(state.Stat(id).Icon),
            DifferenceKind.Requirement when state.Catalog.Items.ContainsKey(id) => ItemTile(state.Item(id).Icon, state.Item(id).Rarity, size),
            _ => new Art(c.Icon, size),
        });
    }

    /// <summary>The open points as small pictures, for an overview.</summary>
    public static IEnumerable<UIElement> Pictures(State state, Character c, Build b, double size) =>
        Checks.Compare(state, c, b) is not { } r ? [] : r.Differences.Where(d => d.Ok == false).Select(d => (UIElement)Picture(state, c, d, size).Tip($"{What(d)}: {L.T(d.Text)}  {Steps(d)}"));

    static UIElement Swap(State state, Build b, BetterGear x)
    {
        UIElement Side(OwnedGear g, string label) => Column(6, Hint(label), GearCard.Make(state, g, b, 182, small: true));
        var from = x.WornBy is { } w ? L.T($"on {L.T(state.Character(w).Name)}", $"bei {L.T(state.Character(w).Name)}") : L.T("free in your inventory", "frei im Inventar");
        var gain = x.OldScore > 0 ? $"+{(x.Score / x.OldScore - 1) * 100:0} %" : "+";
        return Card(Row(12, x.Instead is null ? null : Side(x.Instead, L.T("now", "jetzt")), Column(4, Symbol("\uE72A", 18, Theme.Good).At(HorizontalAlignment.Center), Big(gain, 14, Theme.Good).At(HorizontalAlignment.Center), x.Instead is null ? Hint(L.T("empty slot", "leerer Platz")) : x.Gear.Level < x.Instead.Level ? Hint(L.T("once levelled", "nach dem Leveln")) : null), Side(x.Gear, from)), 12, Theme.Panel);
    }
}
