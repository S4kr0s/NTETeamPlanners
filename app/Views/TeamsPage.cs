using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>The player's own teams.</summary>
public sealed class TeamsPage : Page
{
    public TeamsPage(State state, Shell shell) : base(L.T("My teams", "Meine Teams"))
    {
        var teams = (state.Account?.Teams ?? []).Where(t => t.CharacterIds.Count > 0).Concat(state.User.OwnTeams).ToList();
        Filters.Children.Add(Button(Row(8, Symbol("\uE710", 12), Say(L.T("New team", "Neues Team"), 13, weight: FontWeights.SemiBold)), () => shell.EditTeam(null), name: L.T("New team", "Neues Team")).At(HorizontalAlignment.Left));
        if (teams.Count == 0) { Scroll.Content = Empty("\uE716", L.T("No teams yet", "Noch keine Teams"), L.T("Put a team together from your characters, or save one from the recommended teams.", "Stell ein Team aus deinen Charakteren zusammen, oder speichere eins aus den empfohlenen Teams.")); return; }
        var tiles = Columns(520);
        Scroll.Content = tiles;
        foreach (var t in teams) tiles.Children.Add(Tile(state, shell, t));
    }

    static UIElement Tile(State state, Shell shell, OwnedTeam t)
    {
        var goal = state.User.TeamBuilds.GetValueOrDefault(t.Name) is { } id ? state.User.SavedTeams.FirstOrDefault(s => s.Id == id) : null;
        var members = Row(10, [.. t.CharacterIds.Select(m =>
        {
            var c = state.Character(m);
            var own = state.Owned(m);
            var arc = state.ArcOf(m);
            var open = state.LinkedBuild(m) is { } b ? Checks.Open(state, c, b) : (int?)null;
            return (UIElement)Slot(state, c, null, Column(4,
                Row(6, Big(own is null ? "–" : "Lv " + own.Level, 15), arc is null ? null : ItemTile(state.Arc(arc.Id).Icon, state.Arc(arc.Id).Rarity, 28)),
                open is null ? Hint(L.T("no build", "kein Build")) : Say(open == 0 ? L.T("✓ complete", "✓ fertig") : L.T($"{open} to do", $"{open} offen"), 12, open == 0 ? Theme.Good : Theme.Warn)), () => shell.OpenBuild(c));
        })]);
        UIElement? compare = null;
        if (goal is not null)
        {
            var missing = goal.Slots.Where(s => !s.Alternatives.Prepend(s.CharacterId).Any(a => t.CharacterIds.Any(x => state.SameCharacter(x, a)))).ToList();
            compare = Row(8, SourceMark.Of(goal.Source, 18), missing.Count == 0 ? Say(L.T("Matches ", "Entspricht ") + L.T(goal.Name), 12.5, Theme.Good) : Row(6, Hint(L.T("Missing for the goal", "Fehlt fürs Ziel")), Row(4, [.. missing.Select(s => new Art(state.Character(s.CharacterId).Icon, 30).Tip(L.T(state.Character(s.CharacterId).Name)))])));
        }
        var buttons = Row(4, Glyph("\uE71B", L.T("Link to a recommended team", "Mit empfohlenem Team verknüpfen"), () => shell.LinkTeam(t)), t.FromGame ? null : Glyph("\uE70F", L.T("Edit", "Bearbeiten"), () => shell.EditTeam(t)), t.FromGame ? null : Glyph("\uE74D", L.T("Delete", "Löschen"), () => shell.DeleteTeam(t)));
        return Card(Column(14, Split(Row(10, Title(t.Name, 16), t.FromGame ? Chip(L.T("In game", "Im Spiel"), Theme.Muted) : null), buttons), members, compare), 16, Theme.Panel, 18);
    }

    public static Button Slot(State state, Character c, string? role, UIElement? below, Action click)
    {
        var element = state.Catalog.Elements.GetValueOrDefault(c.ElementId);
        var picture = new Grid { Width = 104, Height = 104 };
        picture.Children.Add(new Border { CornerRadius = new(14), Background = RarityFill(c.Rarity) });
        picture.Children.Add(new Art(c.Icon, 100));
        if (element is not null) picture.Children.Add(new Art(element.Icon, 24).At(HorizontalAlignment.Left, VerticalAlignment.Top).Pad(5, 5));
        if (state.Account is not null && state.Owned(c.Id) is null) picture.Opacity = 0.4;
        var name = Say(L.T(c.Name), 13, weight: FontWeights.SemiBold);
        name.MaxWidth = 104;
        var b = Button(Column(5, picture, name.At(HorizontalAlignment.Center), role is null ? null : Hint(Roles.Name(state, role)).At(HorizontalAlignment.Center), (below as FrameworkElement)?.At(HorizontalAlignment.Center)), click, "Plain", L.T(c.Name));
        b.Padding = new(4);
        b.VerticalAlignment = VerticalAlignment.Top;
        SetCorner(b, new(16));
        return b;
    }
}

/// <summary>Recommended teams from the guides.</summary>
public sealed class TeamBuildsPage : Page
{
    static readonly HashSet<BuildSource> sources = [];
    static readonly HashSet<string> with = new(StringComparer.OrdinalIgnoreCase);
    static bool canBuild;
    readonly State state;
    readonly Shell shell;
    readonly Panel tiles = Columns(500);

