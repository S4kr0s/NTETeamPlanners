using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>One row per character with all gifts it likes, most points first. The cheapest gift per number of points is lit.</summary>
public sealed class BondsPage : Page
{
    static bool all;
    readonly State state;
    readonly Shell shell;
    readonly StackPanel rows = new();

    public BondsPage(State state, Shell shell) : base(L.T("Bonds", "Bindungen"))
    {
        this.state = state;
        this.shell = shell;
        Scroll.Content = rows;
        Refresh();
    }

    void Refresh()
    {
        Filters.Children.Clear();
        Filters.Children.Add(Row(16,
            state.Account is null ? null : Choice([(false, L.T("Still open", "Noch offen")), (true, L.T("All", "Alle"))], all, v => { all = v; Refresh(); }),
            Row(7, new Border { Width = 16, Height = 16, CornerRadius = new(5), BorderBrush = Theme.Good, BorderThickness = new(2), Background = Theme.GoodSoft }, Hint(L.T("cheapest for these points, no purchase limit", "günstigstes für diese Punkte, unbegrenzt kaufbar")))));
        var list = state.Catalog.Characters.Values.Where(c => c.Released && c.MaxBond > 0).Select(c => (C: c, Own: state.Owned(c.Id)))
            .Where(x => all || state.Account is null || x.Own is not null && !(x.Own.Bond >= x.C.MaxBond))
            .OrderByDescending(x => x.Own is not null).ThenBy(x => x.Own?.Bond >= x.C.MaxBond).ThenByDescending(x => x.Own?.Bond).ThenBy(x => L.T(x.C.Name)).ToList();
        if (state.Catalog.Gifts.Count == 0) { rows.Children.Clear(); rows.Children.Add(Empty("\uE896", L.T("The game data is not here yet", "Die Spieldaten sind noch nicht da"), L.T("Press Update with an internet connection.", "Drücke mit Internetverbindung auf Aktualisieren."))); return; }
        if (list.Count == 0) { rows.Children.Clear(); rows.Children.Add(Empty("\uEB52", L.T("All bonds are at their maximum", "Alle Bindungen sind auf Maximum"), "")); return; }
        Fill(rows, list.Select(x => (Func<UIElement>)(() => Line(x.C, x.Own))), 8);
    }

    sealed record Option(Gift Gift, int Points, Offer? Offer, bool Liked);

    /// <summary>What can always be bought for the common currency comes first, then limited goods, then other currencies.</summary>
    Offer? Best(Gift g) => Now(g).OrderBy(o => !IsFons(o)).ThenBy(o => o.Limit is not null || o.Until is not null).ThenBy(o => o.Price).FirstOrDefault();

    static IEnumerable<Offer> Now(Gift g) => g.Offers.Where(o => o.Until is not { } u || u.ToUniversalTime() > DateTime.UtcNow);

    // The currency most gifts are sold for, whatever the game calls it.
    string? main;
    bool IsFons(Offer o) => State.Same(o.CurrencyId, main ??= state.Catalog.Gifts.SelectMany(g => g.Offers).GroupBy(x => x.CurrencyId, StringComparer.OrdinalIgnoreCase).MaxBy(x => x.Count())?.Key ?? "");

