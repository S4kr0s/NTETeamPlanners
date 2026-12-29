using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>One recommendation. The same design for every source, with credit and link in the head.</summary>
public static class BuildCard
{
    public static Border Make(State state, Shell shell, Build b)
    {
        var c = state.Character(b.CharacterId);
        var saved = state.IsSaved(b);
        var linked = state.LinkedBuild(b.CharacterId)?.Id == b.Id;
        var save = Button(Row(7, Symbol(saved ? "\uE735" : "\uE734", 13), Say(linked ? L.T("In use", "Aktiv") : saved ? L.T("Use", "Nutzen") : L.T("Save", "Speichern"), 13, saved ? null : Theme.OnAccent, FontWeights.SemiBold)), () => { if (linked) shell.OpenBuild(c); else shell.SaveBuild(b); }, saved ? "Quiet" : "Primary", linked ? L.T("In use, open", "Aktiv, öffnen") : saved ? L.T("Use build", "Build nutzen") : L.T("Save build", "Build speichern"));
        // Without a scan there is no comparison, so removing has to be possible here.
        var forget = saved && state.Account is null ? Button(L.T("Remove", "Entfernen"), () => shell.ForgetBuild(b), "Plain") : null;
        if (linked) save.Background = Theme.GoodSoft;
        var name = L.T(b.Name);
        var head = Split(
            Row(12, new Art(c.Icon, 60), Column(4, Row(8, Big(L.T(c.Name), 19), state.Rank(b) is not { } rank ? null : Badge(rank.Label, Theme.AccentSoft, Theme.Accent, 13).Tip(rank.Averaged ? L.T("average of the guides", "Durchschnitt der Guides") : L.T($"tier on {SourceMark.Info(b.Source).Name}", $"Tier bei {SourceMark.Info(b.Source).Name}"))), name.Length == 0 ? null : Say(name, 12.5, Theme.Muted), Row(6, [Source(b.Source, b.Url), b.UpdatedAt is { } at ? Hint(at.ToString("d", L.Culture)).Tip(L.T("Last change on the site", "Letzte Änderung auf der Seite")) : null, .. b.Roles.Take(2).Select(r => Chip(Roles.Name(state, r), Theme.Muted))]))),
            Row(6, forget, save).At(HorizontalAlignment.Right, VerticalAlignment.Top));
        return Card(Column(14, head, Body(state, b, true)), 16, Theme.Panel, 18);
    }

    /// <summary>
    /// The saved builds of a character and the way to add another. On the character's page the one in use is marked and a click changes it;
    /// on the page of a goal the one shown is marked and a click shows another.
    /// </summary>
    public static UIElement Choice(State state, Shell shell, Character c, Build? shown = null)
    {
        var used = state.LinkedBuild(c.Id)?.Id;
        var items = state.SavedBuilds(c.Id).Select(b =>
        {
            var on = b.Id == (shown?.Id ?? used);
            var open = Checks.Open(state, c, b);
            var name = NameOf(b);
            var words = Say(shown is not null ? name : on ? open == 0 ? L.T("Build complete", "Build fertig") : L.T($"{open} to do", $"{open} offen") : open.ToString(), 13, on ? Theme.Text : Theme.Muted, on ? FontWeights.SemiBold : FontWeights.Normal);
            words.MaxWidth = 220;
            words.TextTrimming = TextTrimming.CharacterEllipsis;
            var chip = Button(Row(8, SourceMark.Of(b.Source, 18), words, shown is null ? null : Say(open == 0 ? "✓" : open.ToString(), 12, open == 0 ? Theme.Good : Theme.Warn)),
                () => { if (shown is not null || on) shell.OpenBuild(b); else shell.SaveBuild(b); }, name: name).Tip($"{SourceMark.Info(b.Source).Name}: {name}" + (on || shown is not null ? "" : L.T("\nClick to use this build", "\nKlicken, um diesen Build zu nutzen")));
            chip.Background = !on ? Brushes.Transparent : shown is not null ? Theme.AccentSoft : open == 0 ? Theme.GoodSoft : Theme.WarnSoft;
            chip.BorderBrush = on && shown is not null ? Theme.Accent : Theme.Line;
            return (UIElement)chip;
        }).ToList();
        var add = items.Count == 0 ? L.T("Choose a build", "Build wählen") : L.T("Add a build", "Build hinzufügen");
        items.Add(Button(Row(8, Symbol("\uE710", 12), shown is not null || items.Count == 0 ? Say(add, 13, weight: FontWeights.SemiBold) : null), () => shell.ShowBuilds(c), name: add).Tip(add));
        return shown is not null ? Wrap(6, items) : Row(6, [.. items]);
    }

    public static string NameOf(Build b) => L.T(b.Name) is { Length: > 0 } n ? n : SourceMark.Info(b.Source).Name;

