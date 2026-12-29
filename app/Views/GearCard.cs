using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>A cartridge or module with its stats. Stats the linked build wants are lit, the others stay grey.</summary>
public static class GearCard
{
    public static Border Make(State state, OwnedGear g, Build? build, double width = 180, double? height = null, UIElement? foot = null, bool small = false)
    {
        var item = state.Gear(g.Id);
        var wanted = build?.SubStats.SelectMany(x => x).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var main = Column(3, [.. g.MainStats.Select(id =>
        {
            var stat = state.Stat(id);
            var value = MainValue(item, id, g.Level);
            var right = item.Kind == GearKind.Cartridge && build?.MainStats.Count > 0 ? build.MainStats.Contains(id, StringComparer.OrdinalIgnoreCase) : (bool?)null;
            return (UIElement)StatLine(stat, value, 13, right switch { true => Theme.Good, false => Theme.Warn, _ => Theme.Text });
        })]);
        var sub = Column(2, [.. g.SubStats.Select(s => (UIElement)StatLine(state.Stat(s.StatId), s.Value, 12, wanted is null || wanted.Count == 0 ? Theme.Muted : wanted.Contains(s.StatId) ? Theme.Good : Theme.Faint))]);
        var set = item.SetId is null ? null : state.Catalog.Sets.GetValueOrDefault(item.SetId);
        var head = Row(10, ItemTile(item.Icon, item.Rarity, small ? 40 : 52, g.Level.ToString()), Name(L.T(set?.Name ?? item.Name), small ? 136 : width - 90, small ? 12.5 : 13));
        var body = Column(8, head, main, g.MainStats.Count > 0 && g.SubStats.Count > 0 ? new Border { Height = 1, Background = Theme.Line } : null, sub, foot);
        var card = Card(body, small ? 10 : 12);
        card.Width = width + 24;
        if (height is { } h) card.MinHeight = h;
        return set is null ? card : card.Tip(Tips.Set(set));
    }

    /// <summary>The same for the character page, where nine of them have to fit.</summary>
    public static Border Compact(State state, OwnedGear g, Build? build)
    {
        var card = Make(state, g, build, 180, small: true);
        card.Width = double.NaN;
        return card;
    }

    public static double? MainValue(GearItem item, string stat, int level) => item.MainStats.TryGetValue(stat, out var v) && v.Length > 0 ? v[Math.Clamp(level, 0, v.Length - 1)] : null;

    static TextBlock Name(string text, double width, double size)
    {
        var t = Say(text, size, weight: FontWeights.SemiBold, wrap: true);
        t.Width = width;
        t.MaxHeight = 36;
        return t;
    }

    public static DockPanel StatLine(Stat stat, double? value, double size, System.Windows.Media.Brush color) =>
        Split(Row(6, stat.Icon is null ? null : new Art(stat.Icon, size + 2, color), Say(L.T(stat.Name), size, color)).Tip(L.T(stat.Name)), value is { } v ? Big(Format.Stat(stat, v), size, color).Pad(8) : new Border());
}
