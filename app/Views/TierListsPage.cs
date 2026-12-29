using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>The tier lists of the guides, each with its own scale and in its own order. Nothing is averaged.</summary>
public sealed class TierListsPage : Page
{
    static readonly HashSet<BuildSource> sources = [];
    static TierListKind kind = TierListKind.Characters;
    static string? element;
    static bool ownedOnly;
    readonly State state;
    readonly Shell shell;
    readonly StackPanel lists = new();

    public TierListsPage(State state, Shell shell) : base(L.T("Tier lists", "Tier-Listen"), L.T("each site in its own scale", "jede Seite mit ihrer eigenen Skala"))
    {
        this.state = state;
        this.shell = shell;
        Refresh();
    }

    public static void Open(TierListKind k) => kind = k;

    static string KindName(TierListKind k) => k switch
    {
        TierListKind.Characters => L.T("Characters", "Charaktere"), TierListKind.Arcs => L.T("Arcs", "Arkus"), TierListKind.Sets => L.T("Cartridges", "Kassetten"), _ => "Teams",
    };

    void Refresh()
    {
        void Set(Action a) { a(); Refresh(); }
        var all = state.Web.TierLists;
        var kinds = all.Select(l => l.Kind).Distinct().Order().ToList();
        if (kinds.Count > 0 && !kinds.Contains(kind)) kind = kinds[0];
        var present = all.Where(l => l.Kind == kind).Select(l => l.Source).Distinct().Order().ToList();
        sources.IntersectWith(present);
        Filters.Children.Clear();
        var pills = new List<UIElement>();
        if (kinds.Count > 1) pills.Add(Choice(kinds.Select(k => (k, KindName(k))), kind, k => Set(() => kind = k)));
        foreach (var s in present)
        {
            var b = Toggle(SourceMark.Info(s).Name, sources.Contains(s), () => Set(() => { if (!sources.Remove(s)) sources.Add(s); }));
            b.Content = Row(6, SourceMark.Of(s, 17), Say(SourceMark.Info(s).Name, 12.5, sources.Contains(s) ? Theme.Text : Theme.Muted));
            pills.Add(b);
        }
        if (kind == TierListKind.Characters && all.Count > 0)
        {
            pills.AddRange(state.Catalog.Elements.Values.Where(e => state.Catalog.Characters.Values.Any(c => State.Same(c.ElementId, e.Id)))
                .Select(e => Toggle(L.T(e.Name), element == e.Id, () => Set(() => element = element == e.Id ? null : e.Id), e.Icon, tint: false)));
        }
        if (state.Account is not null && all.Count > 0) pills.Add(Toggle(L.T("Only mine", "Nur meine"), ownedOnly, () => Set(() => ownedOnly = !ownedOnly)));
        foreach (var p in pills) ((FrameworkElement)p).VerticalAlignment = VerticalAlignment.Center;
        Filters.Children.Add(Wrap(6, pills));

        var show = all.Where(l => l.Kind == kind && (sources.Count == 0 || sources.Contains(l.Source))).OrderBy(l => l.Source).ToList();
        if (show.Count == 0) { Scroll.Content = Empty("\uE8CB", L.T("No tier lists yet", "Noch keine Tier-Listen"), L.T("Press Update to fetch them from the guides.", "Hole sie mit Aktualisieren aus den Guides.")); return; }
        Scroll.Content = lists;
        Fill(lists, show.Select(l => (Func<UIElement>)(() => List(l))), 3);
    }

    bool Fits(TierEntry e) => (!ownedOnly || Owns(e.Id)) && (kind != TierListKind.Characters || element is null || State.Same(state.Character(e.Id).ElementId, element));

    bool Owns(string id) => kind switch
    {
        TierListKind.Characters => state.Owned(id) is not null,
        TierListKind.Arcs => state.Account?.Arcs.Any(a => State.Same(a.Id, id)) == true,
        TierListKind.Teams => state.WebTeams.FirstOrDefault(t => t.Id == id) is { } team && TeamBuildsPage.Playable(state, team),
        TierListKind.Sets => state.Account?.Gear.Any(g => State.Same(state.Gear(g.Id).SetId, id)) == true,
        _ => true,
    };

    UIElement List(TierList list)
    {
        // Sites that sort by role get one column per role, as on their page.
        var roles = list.Tiers.SelectMany(t => t.Entries).Select(e => e.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roles.Count is < 2 or > 5) roles = [];
        var g = new Grid();
        g.ColumnDefinitions.Add(new() { Width = new(64) });
        for (var i = 0; i < Math.Max(1, roles.Count); i++) g.ColumnDefinitions.Add(new());
        void Put(UIElement e, int row, int column) { Grid.SetRow(e, row); Grid.SetColumn(e, column); g.Children.Add(e); }
        g.RowDefinitions.Add(new() { Height = GridLength.Auto });
        for (var i = 0; i < roles.Count; i++) Put(Hint(Roles.Name(state, roles[i])).Pad(14, 0, 0, 6), 0, i + 1);
        for (var r = 0; r < list.Tiers.Count; r++)
        {
            var tier = list.Tiers[r];
            g.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var color = Step(r, list.Tiers.Count);
            Put(new Border { CornerRadius = new(10), Background = Theme.Solid(color, 0.18), MinHeight = 60, Margin = new(0, 0, 0, 6), Child = Big(tier.Label, tier.Label.Length > 3 ? 14 : 22, Theme.Solid(color)).At(HorizontalAlignment.Center) }, r + 1, 0);
            for (var i = 0; i < Math.Max(1, roles.Count); i++)
            {
                var faces = Wrap(4, tier.Entries.Where(Fits).Where(e => roles.Count == 0 || State.Same(e.Role ?? roles[0], roles[i])).Select(Face));
                faces.VerticalAlignment = VerticalAlignment.Center;
                Put(new Border { Background = Theme.Card, CornerRadius = new(10), Margin = new(6, 0, 0, 6), Padding = new(8, 5, 8, 5), Child = faces }, r + 1, i + 1);
            }
        }
        var title = list.Title + (string.IsNullOrEmpty(list.Mode) || list.Title.Contains(list.Mode, StringComparison.OrdinalIgnoreCase) ? "" : ": " + list.Mode);
        var head = Row(12, new ContentControl { Focusable = false, Content = BuildCard.Source(list.Source, list.Url) }, Title(title, 15), list.UpdatedAt is { } at ? Hint(at.ToString("d", L.Culture)).Tip(L.T("Last change on the site", "Letzte Änderung auf der Seite")) : null);
        var card = Card(Column(12, head, g), 16, Theme.Panel, 18);
        card.Margin = new(0, 0, 0, 14);
        return card;
    }

