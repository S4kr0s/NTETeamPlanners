using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>Recommended builds from all sources, or only the saved ones.</summary>
public sealed class BuildsPage : Page
{
    static readonly HashSet<BuildSource> sources = [];
    static string? character, role, element;
    static bool ownedOnly;
    static readonly HashSet<string> tiers = [];
    readonly State state;
    readonly Shell shell;
    readonly Panel tiles = Columns(520, even: true);

    public BuildsPage(State state, Shell shell) : base(L.T("Builds", "Builds"), L.T("what the guides and the game recommend", "was Guides und das Spiel empfehlen"))
    {
        this.state = state;
        this.shell = shell;
        ShowBack(state, shell);
        Refresh();
    }

    /// <summary>Opens the page on one character.</summary>
    public static void Focus(string characterId) { character = characterId; role = null; element = null; sources.Clear(); tiers.Clear(); ownedOnly = false; }

    void Refresh()
    {
        void Set(Action a) { a(); Refresh(); }
        Filters.Children.Clear();
        sources.IntersectWith(state.Builds.Select(b => b.Source));
        if (role is not null && !state.Builds.Any(b => b.Roles.Contains(role))) role = null;
        if (element is not null && !state.Catalog.Elements.ContainsKey(element)) element = null;
        var withBuilds = state.Builds.Select(b => b.CharacterId).Distinct(StringComparer.OrdinalIgnoreCase).Select(state.Character)
            .Where(c => element is null || State.Same(c.ElementId, element)).OrderByDescending(c => state.Owned(c.Id) is not null).ThenByDescending(c => c.Rarity).ThenBy(c => L.T(c.Name)).ToList();
        var faces = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in withBuilds)
        {
            var on = State.Same(c.Id, character);
            var b = Button(new Art(c.Icon, 46), () => Set(() => character = on ? null : c.Id), "Plain", L.T(c.Name)).Tip(L.T(c.Name));
            b.Padding = new(3);
            b.Background = on ? Theme.AccentSoft : System.Windows.Media.Brushes.Transparent;
            b.BorderBrush = on ? Theme.Accent : System.Windows.Media.Brushes.Transparent;
            if (state.Account is not null && state.Owned(c.Id) is null && !on) b.Opacity = 0.45;
            faces.Children.Add(b);
        }
        Filters.Children.Add(Sideways(faces.Pad(0, 0, 0, 8)));

        var present = state.Builds.Select(b => b.Source).Distinct().Order().ToList();
        var roles = state.Builds.SelectMany(b => b.Roles).GroupBy(r => r).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Key).ToList();
        var ranks = state.Builds.Select(b => (Build: b, Rank: state.Rank(b))).ToList();
        var steps = ranks.Where(r => r.Rank is not null).Select(r => r.Rank!).DistinctBy(r => r.Step).OrderBy(r => r.Value).Select(r => r.Step).ToList();
        tiers.IntersectWith(steps);
        var pills = new List<UIElement>();
        if (steps.Count > 1)
        {
            pills.AddRange(steps.Select(s => (UIElement)Toggle(s, tiers.Contains(s), () => Set(() => { if (!tiers.Remove(s)) tiers.Add(s); })).Tip(s switch { "T0" => L.T("the best, also S", "die Besten, auch S"), "T1" => L.T("also A", "auch A"), "T2" => L.T("also B", "auch B"), "T3" => L.T("also C", "auch C"), "T4" => L.T("also D", "auch D"), _ => null })));
            pills.Add(new Border { Width = 10 });
        }
        foreach (var s in present)
        {
            var b = Toggle(SourceMark.Info(s).Name, sources.Contains(s), () => Set(() => { if (!sources.Remove(s)) sources.Add(s); }));
            b.Content = Row(6, SourceMark.Of(s, 17), Say(SourceMark.Info(s).Name, 12.5, sources.Contains(s) ? Theme.Text : Theme.Muted));
            pills.Add(b);
        }
        pills.Add(new Border { Width = 10 });
        pills.AddRange(roles.Select(r => Toggle(Roles.Name(state, r), role == r, () => Set(() => role = role == r ? null : r))));
        pills.Add(new Border { Width = 10 });
        pills.AddRange(state.Catalog.Elements.Values.Select(e => Toggle(L.T(e.Name), element == e.Id, () => Set(() => element = element == e.Id ? null : e.Id), e.Icon, tint: false)));
        if (state.Account is not null) pills.Add(Toggle(L.T("Only mine", "Nur meine"), ownedOnly, () => Set(() => ownedOnly = !ownedOnly)));
        Filters.Children.Add(Wrap(6, pills));

        var list = ranks.Where(r => tiers.Count == 0 || r.Rank is { } t && tiers.Contains(t.Step)).Select(r => (r.Build, At: r.Rank?.Value ?? 99)).Where(r => r.Build is var b && (character is null || State.Same(b.CharacterId, character)) && (sources.Count == 0 || sources.Contains(b.Source)) && (role is null || b.Roles.Contains(role))
                && (element is null || State.Same(state.Character(b.CharacterId).ElementId, element)) && (!ownedOnly || state.Owned(b.CharacterId) is not null))
            .OrderBy(r => r.At).ThenByDescending(r => state.Owned(r.Build.CharacterId) is not null).ThenByDescending(r => state.Character(r.Build.CharacterId).Rarity).ThenBy(r => L.T(state.Character(r.Build.CharacterId).Name))
            .ThenBy(r => r.Build.Source == BuildSource.Game).ThenBy(r => r.Build.Source).Select(r => r.Build).ToList();
        if (Scroll.Content is not null) Scroll.ScrollToTop();
        if (list.Count == 0) { Scroll.Content = Empty("\uE8FD", L.T("No builds here", "Hier sind keine Builds"), L.T("Change the filters, or press Update to fetch the latest builds from the guides.", "Ändere die Filter, oder hole mit Aktualisieren die neuesten Builds aus den Guides.")); return; }
        Scroll.Content = tiles;
        Fill(tiles, list.Select(b => (Func<UIElement>)(() => BuildCard.Make(state, shell, b))), 6);
    }
}
