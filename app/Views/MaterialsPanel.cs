using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>Everything that is needed to bring a character to its maximum, against what is in the inventory.</summary>
public static class MaterialsPanel
{
    static bool fromStart, arc = true, gear = true, city, awakening;

    public static UIElement Make(State state, Character c)
    {
        var body = new StackPanel();
        void Draw()
        {
            body.Children.Clear();
            var own = state.Owned(c.Id);
            var start = fromStart || own is null;
            void Flip(Action change) { change(); Draw(); }
            body.Children.Add(Wrap(8,
            [
                own is null ? Hint(L.T("From level 1", "Ab Level 1")) : Choice([(false, L.T("Still needed", "Noch nötig")), (true, L.T("In total from level 1", "Gesamt ab Level 1"))], fromStart, v => Flip(() => fromStart = v)),
                state.ArcOf(c.Id) is null ? new Border() : Toggle(L.T("Arc", "Arkus"), arc, () => Flip(() => arc = !arc)),
                !state.GearOf(c.Id).Any() ? new Border() : Toggle(L.T("Console", "Konsole"), gear, () => Flip(() => gear = !gear)),
                Toggle(L.T("Awakening", "Erwachen"), awakening, () => Flip(() => awakening = !awakening)),
                Toggle(L.T("City abilities", "Stadt-Fähigkeiten"), city, () => Flip(() => city = !city)),
            ]).Pad(0, 0, 0, 16));
            var ownArc = arc ? state.ArcOf(c.Id) : null;
            var ownGear = gear ? state.GearOf(c.Id).ToList() : [];
            var target = new Target { CityAbilities = city, Awakening = awakening ? c.Awakenings.Count : null, CharacterId = c.Id };
            var needs = start
                ? Planner.For(null, null, [], state.Catalog, target with { ArcId = ownArc?.Id, GearIds = [.. ownGear.Select(g => g.Id)] }, state.Account?.Items)
                : Planner.For(own, ownArc, ownGear, state.Catalog, target, state.Account?.Items);
            body.Children.Add(List(state, needs));
        }
        Draw();
        return body;
    }

    public static UIElement List(State state, Needs needs)
    {
        var list = new StackPanel();
        if (needs.Items.Count == 0 && needs.NotRead.Count == 0)
        {
            list.Children.Add(Row(10, Symbol("\uE73E", 20, Theme.Good), Title(L.T("Nothing left to do", "Nichts mehr zu tun"), 16)).At(HorizontalAlignment.Center).Pad(0, 24, 0, 24));
            return list;
        }
        // Small groups stand next to each other.
        var groups = new WrapPanel { Margin = new(0, 0, -18, 0) };
        list.Children.Add(groups);
        var craft = needs.Craftable.ToDictionary(x => x.ItemId, StringComparer.OrdinalIgnoreCase);
        foreach (var g in needs.Items.Select(n => (Need: n, Item: state.Item(n.ItemId))).GroupBy(x => x.Item.Category).OrderBy(g => g.Key))
        {
            var wrap = Wrap(10, g.OrderByDescending(x => x.Need.Missing > 0).ThenByDescending(x => x.Item.Rarity).ThenBy(x => x.Item.SortOrder).Select(x => Tile(state, x.Need, x.Item, craft.GetValueOrDefault(x.Need.ItemId))));
            var title = Title(InventoryPage.CategoryName(g.Key), 14).Pad(0, 4, 0, 8);
            title.HorizontalAlignment = HorizontalAlignment.Left;
            groups.Children.Add(Column(0, title, wrap).Pad(0, 0, 28, 12));
        }
        if (state.Account is not null && needs.Items.Any(n => n.Missing > 0 && craft.GetValueOrDefault(n.ItemId)?.Count >= n.Missing))
            list.Children.Add(Row(7, new Border { Width = 11, Height = 11, CornerRadius = new(3), Background = Theme.Accent, VerticalAlignment = VerticalAlignment.Center }, Hint(L.T("can be made from what you have", "kannst du aus deinem Bestand herstellen"))).Pad(0, 0, 0, 8));
        if (needs.NotRead.Count > 0) list.Children.Add(Hint(L.T("Not counted, because the scan did not read it: ", "Nicht mitgezählt, weil der Scan es nicht gelesen hat: ") + string.Join(", ", needs.NotRead.Select(L.T)), true));
        return list;
    }

    static UIElement Tile(State state, ItemNeed n, Item item, Craftable? craft)
    {
        var enough = n.Missing == 0;
        var known = state.Account is not null;
        var name = Say(L.T(item.Name), 11.5, Theme.Muted, wrap: true);
        name.TextAlignment = TextAlignment.Center;
        name.MaxHeight = 32;
        var tile = Layers(ItemTile(item.Icon, item.Rarity, 76, L.Short(n.Need)),
            known && enough ? new Border { Width = 20, Height = 20, CornerRadius = new(10), Background = Theme.Good, Child = Symbol("\uE73E", 11, Theme.OnAccent).At(HorizontalAlignment.Center) }.At(HorizontalAlignment.Right, VerticalAlignment.Top) : null).Wide(80);
        var tip = Column(6, Tips.Item(item, n.Have), craft is null ? null : Say(L.T($"{L.N(craft.Count)} can be made from what you have", $"{L.N(craft.Count)} kannst du aus deinem Bestand herstellen"), 12.5, Theme.Good));
        return Column(4, tile.At(HorizontalAlignment.Center), !known ? null : Big(enough ? L.T("enough", "genug") : "−" + L.Short(n.Missing), 13, enough ? Theme.Good : craft?.Count >= n.Missing ? Theme.Accent : Theme.Warn).At(HorizontalAlignment.Center), name).Wide(100).Tip(tip);
    }
}