    UIElement Line(Character c, OwnedCharacter? own)
    {
        var gifts = state.Catalog.Gifts.Select(g => new Option(g, g.PointsFor(c.Id), Best(g), g.Liked.ContainsKey(c.Id) || g.OnlyFor is not null)).Where(x => x.Points > 0).ToList();
        var groups = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var points in gifts.Where(x => x.Liked).Select(x => x.Points).Distinct().OrderDescending())
        {
            var here = gifts.Where(x => x.Points == points).ToList();
            var cheapest = here.Where(x => x.Offer is { Limit: null, Until: null } o && IsFons(o)).Select(x => x.Offer!.Price).DefaultIfEmpty(-1).Min();
            // A gift everybody takes only matters where it costs less than what the character likes.
            var liked = here.Where(x => x.Liked && x.Offer is { Limit: null, Until: null } o && IsFons(o)).Select(x => x.Offer!.Price).DefaultIfEmpty(double.MaxValue).Min();
            var show = here.Where(x => x.Liked || x.Offer is { } o && IsFons(o) && o.Price < liked && (liked < double.MaxValue || o.Price == cheapest || o.Limit is not null))
                .OrderBy(x => x.Offer is null).ThenBy(x => x.Offer is { } o && !IsFons(o)).ThenBy(x => x.Offer is { Limit: not null } or { Until: not null }).ThenBy(x => x.Offer?.Price).Take(12);
            groups.Children.Add(Row(8, [Big(points.ToString(), 16, Theme.Muted).Wide(40), .. show.Select(x => Tile(x, x.Offer is { Limit: null, Until: null } o && IsFons(o) && o.Price == cheapest))]).Pad(0, 5, 18, 5));
        }
        var full = own?.Bond >= c.MaxBond;
        var bond = own is null ? Hint(state.Account is null ? "" : L.T("not owned", "fehlt")) : (UIElement)Row(5, Symbol(full ? "\uEB52" : "\uEB51", 12, full ? Theme.Good : Theme.Accent), Big(own.Bond is { } b ? $"{b} / {c.MaxBond}" : $"? / {c.MaxBond}", 14, full ? Theme.Good : null));
        var who = Row(10, new Art(c.Icon, 58), Column(3, Title(L.T(c.Name), 14), bond).At(HorizontalAlignment.Left));
        var button = Button(who, () => shell.OpenCharacter(c.Id), "Plain", L.T(c.Name));
        button.Width = 190;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Padding = new(4);
        var d = new DockPanel();
        d.Children.Add(button);
        d.Children.Add(groups);
        var card = Card(d, 8, Theme.Panel);
        card.Margin = new(0, 0, 0, 8);
        if (own is null && state.Account is not null) card.Opacity = 0.6;
        return card;
    }

    /// <summary>Some special currencies have no picture in the game's data.</summary>
    UIElement Coin(Offer o, double size) => state.Item(o.CurrencyId).Icon is { } icon ? new Art(icon, size) : Symbol("\uE8EC", size - 3, Theme.Muted);

    UIElement Tile(Option x, bool cheapest)
    {
        var item = state.Item(x.Gift.ItemId);
        var have = state.Have(item.Id);
        var price = x.Offer is { } o
            ? Row(3, IsFons(o) ? null : Coin(o, 14), Big(L.Short((long)Math.Ceiling(o.Price)), 12.5, cheapest ? Theme.Good : null), o.Limit is { } n ? Hint(L.T($"max {n}", $"max. {n}")) : null)
            : Row(0, Symbol("\uE734", 11, Theme.Faint));
        var tile = Layers(new Border { CornerRadius = new(10), BorderThickness = new(2), BorderBrush = cheapest ? Theme.Good : System.Windows.Media.Brushes.Transparent, Padding = new(1), Child = ItemTile(item.Icon, item.Rarity, 48) },
            have > 0 ? Badge(L.Short(have), size: 10).At(HorizontalAlignment.Right, VerticalAlignment.Top) : null);
        var tip = Column(6, Tips.Item(item, have), Column(3, [.. Now(x.Gift).OrderBy(q => !IsFons(q)).Take(8).Select(q => (UIElement)Row(6, Coin(q, 16), Big(L.N((long)Math.Ceiling(q.Price)), 13), Hint((IsFons(q) ? "" : L.T(state.Item(q.CurrencyId).Name) + ", ") + L.T(q.Shop) + (q.Limit is { } m ? L.T($", at most {m}", $", höchstens {m}") : "") + (q.Until is { } u ? L.T(", until ", ", bis ") + u.ToLocalTime().ToString("d", L.Culture) : ""))))]));
        return Column(3, tile, price.At(HorizontalAlignment.Center)).Tip(tip).Name(L.T(item.Name));
    }
}
