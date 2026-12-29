using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>One character in the overview: how far it is built up, at a glance. What is not at its maximum is orange.</summary>
public static class CharacterCard
{
    public static Button Make(State state, Character c, Action open)
    {
        var own = state.Owned(c.Id);
        var tint = new SolidColorBrush(Color.FromRgb(0xB9, 0xB4, 0xD6));
        var glow = new Border { CornerRadius = new(15), Opacity = 0.22 };
        var portrait = new Art(c.Icon, 78, loaded: image =>
        {
            tint.Color = Art.Signature(image);
            glow.Background = Theme.Fade(tint.Color, Theme.Alpha(tint.Color, 0), 0);
        });
        if (own is null) { portrait.Opacity = 0.4; glow.Visibility = Visibility.Collapsed; }
        var element = state.Catalog.Elements.GetValueOrDefault(c.ElementId);
        var name = Row(7, Big(L.T(c.Name), 18), element is null ? null : new Art(element.Icon, 18).Tip(L.T(element.Name)));
        var face = Layers(portrait, own is null ? null : Badge(own.Level.ToString(), color: c.Ascensions.Count == 0 ? null : Step(own.Level, c.MaxLevel), size: 14).At(HorizontalAlignment.Center, VerticalAlignment.Bottom));
        var body = own is null
            ? Column(8, name, Hint(state.Account is null ? L.T("Not scanned yet", "Noch nicht gescannt") : L.T("Not owned", "Nicht im Besitz")))
            : Column(9, Split(name, Goal(state, c)), Pips(own.Awakening, Math.Max(6, c.Awakenings.Count), tint, 8).At(HorizontalAlignment.Left).Tip(L.T($"Awakening {own.Awakening}", $"Erwachen {own.Awakening}")), Parts(state, c, own));
        body.VerticalAlignment = VerticalAlignment.Center;
        body.Margin = new(12, 0, 0, 0);
        var row = new DockPanel { Margin = new(12, 10, 14, 10), MinHeight = 98 };
        DockPanel.SetDock(face, Dock.Left);
        face.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(face);
        row.Children.Add(body);
        var b = Button(Layers(glow, row), open, "Plain", L.T(c.Name) + (own is null ? "" : $", Level {own.Level}"));
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = new(0);
        b.Background = Theme.Panel;
        b.BorderBrush = Theme.Line;
        SetCorner(b, new(16));
        return b;
    }

    /// <summary>Orange while something can still go up.</summary>
    public static Brush? Step(double have, double max) => have < max ? Theme.Warn : null;

    static UIElement Goal(State state, Character c)
    {
        if (state.LinkedBuild(c.Id) is not { } build) return new Border();
        var open = Checks.Open(state, c, build);
        return (UIElement)Row(6, SourceMark.Of(build.Source, 16), open == 0 ? Symbol("\uE73E", 12, Theme.Good) : Big(open.ToString(), 13, Theme.Warn)).Tip(open == 0 ? L.T("Build complete", "Build fertig") : L.T($"{open} to do", $"{open} offen"));
    }

    static UIElement Parts(State state, Character c, OwnedCharacter own)
    {
        const double size = 40;
        UIElement None(string tip) => new Border { Width = size, Height = size, CornerRadius = new(8), BorderThickness = new(1.2), BorderBrush = Theme.Warn, Opacity = 0.6 }.Tip(tip);
        var arc = state.ArcOf(c.Id);
        var a = arc is null ? null : state.Arc(arc.Id);
        var gear = state.GearOf(c.Id).ToList();
        var cartridge = gear.FirstOrDefault(g => state.Gear(g.Id).Kind == GearKind.Cartridge);
        var modules = gear.Where(g => state.Gear(g.Id).Kind == GearKind.Module).ToList();
        var cells = c.Grid.Sum(r => r.Count(x => x >= 0));
        var filled = modules.Sum(m => m.Cells.Count > 0 ? m.Cells.Count : state.Gear(m.Id).Shape.Count);
        var lowest = modules.Count == 0 ? 0 : modules.Min(m => m.Level);
        // Lesser modules end at a lower level.
        var room = modules.Any(m => m.Level < state.Gear(m.Id).MainStats.Values.Select(v => v.Length - 1).DefaultIfEmpty(0).Max());
        var item = cartridge is null ? null : state.Gear(cartridge.Id);
        var skills = c.Skills.Where(s => s.Kind == SkillKind.Active).OrderBy(s => s.Order).Select(s =>
        {
            var known = own.Skills.TryGetValue(s.Id, out var level);
            return (UIElement)Column(1, new Art(s.Icon, 22, Theme.Muted), Big(known ? level.ToString() : "?", 13, known ? Step(level, s.MaxLevel) : Theme.Faint).At(HorizontalAlignment.Center)).Tip(L.T(s.Name));
        });
        return Row(7,
            a is null ? None(L.T("No arc", "Kein Arkus")) : ItemTile(a.Icon, a.Rarity, size, arc!.Level.ToString()).Tip(L.T(a.Name)),
            item is null ? None(L.T("No cartridge", "Keine Kassette")) : ItemTile(item.Icon, item.Rarity, size, cartridge!.Level.ToString()).Tip(L.T(item.SetId is { } set && state.Catalog.Sets.GetValueOrDefault(set) is { } s ? s.Name : item.Name)),
            Column(1, Symbol("\uE80A", 17, Theme.Muted).At(HorizontalAlignment.Center), Big(filled < cells ? $"{filled}/{cells}" : "+" + lowest, 13, filled < cells ? Theme.Warn : room ? Theme.Warn : null).At(HorizontalAlignment.Center)).Wide(34)
                .Tip(L.T($"{filled} of {cells} cells filled, lowest module at {lowest}", $"{filled} von {cells} Feldern belegt, niedrigstes Modul auf {lowest}")),
            new Border { Width = 1, Height = 30, Background = Theme.Line },
            Row(9, [.. skills]).At(HorizontalAlignment.Left));
    }
}
