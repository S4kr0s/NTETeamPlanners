using System.Windows;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>Saved builds, each as a small tile with how far the character is, then saved teams.</summary>
public sealed class SavedPage : Page
{
    public SavedPage(State state, Shell shell) : base(L.T("Saved", "Gespeichert"), L.T("your goals and what is missing", "deine Ziele und was noch fehlt"))
    {
        var u = state.User;
        if (u.SavedBuilds.Count + u.SavedTeams.Count == 0)
        {
            Scroll.Content = Empty("\uE734", L.T("Nothing saved yet", "Noch nichts gespeichert"), L.T("Save a build or a team you like. Here you then see what your character still needs for it.", "Speichere einen Build oder ein Team. Hier siehst du dann, was deinem Charakter dafür noch fehlt."),
                Button(L.T("Browse builds", "Builds ansehen"), () => shell.Go("builds"), "Primary"));
            return;
        }
        var body = new System.Windows.Controls.StackPanel();
        Scroll.Content = body;
        var goals = Columns(400, even: true);
        body.Children.Add(goals);
        foreach (var b in u.SavedBuilds.OrderBy(b => L.T(state.Character(b.CharacterId).Name)).ThenByDescending(b => state.LinkedBuild(b.CharacterId)?.Id == b.Id))
            goals.Children.Add(Goal(state, shell, b));
        if (u.SavedTeams.Count == 0) return;
        body.Children.Add(Title(L.T("Teams", "Teams"), 18).Pad(0, u.SavedBuilds.Count > 0 ? 24 : 0, 0, 12));
        var tiles = Columns(500);
        foreach (var t in u.SavedTeams) tiles.Children.Add(TeamBuildsPage.Tile(state, shell, t));
        body.Children.Add(tiles);
    }

    /// <summary>A build in short: how far it is and what is open, as pictures. A click opens the whole comparison.</summary>
    static System.Windows.Controls.Button Goal(State state, Shell shell, Build b)
    {
        const int most = 7;
        var c = state.Character(b.CharacterId);
        var used = state.LinkedBuild(c.Id)?.Id == b.Id;
        var result = Checks.Compare(state, c, b);
        var all = result?.Differences.Count(d => d.Ok is not null) ?? 0;
        var open = Checks.Open(state, c, b);
        var pictures = ComparePanel.Pictures(state, c, b, 34).ToList();
        var more = pictures.Count - most;
        var name = Hint(BuildCard.NameOf(b));
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.MaxWidth = 190;
        var head = Split(Row(12, new Art(c.Icon, 58), Column(4, Row(8, Big(L.T(c.Name), 18), used ? Chip(L.T("In use", "Aktiv"), Theme.Good, Theme.GoodSoft, size: 11) : null), Row(6, SourceMark.Of(b.Source, 16), name)).At(HorizontalAlignment.Left)),
            result is null ? new System.Windows.Controls.Border() : open == 0 ? Symbol("\uE73E", 22, Theme.Good).At(HorizontalAlignment.Right) : Column(0, Big(open.ToString(), 24, Theme.Warn).At(HorizontalAlignment.Center), Hint(L.T("to do", "offen"))).At(HorizontalAlignment.Right));
        var tile = Button(Column(12, head, all == 0 ? null : Bar((double)(all - open) / all, open == 0 ? Theme.Good : Theme.Accent),
            pictures.Count == 0 ? null : Row(6, [.. pictures.Take(more == 1 ? most + 1 : most), more > 1 ? Hint("+" + more) : null])), () => shell.OpenBuild(b), "Plain", $"{L.T(c.Name)}, {BuildCard.NameOf(b)}");
        tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        tile.VerticalContentAlignment = VerticalAlignment.Top;
        tile.Padding = new(16);
        tile.Background = Theme.Panel;
        tile.BorderBrush = Theme.Line;
        SetCorner(tile, new(16));
        return tile;
    }
}

/// <summary>One saved build against the character: what is open, better pieces, materials.</summary>
public sealed class GoalPage : Page
{
    public GoalPage(State state, Shell shell, Build b) : base(L.T(state.Character(b.CharacterId).Name), BuildCard.NameOf(b))
    {
        ShowBack(state, shell);
        Filters.Children.Add(BuildCard.Choice(state, shell, state.Character(b.CharacterId), b));
        var body = ComparePanel.Make(state, shell, b);
        body.MaxWidth = 1240;
        body.HorizontalAlignment = HorizontalAlignment.Stretch;
        Scroll.Content = body;
    }
}