    UIElement Face(TierEntry e)
    {
        if (kind == TierListKind.Teams) return Team(e);
        const double size = 56;
        var (icon, name, tile) = kind switch
        {
            TierListKind.Characters => (state.Character(e.Id).Icon, L.T(state.Character(e.Id).Name), false),
            TierListKind.Arcs => (state.Arc(e.Id).Icon, L.T(state.Arc(e.Id).Name), true),
            TierListKind.Sets => (state.Catalog.Sets.GetValueOrDefault(e.Id)?.Icon, L.T(state.Catalog.Sets.GetValueOrDefault(e.Id)?.Name) is { Length: > 0 } n ? n : e.Id, false),
            _ => (null, e.Id, false),
        };
        FrameworkElement picture = tile ? ItemTile(icon, state.Arc(e.Id).Rarity, size) : new Art(icon, size);
        if (state.Account is not null && !Owns(e.Id)) picture.Opacity = 0.4;
        var face = Layers(picture, e.Note is null ? null : Badge(e.Note, size: 10).At(HorizontalAlignment.Right, VerticalAlignment.Bottom));
        var tip = name + (e.Role is null ? "" : $", {Roles.Name(state, e.Role)}") + (e.Note is null ? "" : $", {e.Note}");
        if (kind != TierListKind.Characters) return face.Tip(kind == TierListKind.Arcs ? Tips.Arc(state.Arc(e.Id), 1) : tip).Name(tip);
        var b = Button(face, () => shell.OpenCharacter(state.Played(state.Character(e.Id)).Id), "Plain", tip).Tip(tip);
        b.Padding = new(2);
        return b;
    }

    /// <summary>The faces of a team; its tooltip is the whole team with roles.</summary>
    UIElement Team(TierEntry e)
    {
        var team = state.WebTeams.FirstOrDefault(t => t.Id == e.Id);
        if (team is null) return Hint(e.Id);
        var name = L.T(team.Name);
        var b = Button(Column(3, Row(2, [.. team.Slots.Select(s =>
        {
            var a = new Art(state.Character(s.CharacterId).Icon, 44);
            if (state.Account is not null && state.Owned(s.CharacterId) is null) a.Opacity = 0.4;
            return (UIElement)a;
        })]), name.Length == 0 ? null : Hint(name)), () => shell.OpenSheet(name.Length == 0 ? "Team" : name, TeamBuildsPage.Tile(state, shell, team), 620), "Plain", name);
        b.Padding = new(6, 4, 6, 4);
        return b;
    }

    /// <summary>Warm for the best, cool for the last, over however many steps the site uses.</summary>
    static System.Windows.Media.Color Step(int at, int of)
    {
        string[] scale = ["#FF7A8A", "#FFB95E", "#F5DF6A", "#6FDDA5", "#6EC6FF", "#A8A3B8"];
        return Theme.Hex(scale[of <= scale.Length ? at : at * (scale.Length - 1) / (of - 1)]);
    }

    /// <summary>Where the sites place a character, best place per site; for the head of the character page.</summary>
    public static UIElement? Places(State state, Character c, Shell shell)
    {
        var places = state.Web.TierLists.Where(l => l.Kind == TierListKind.Characters)
            .SelectMany(l => l.Tiers.Select((t, i) => (List: l, t.Label, At: i, Entry: t.Entries.FirstOrDefault(e => state.SameCharacter(e.Id, c.Id)))).Where(x => x.Entry is not null))
            .GroupBy(x => x.List.Source).OrderBy(g => g.Key).ToList();
        if (places.Count == 0) return null;
        return Row(6, [.. places.Select(p =>
        {
            var best = p.MinBy(x => x.At / (double)Math.Max(1, x.List.Tiers.Count));
            var lines = p.Select(x => $"{x.Label}   {(string.IsNullOrEmpty(x.List.Mode) ? x.List.Title : x.List.Mode)}{(x.Entry!.Role is { } r ? ", " + Roles.Name(state, r) : "")}{(x.Entry.Note is { } n ? ", " + n : "")}");
            var b = Button(Row(5, SourceMark.Of(p.Key, 16), Big(best.Label, 13, Theme.Solid(Step(best.At, best.List.Tiers.Count)))), () => { sources.Clear(); sources.Add(p.Key); kind = TierListKind.Characters; element = null; ownedOnly = false; shell.Go("tiers"); }, "Plain", $"{SourceMark.Info(p.Key).Name} {best.Label}")
                .Tip(SourceMark.Info(p.Key).Name + "\n" + string.Join("\n", lines));
            b.Padding = new(4, 2, 4, 2);
            return (UIElement)b;
        })]);
    }
}