    public TeamBuildsPage(State state, Shell shell) : base(L.T("Team ideas", "Team-Ideen"), L.T("recommended line-ups", "empfohlene Aufstellungen"))
    {
        this.state = state;
        this.shell = shell;
        Refresh();
    }

    bool Playable(TeamBuild t) => Playable(state, t);
    public static bool Playable(State state, TeamBuild t) => t.Slots.All(s => state.Owned(s.CharacterId) is not null || s.Alternatives.Any(a => state.Owned(a) is not null));

    void Refresh()
    {
        void Set(Action a) { a(); Refresh(); }
        Filters.Children.Clear();
        sources.IntersectWith(state.WebTeams.Select(t => t.Source));
        with.IntersectWith(state.WebTeams.SelectMany(t => t.Slots).Select(s => s.CharacterId));
        var faces = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in state.WebTeams.SelectMany(t => t.Slots).Select(s => s.CharacterId).Distinct(StringComparer.OrdinalIgnoreCase).Select(state.Character).OrderByDescending(c => state.Owned(c.Id) is not null).ThenByDescending(c => c.Rarity).ThenBy(c => L.T(c.Name)))
        {
            var on = with.Contains(c.Id);
            var b = Button(new Art(c.Icon, 46), () => Set(() => { if (!with.Remove(c.Id)) with.Add(c.Id); }), "Plain", L.T(c.Name)).Tip(L.T(c.Name));
            b.Padding = new(3);
            b.Background = on ? Theme.AccentSoft : System.Windows.Media.Brushes.Transparent;
            b.BorderBrush = on ? Theme.Accent : System.Windows.Media.Brushes.Transparent;
            if (state.Account is not null && state.Owned(c.Id) is null && !on) b.Opacity = 0.45;
            faces.Children.Add(b);
        }
        Filters.Children.Add(Sideways(faces.Pad(0, 0, 0, 8)));
        var pills = state.WebTeams.Select(t => t.Source).Distinct().Order().Select(s =>
        {
            var b = Toggle(SourceMark.Info(s).Name, sources.Contains(s), () => Set(() => { if (!sources.Remove(s)) sources.Add(s); }));
            b.Content = Row(6, SourceMark.Of(s, 17), Say(SourceMark.Info(s).Name, 12.5, sources.Contains(s) ? Theme.Text : Theme.Muted));
            return (UIElement)b;
        }).ToList();
        if (state.Account is not null) pills.Add(Toggle(L.T("I can play it", "Kann ich spielen"), canBuild, () => Set(() => canBuild = !canBuild)));
        Filters.Children.Add(Wrap(6, pills));

        var list = state.WebTeams.Where(t => (sources.Count == 0 || sources.Contains(t.Source)) && with.All(w => t.Slots.Any(s => State.Same(s.CharacterId, w) || s.Alternatives.Contains(w, StringComparer.OrdinalIgnoreCase))) && (!canBuild || Playable(t)))
            .OrderByDescending(Playable).ThenBy(t => Ranking.Value(t.Tier) ?? 99).ThenBy(t => t.Source).ToList();
        if (list.Count == 0) { Scroll.Content = Empty("\uE716", L.T("No teams here", "Hier sind keine Teams"), L.T("Change the filters, or press Update to fetch the latest teams.", "Ändere die Filter, oder hole mit Aktualisieren die neuesten Teams.")); return; }
        Scroll.Content = tiles;
        Fill(tiles, list.Select(t => (Func<UIElement>)(() => Tile(state, shell, t))), 8);
    }

    public static Border Tile(State state, Shell shell, TeamBuild t)
    {
        var saved = state.User.SavedTeams.Any(s => s.Id == t.Id);
        var save = Button(Row(7, Symbol(saved ? "\uE735" : "\uE734", 13), Say(saved ? L.T("Saved", "Gespeichert") : L.T("Save", "Speichern"), 13, saved ? null : Theme.OnAccent, FontWeights.SemiBold)), () => shell.SaveTeam(t), saved ? "Quiet" : "Primary", saved ? L.T("Saved, remove", "Gespeichert, entfernen") : L.T("Save team", "Team speichern"));
        var members = Row(8, [.. t.Slots.Select(s =>
        {
            var c = state.Character(s.CharacterId);
            var alternatives = s.Alternatives.Count == 0 ? null : Row(2, [.. s.Alternatives.Take(3).Select(a => new Art(state.Character(a).Icon, 28).Tip(L.T("Instead: ", "Stattdessen: ") + L.T(state.Character(a).Name)))]);
            return (UIElement)Slot(state, c, s.Role, alternatives, shell);
        })]);
        var head = Split(Column(5, Row(8, Title(L.T(t.Name) is { Length: > 0 } n ? n : L.T("Team", "Team"), 15), t.Tier is null ? null : Badge(t.Tier, Theme.AccentSoft, Theme.Accent, 13)), new ContentControl { Focusable = false, Content = BuildCard.Source(t.Source, t.Url), HorizontalAlignment = HorizontalAlignment.Left }), save.At(HorizontalAlignment.Right, VerticalAlignment.Top));
        return Card(Column(12, head, members), 16, Theme.Panel, 18);
    }

    static Button Slot(State state, Character c, string? role, UIElement? below, Shell shell) => TeamsPage.Slot(state, c, role, below, () => shell.ShowBuilds(c));
}
