using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

public sealed class InventoryPage : Page
{
    static string tab = "items";
    static string search = "";
    static string? set;
    readonly State state;
    readonly StackPanel body = new();

    public InventoryPage(State state) : base(L.T("Inventory", "Inventar"))
    {
        this.state = state;
        Scroll.Content = body;
        var box = new TextBox { Tag = L.T("Search", "Suchen"), Text = search, Width = 220 }.Name(L.T("Search", "Suchen"));
        var pause = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        pause.Tick += (_, _) => { pause.Stop(); Refresh(); };
        box.TextChanged += (_, _) => { search = box.Text; pause.Stop(); pause.Start(); };
        Scroll.ScrollChanged += (_, _) => { if (Scroll.VerticalOffset > Scroll.ScrollableHeight - 900) More(); };
        var bar = new ContentControl { Focusable = false };
        void Bar() => bar.Content = Choice([("items", L.T("Materials", "Materialien")), ("cartridges", L.T("Cartridges", "Kassetten")), ("modules", L.T("Modules", "Module")), ("arcs", L.T("Arcs", "Arkus"))], tab, v => { tab = v; set = null; Bar(); Refresh(); });
        Bar();
        bar.VerticalAlignment = box.VerticalAlignment = VerticalAlignment.Center;
        Filters.Children.Add(Row(14, bar, box));
        Refresh();
    }