    public static UIElement Source(BuildSource s, string? url)
    {
        var (name, _, _) = SourceMark.Info(s);
        var text = Row(6, SourceMark.Of(s, 17), Say(name, 12, Theme.Muted, FontWeights.Medium), url is null ? null : Symbol("\uE8A7", 10, Theme.Muted));
        if (url is null) return text;
        var b = Button(text, () => Links.Open(url), "Plain", L.T($"Open on {name}", $"Auf {name} öffnen")).Tip(L.T($"Open on {name}", $"Auf {name} öffnen"));
        b.Padding = new(4, 2, 6, 2);
        b.Margin = new(-4, 0, 0, 0);
        return b;
    }

    /// <summary>Everything a build says. Dense puts the pictures side by side and the goals without words, for a page full of cards.</summary>
    public static UIElement Body(State state, Build b, bool dense = false)
    {
        var tile = dense ? 44 : 60;
        var halves = new List<FrameworkElement>();
        var rows = new StackPanel();
        void Line(string title, UIElement content)
        {
            var d = new DockPanel { Margin = new(0, rows.Children.Count == 0 ? 0 : 12, 0, 0) };
            var t = Say(title, 12, Theme.Muted, FontWeights.SemiBold);
            t.Width = 92;
            t.VerticalAlignment = VerticalAlignment.Top;
            t.Margin = new(0, 5, 8, 0);
            d.Children.Add(t);
            d.Children.Add(content);
            rows.Children.Add(d);
        }
        // Two short parts share a line, each below its title.
        void Half(string title, UIElement content)
        {
            if (!dense) { Line(title, content); return; }
            halves.Add(Column(6, Say(title, 12, Theme.Muted, FontWeights.SemiBold), content));
        }
        void Together()
        {
            if (halves.Count == 0) return;
            var g = new Grid { Margin = new(0, rows.Children.Count == 0 ? 0 : 12, 0, 0) };
            g.ColumnDefinitions.Add(new() { Width = new(1.25, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new());
            for (var i = 0; i < halves.Count; i++) { Grid.SetColumn(halves[i], i); halves[i].VerticalAlignment = VerticalAlignment.Top; g.Children.Add(halves[i]); }
            halves.Clear();
            rows.Children.Add(g);
        }
        if (b.Arcs.Count > 0) Half(L.T("Arc", "Arkus"), Ranked(b.Arcs.Take(5).Select(p =>
        {
            var a = state.Arc(p.Id);
            var own = state.Account?.Arcs.Any(x => State.Same(x.Id, p.Id));
            return (ItemTile(a.Icon, a.Rarity, tile, dim: false), own, (object?)Tips.Arc(a, 1), L.T(a.Name), p.Note);
        }), dense));
        if (b.Sets.Count > 0) Half(L.T("Cartridge", "Kassette"), Ranked(b.Sets.Take(4).Select(p =>
        {
            var s = state.Catalog.Sets.GetValueOrDefault(p.Id);
            var own = state.Account?.Gear.Any(x => State.Same(state.Gear(x.Id).SetId, p.Id));
            return (new Grid { Width = tile, Height = tile, Children = { new Art(s?.Icon, tile - 2) } }, own, s is null ? null : (object?)Tips.Set(s), L.T(s?.Name) is { Length: > 0 } n ? n : p.Id, p.Note);
        }), dense));
        Together();
        if (b.MainStats.Count > 0) Line(L.T("Main stats", "Hauptwerte"), Chain([.. b.MainStats.Select(x => (IReadOnlyList<string>)[x])], state, false));
        if (b.SubStats.Count > 0) Line(L.T("Sub stats", "Nebenwerte"), Chain([.. b.SubStats], state, true));
        if (b.StatGoals.Count > 0) Line(L.T("Goals", "Zielwerte"), Wrap(6, b.StatGoals.Select(g => (UIElement)Chip((dense && state.Stat(g.StatId).Icon is not null ? "" : L.T(state.Stat(g.StatId).Name) + " ") + Format.Stat(state.Stat(g.StatId), g.Value), Theme.Text, icon: state.Stat(g.StatId).Icon).Tip(L.T(state.Stat(g.StatId).Name)))));
        if (b.SkillPriority.Count > 0) Half(L.T("Abilities", "Fähigkeiten"), SkillOrder(state, b));
        if (b.Layout.Count > 0 && state.Character(b.CharacterId).Grid.Length > 0)
            Half(L.T("Console", "Konsole"), new ConsoleGrid(state.Character(b.CharacterId).Grid, b.Layout.Select(m => ((IReadOnlyList<Cell>)m.Cells, Theme.RarityColor(state.Gear(m.GearId).Rarity), (string?)null)), dense ? 14 : 24).At(HorizontalAlignment.Left));
        if (b.Awakenings.Count > 0) Half(L.T("Awakening", "Erwachen"), Row(8, [.. b.Awakenings.Take(6).Select(n =>
        {
            var a = state.Character(b.CharacterId).Awakenings.FirstOrDefault(x => x.Order == n);
            var have = state.Owned(b.CharacterId)?.Awakening >= n;
            return (UIElement)new Border { Width = 40, Height = 40, CornerRadius = new(20), Background = Theme.Raised, BorderThickness = new(1.5), BorderBrush = have ? Theme.Good : Theme.LineStrong, Child = new Art(a?.Icon, 28, Theme.Text) }.Tip(a is null ? null : Tips.Awakening(a));
        })]));
        Together();
        return rows;
    }

    static UIElement SkillOrder(State state, Build b) => Row(6, [.. b.SkillPriority.Take(6).SelectMany((id, i) =>
    {
        var s = state.Character(b.CharacterId).Skills.FirstOrDefault(x => State.Same(x.Id, id));
        var goal = b.SkillLevels.GetValueOrDefault(id);
        UIElement icon = Row(4, new Border { Width = 38, Height = 38, CornerRadius = new(19), Background = Theme.Raised, Child = new Art(s?.Icon, 26, Theme.Text) }.Tip(s is null ? id : Tips.Skill(s, goal)), goal > 0 ? Big(goal.ToString(), 13) : null);
        return i == 0 ? new[] { icon } : [Symbol("\uE76C", 9, Theme.Faint), icon];
    })]);

    /// <summary>Best choice first and largest in weight; a green tick marks what the player owns.</summary>
    static UIElement Ranked(IEnumerable<(Grid Tile, bool? Own, object? Tip, string Name, string? Note)> picks, bool dense) => Row(dense ? 8 : 10, [.. picks.Select((p, i) =>
    {
        var g = p.Tile;
        if (p.Own == false) g.Opacity = 0.5;
        var box = Layers(g, p.Own == true ? new Border { Width = 18, Height = 18, CornerRadius = new(9), Background = Theme.Good, Child = Symbol("\uE73E", 10, Theme.OnAccent).At(HorizontalAlignment.Center) }.At(HorizontalAlignment.Right, VerticalAlignment.Top).Pad(0, -4, -4) : null);
        return (UIElement)Column(4, box, Note(i + 1, p.Note, dense)).Tip(p.Tip).Name(p.Name);
    })]);

    static UIElement Note(int place, string? note, bool dense)
    {
        // These few words are our own, see Pick.Note. First place says "best" already.
        note = note switch { "best" => null, "budget" => L.T("budget", "günstig"), "free to play" => L.T("free", "gratis"), "battle pass" => "Battle Pass", _ => note };
        var t = Say(note is null ? place.ToString() : $"{place} · {note}", dense ? 10.5 : 11.5, Theme.Muted);
        t.MaxWidth = dense ? 56 : 84;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t.At(HorizontalAlignment.Center).Tip(note);
    }

    static UIElement Chain(IReadOnlyList<IReadOnlyList<string>> order, State state, bool arrows)
    {
        var w = new WrapPanel { Margin = new(0, 0, 0, -6) };
        for (var i = 0; i < order.Count; i++)
        {
            if (i > 0 && arrows) w.Children.Add(Symbol("\uE76C", 9, Theme.Faint).Pad(0, 0, 6, 6));
            var chips = order[i].Select(id => state.Stat(id)).Select(s => (UIElement)Chip(L.T(s.Name), i == 0 ? Theme.Text : Theme.Muted, icon: s.Icon)).ToArray();
            w.Children.Add(Row(3, chips).Pad(0, 0, 6, 6));
        }
        return w;
    }
}

public static class Roles
{
    /// <summary>Known role words in both languages; anything else is shown as the source writes it.</summary>
    public static string Name(State state, string role) => string.Join(" / ", role.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(r => One(state, r)));

    static string One(State state, string role) => role.ToLowerInvariant() switch
    {
        "main dps" => "Main DPS", "sub dps" => "Sub DPS", "dps" => "DPS",
        "support" => "Support", "buffer" => "Buffer", "debuffer" => "Debuffer",
        "healer" => L.T("Healer", "Heiler"), "shielder" => L.T("Shielder", "Schild"), "tank" => "Tank", "break" => L.T("Break", "Bruch"),
        _ => state.Catalog.Characters.Values.SelectMany(c => c.Tags).FirstOrDefault(t => State.Same(t.Name.En, role)) is { } tag ? L.T(tag.Name) : role.Length == 0 ? role : char.ToUpper(role[0]) + role[1..],
    };
}

public static class Links
{
    public static void Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