    bool Match(Text t) => search.Trim().Length == 0 || L.T(t).Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase);

    void Refresh()
    {
        body.Children.Clear();
        rest = null;
        if (state.Account is not { } account) { body.Children.Add(Empty("\uE7B8", L.T("Nothing scanned yet", "Noch nichts gescannt"), L.T("Scan your account once, then everything you own is listed here, sorted by what it is for.", "Scanne einmal deinen Account, dann steht hier alles, was du besitzt, sortiert nach Zweck."))); return; }
        if (tab == "items") Items(account);
        else if (tab == "arcs") Arcs(account);
        else Gear(account, tab == "cartridges" ? GearKind.Cartridge : GearKind.Module);
    }

    public static string CategoryName(ItemCategory c) => c switch
    {
        ItemCategory.Currency => L.T("Currencies", "Währungen"),
        ItemCategory.CharacterExp => L.T("Character experience", "Charakter-Erfahrung"),
        ItemCategory.ArcExp => L.T("Arc experience", "Arkus-Erfahrung"),
        ItemCategory.GearExp => L.T("Console experience", "Konsolen-Erfahrung"),
        ItemCategory.Ascension => L.T("Character ascension", "Charakter-Aufstieg"),
        ItemCategory.ArcAscension => L.T("Arc ascension", "Arkus-Aufstieg"),
        ItemCategory.SkillMaterial => L.T("Esper abilities", "Esper-Fähigkeiten"),
        ItemCategory.EnemyDrop => L.T("Enemy drops", "Gegner-Beute"),
        ItemCategory.WeeklyBoss => L.T("Weekly bosses", "Wöchentliche Bosse"),
        ItemCategory.Awakening => L.T("Awakening", "Erwachen"),
        ItemCategory.Gift => L.T("Gifts", "Geschenke"),
        ItemCategory.Food => L.T("Food", "Essen"),
        _ => L.T("Other", "Sonstiges"),
    };

    void Items(Account account)
    {
        var groups = account.Items.Where(i => i.Value > 0).Select(i => (Item: state.Item(i.Key), i.Value)).Where(x => Match(x.Item.Name)).GroupBy(x => x.Item.Category).OrderBy(g => g.Key);
        foreach (var g in groups)
        {
            body.Children.Add(Row(8, Title(CategoryName(g.Key), 15), Hint(g.Count().ToString())).Pad(0, 4, 0, 10));
            var wrap = Wrap(10, g.OrderByDescending(x => x.Item.Rarity).ThenBy(x => x.Item.SortOrder).ThenBy(x => L.T(x.Item.Name)).Select(x => Tile(x.Item, x.Value)));
            wrap.Margin = new(0, 0, -10, 14);
            body.Children.Add(wrap);
        }
    }

    // Hundreds of cards at once would freeze the window, so more follow as the page is scrolled down.
    IEnumerator<UIElement>? rest;
    Panel? into;
    void Show(IEnumerable<UIElement> cards)
    {
        into = Wrap(0, []);
        into.Margin = new(0, 0, -12, 0);
        body.Children.Add(into);
        rest = cards.GetEnumerator();
        More();
    }
    void More()
    {
        for (var i = 0; i < 48 && rest is not null; i++)
            if (rest.MoveNext()) into!.Children.Add(rest.Current);
            else rest = null;
    }

    UIElement Tile(Item item, long count)
    {
        var name = Say(L.T(item.Name), 11.5, Theme.Muted, wrap: true);
        name.TextAlignment = TextAlignment.Center;
        name.MaxHeight = 31;
        return Column(4, ItemTile(item.Icon, item.Rarity, 84, L.Short(count)), name).Wide(100).Tip(Tips.Item(item, count));
    }

    UIElement? Owner(string? id) => id is null ? null : new Art(state.Character(id).Icon, 34).Tip(L.T("Equipped on ", "Angelegt bei ") + L.T(state.Character(id).Name));

    void Arcs(Account account) => Show(account.Arcs.Select(a => (a, Arc: state.Arc(a.Id))).Where(x => Match(x.Arc.Name)).OrderByDescending(x => x.Arc.Rarity).ThenByDescending(x => x.a.Level).Select(x =>
    {
        var name = Say(L.T(x.Arc.Name), 13, weight: FontWeights.SemiBold, wrap: true);
        name.Width = 128;
        name.Height = 36;
        var tile = Layers(ItemTile(x.Arc.Icon, x.Arc.Rarity, 128, L.T("Lv ", "Lv ") + x.a.Level), (Owner(x.a.CharacterId) as FrameworkElement)?.At(HorizontalAlignment.Left, VerticalAlignment.Top).Pad(4, 4));
        var card = Card(Column(8, tile, name, Pips(x.a.Refinement, 5, Theme.Solid(Theme.RarityColor(x.Arc.Rarity)))), 10).Tip(Tips.Arc(x.Arc, x.a.Refinement));
        card.Margin = new(0, 0, 12, 12);
        return (UIElement)card;
    }));

    void Gear(Account account, GearKind kind)
    {
        var all = account.Gear.Select(g => (g, Item: state.Gear(g.Id))).Where(x => x.Item.Kind == kind).ToList();
        if (kind == GearKind.Cartridge)
        {
            if (set is not null && !all.Any(x => x.Item.SetId == set)) set = null;
            var sets = all.Select(x => x.Item.SetId).OfType<string>().Distinct().Select(id => state.Catalog.Sets.GetValueOrDefault(id)).OfType<GearSet>();
            body.Children.Add(Wrap(6, sets.Select(s => (UIElement)Toggle(L.T(s.Name), set == s.Id, () => { set = set == s.Id ? null : s.Id; Refresh(); }, s.Icon, tint: false))).Pad(0, 0, 0, 12));
        }
        var list = all.Where(x => (set is null || x.Item.SetId == set) && (Match(x.Item.Name) || x.Item.SetId is { } s0 && state.Catalog.Sets.GetValueOrDefault(s0) is { } named && Match(named.Name) || x.g.MainStats.Concat(x.g.SubStats.Select(s => s.StatId)).Any(s => Match(state.Stat(s).Name))))
            .OrderByDescending(x => x.Item.Rarity).ThenByDescending(x => x.g.Level).ThenBy(x => x.Item.SetId).ThenByDescending(x => x.Item.Shape.Count).ToList();
        Show(list.Select(x =>
        {
            var card = GearCard.Make(state, x.g, null, 184, 190, x.g.CharacterId is { } o ? Row(6, new Art(state.Character(o).Icon, 24), Hint(L.T(state.Character(o).Name))) : null);
            card.Margin = new(0, 0, 12, 12);
            return (UIElement)card;
        }));
    }
}
