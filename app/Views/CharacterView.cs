using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>Everything about one character on one screen. The page is drawn once and scaled to the window, so nothing has to be scrolled.</summary>
public sealed class CharacterView : Grid
{
    const double PageWidth = 1186, Smallest = 0.54, Largest = 1.5, Gap = 10;
    readonly State state;
    readonly Character c;
    readonly OwnedCharacter? own;
    readonly Build? build;
    readonly SolidColorBrush tint = new(Color.FromRgb(0xB9, 0xB4, 0xD6));

    public CharacterView(State state, Shell shell, Character character)
    {
        this.state = state;
        c = character;
        own = state.Owned(c.Id);
        build = state.LinkedBuild(c.Id);
        var glow = new Border { CornerRadius = new(16, 0, 0, 0), Height = 260, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.22 };
        var portrait = new Art(c.Icon, 66, loaded: image =>
        {
            tint.Color = Art.Signature(image);
            glow.Background = Theme.Fade(tint.Color, Theme.Alpha(tint.Color, 0));
        });
        var page = Column(12, Head(portrait, shell), own is null ? NotOwned() : Body());
        page.Width = PageWidth;
        var scaled = new Viewbox { Child = page, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var scroll = new ScrollViewer { Content = scaled, Padding = new(20, 14, 20, 14), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        void Fit()
        {
            if (scroll.ActualWidth < 100 || scroll.ActualHeight < 100) return;
            page.Measure(new(PageWidth, double.PositiveInfinity));
            var scale = Math.Min((scroll.ActualWidth - 41) / PageWidth, (scroll.ActualHeight - 29) / Math.Max(1, page.DesiredSize.Height));
            scaled.Width = PageWidth * Math.Clamp(scale, Smallest, Largest);
        }
        scroll.SizeChanged += (_, _) => Fit();
        page.SizeChanged += (_, _) => Fit();
        Children.Add(glow);
        Children.Add(scroll);
    }

    UIElement Head(Art portrait, Shell shell)
    {
        var element = state.Catalog.Elements.GetValueOrDefault(c.ElementId);
        var type = state.Catalog.ArcTypes.GetValueOrDefault(c.ArcTypeId);
        var name = Row(10, Big(L.T(c.Name), 27),
            element is null ? null : new Art(element.Icon, 24).Tip(L.T(element.Name)),
            type is null ? null : new Art(type.Icon, 19, Theme.Muted).Tip(L.T("Arc type: ", "Arkustyp: ") + L.T(type.Name)),
            new Border { Width = 30, Height = 4, CornerRadius = new(2), Background = Theme.Solid(Theme.RarityColor(c.Rarity)), VerticalAlignment = VerticalAlignment.Center },
            TierListsPage.Places(state, c, shell));
        var left = Row(12, Glyph("\uE72B", L.T("All characters", "Alle Charaktere"), () => shell.Go("characters"), 16), portrait, Column(6, name, Row(6, [.. c.Tags.Take(4).Select(t => Chip(L.T(t.Name), Theme.Muted, icon: t.Icon))])).At(HorizontalAlignment.Left));
        var right = Row(8, own is null ? null : BuildCard.Choice(state, shell, c),
            Button(Row(8, Symbol("\uE7B8", 14), Say(L.T("Materials", "Materialien"), 13, weight: FontWeights.SemiBold)), () => shell.OpenMaterials(c), name: L.T("Materials", "Materialien")),
            Glyph("\uE76B", L.T("Previous character", "Vorheriger Charakter"), () => shell.Step(-1)), Glyph("\uE76C", L.T("Next character", "Nächster Charakter"), () => shell.Step(1)));
        right.VerticalAlignment = VerticalAlignment.Center;
        return Split(left, right);
    }

    UIElement NotOwned() => Hint(state.Account is null ? L.T("Not scanned yet", "Noch nicht gescannt") : L.T("Not owned", "Nicht im Besitz")).Pad(4, 20);

    UIElement Body()
    {
        var g = new Grid();
        foreach (var width in (GridLength[])[new(222), new(312), new(1, GridUnitType.Star)]) g.ColumnDefinitions.Add(new() { Width = width });
        var hold = Checks.Holdings(state, c).ToList();
        UIElement[] columns =
        [
            Column(Gap, Level(), FromGear(), hold.Count == 0 ? null : Conditions(hold)),
            Column(Gap, Arc(), c.Grid.Length == 0 ? null : Console(), c.Skills.Count == 0 ? null : Skills(), c.Awakenings.Count == 0 ? null : Awakenings(), c.CityAbilities.Count == 0 ? null : City(), Learned()),
            Gear(),
        ];
        for (var i = 0; i < columns.Length; i++)
        {
            SetColumn(columns[i], i);
            if (i > 0) ((FrameworkElement)columns[i]).Margin = new(Gap, 0, 0, 0);
            g.Children.Add(columns[i]);
        }
        return g;
    }

    static Border Part(string title, UIElement content, string? note = null, Brush? noteColor = null) =>
        Card(Column(9, Split(Say(title, 12, Theme.Muted, FontWeights.SemiBold), note is null ? new Border() : Say(note, 12, noteColor ?? Theme.Muted)), content), 12);

    UIElement Level()
    {
        var stages = c.Ascensions.Count == 0 ? 6 : c.Ascensions.Max(a => a.Stage);
        var top = Split(Row(6, Big(own!.Level.ToString(), 40, c.Ascensions.Count == 0 ? null : CharacterCard.Step(own.Level, c.MaxLevel)), Big(c.Ascensions.Count == 0 ? "" : "/ " + c.MaxLevel, 15, Theme.Faint).At(HorizontalAlignment.Left, VerticalAlignment.Bottom).Pad(0, 0, 0, 7)), Pips(own.Ascension, stages, tint, 8));
        var stats = own.Stats.Where(s => s.Value != 0).Take(8).Select(s => (UIElement)GearCard.StatLine(state.Stat(s.Key), s.Value, 12.5, Theme.Text));
        return Part("Level", Column(6, [top, .. stats]), own.Bond is { } b ? L.T($"Bond {b}", $"Bindung {b}") : null);
    }

    /// <summary>What all worn modules and the cartridge add up to. The server sends the full stats only for the team in use.</summary>
    UIElement? FromGear()
    {
        var sum = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in state.GearOf(c.Id))
        {
            foreach (var id in g.MainStats) if (GearCard.MainValue(state.Gear(g.Id), id, g.Level) is { } v) sum[id] = sum.GetValueOrDefault(id) + v;
            foreach (var s in g.SubStats) sum[s.StatId] = sum.GetValueOrDefault(s.StatId) + s.Value;
        }
        if (sum.Count == 0) return null;
        var wanted = build?.SubStats.SelectMany(x => x).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Part(L.T("From the console", "Aus der Konsole"), Column(5, [.. sum.OrderByDescending(s => wanted?.Contains(s.Key) == true).ThenByDescending(s => state.Stat(s.Key).Percent).ThenByDescending(s => s.Value)
            .Select(s => (UIElement)GearCard.StatLine(state.Stat(s.Key), s.Value, 12.5, wanted?.Contains(s.Key) == true ? Theme.Good : Theme.Text))]));
    }

    UIElement Arc()
    {
        var a = state.ArcOf(c.Id);
        if (a is null) return Part(L.T("Arc", "Arkus"), Say(L.T("None equipped", "Keiner angelegt"), 13, Theme.Warn));
        var arc = state.Arc(a.Id);
        var place = build?.Arcs.FindIndex(p => State.Same(p.Id, a.Id));
        var name = Say(L.T(arc.Name), 14, weight: FontWeights.SemiBold, wrap: true);
        name.MaxWidth = 190;
        name.HorizontalAlignment = HorizontalAlignment.Left;
        return Part(L.T("Arc", "Arkus"), Row(12, ItemTile(arc.Icon, arc.Rarity, 68, "Lv " + a.Level), Column(7, name, Pips(a.Refinement, 5, Theme.Solid(Theme.RarityColor(arc.Rarity)), 8)).At(HorizontalAlignment.Left)).Tip(Tips.Arc(arc, a.Refinement)),
            place is null ? null : place == 0 ? L.T("best choice", "beste Wahl") : place > 0 ? L.T($"choice no. {place + 1}", $"{place + 1}. Wahl") : L.T("not in build", "nicht im Build"), place == 0 ? Theme.Good : place < 0 ? Theme.Warn : null);
    }

    UIElement Console()
    {
        var gear = state.GearOf(c.Id).ToList();
        var cartridge = gear.FirstOrDefault(g => state.Gear(g.Id).Kind == GearKind.Cartridge);
        var modules = gear.Where(g => state.Gear(g.Id).Kind == GearKind.Module).ToList();
        var grid = new ConsoleGrid(c.Grid, modules.Where(m => m.Cells.Count > 0).Select(m => ((IReadOnlyList<Cell>)m.Cells, Theme.RarityColor(state.Gear(m.Id).Rarity), (string?)m.Level.ToString())), 25);
        UIElement side = Say(L.T("No cartridge", "Keine Kassette"), 13, Theme.Warn);
        if (cartridge is not null)
        {
            var item = state.Gear(cartridge.Id);
            var set = item.SetId is null ? null : state.Catalog.Sets.GetValueOrDefault(item.SetId);
            var name = Say(L.T(set?.Name ?? item.Name), 12.5, weight: FontWeights.SemiBold, wrap: true);
            name.MaxWidth = 132;
            name.TextAlignment = TextAlignment.Center;
            side = Column(6, new Art(item.Icon, 68), name).At(HorizontalAlignment.Center).Tip(set is null ? null : Tips.Set(set));
        }
        var full = c.Grid.Sum(r => r.Count(x => x >= 0));
        var filled = modules.Sum(m => m.Cells.Count > 0 ? m.Cells.Count : state.Gear(m.Id).Shape.Count);
        if (modules.Count > 0 && modules.All(m => m.Cells.Count == 0)) grid.Tip(L.T("The scan did not read where the modules sit.", "Wo die Module sitzen, hat der Scan nicht gelesen."));
        return Part(L.T("Console", "Konsole"), Row(12, side, grid.At(HorizontalAlignment.Center)).At(HorizontalAlignment.Center), $"{filled} / {full}", filled < full ? Theme.Warn : null);
    }

    UIElement Skills()
    {
        UIElement One(Skill s, double size)
        {
            var have = own!.LevelOf(s);
            var known = have is not null;
            // Some passives are simply there and have no levels.
            var innate = !known && s.Steps.Count == 0 && s.Kind == SkillKind.Passive;
            var level = have ?? 0;
            var part = innate ? 1 : s.MaxLevel == 0 ? 0 : level / (double)s.MaxLevel;
            var simple = s.MaxLevel <= 1;
            var goal = build?.SkillLevels.GetValueOrDefault(s.Id) ?? 0;
            var text = !known ? innate ? "✓" : "?" : simple ? (level > 0 ? "✓" : "✕") : goal > level ? $"{level} → {goal}" : $"{level}";
            var color = innate ? null : !known ? Theme.Faint : part >= 1 ? null : Theme.Warn;
            return Column(3, Layers(new Ring(part, part >= 0.999 ? Theme.Good : tint, 3) { Width = size, Height = size }, new Art(s.Icon, size * 0.62, level > 0 || innate ? Theme.Text : Theme.Faint)),
                Big(text, 13, color).At(HorizontalAlignment.Center)).At(HorizontalAlignment.Center, VerticalAlignment.Bottom).Tip(Tips.Skill(s, level));
        }
        return Part(L.T("Esper abilities", "Esper-Fähigkeiten"), Row(c.Skills.Count > 6 ? 5 : 7, [.. c.Skills.OrderBy(s => s.Kind).ThenBy(s => s.Order).Select(s => One(s, s.Kind == SkillKind.Active ? c.Skills.Count > 6 ? 39 : 42 : c.Skills.Count > 6 ? 27 : 30))]).At(HorizontalAlignment.Left));
    }

    UIElement Awakenings() => Part(L.T("Awakening", "Erwachen"), Row(7, [.. c.Awakenings.OrderBy(a => a.Order).Select(a =>
    {
        var on = a.Order <= own!.Awakening;
        var wanted = build?.Awakenings.Contains(a.Order) == true && !on;
        return (UIElement)new Border { Width = 40, Height = 40, CornerRadius = new(20), Background = on ? Theme.Raised : Theme.Panel, BorderThickness = new(on ? 2 : 1.2), BorderBrush = on ? tint : wanted ? Theme.Warn : Theme.LineStrong, Child = new Art(a.Icon, 28, on ? Theme.Text : Theme.Faint) }.Tip(Tips.Awakening(a));
    })]), $"{own!.Awakening} / {c.Awakenings.Count}");

    UIElement City() => Part(L.T("In the city", "In der Stadt"), Column(6, [.. c.CityAbilities.Take(3).Select(a =>
    {
        var known = own!.Skills.TryGetValue(a.Id, out var level);
        var text = Say(L.T(a.Name), 13, known && level > 0 ? null : Theme.Faint);
        text.MaxWidth = 170;
        text.HorizontalAlignment = HorizontalAlignment.Left;
        return (UIElement)Split(Row(9, new Art(a.Icon, 26), text), a.Levels.Count == 0 || !known ? new Border() : Big($"{level} / {a.Levels.Count}", 13, CharacterCard.Step(level, a.Levels.Count))).Tip(Tips.City(a));
    })]));

    /// <summary>The enemies Lacrimosa can turn into. The list also names their bodies, which say nothing more.</summary>
    UIElement? Learned()
    {
        var forms = own!.LearnedSkills.Where(p => state.Catalog.FormOf(p) is not null || p.Contains("/Abilities/")).Select(p => state.Catalog.FormOf(p) ?? new LearnedForm(p[(p.LastIndexOfAny(['.', '/']) + 1)..], new(p[(p.LastIndexOfAny(['.', '/']) + 1)..]), Text.Empty, null)).DistinctBy(f => f.Id).ToList();
        return forms.Count == 0 ? null : Part(L.T("Transforms into", "Verwandelt sich in"), Column(6, [.. forms.Select(f =>
            (UIElement)Row(10, new Art(f.Icon, 38), Say(L.T(f.Name), 13.5, weight: FontWeights.SemiBold)).Tip(Tips.Form(f)))]));
    }

    UIElement Gear()
    {
        var gear = state.GearOf(c.Id).OrderBy(g => state.Gear(g.Id).Kind).ThenByDescending(g => state.Gear(g.Id).Shape.Count).ToList();
        if (gear.Count == 0) return Part(L.T("Modules", "Module"), Say(L.T("Nothing equipped", "Nichts angelegt"), 13, Theme.Warn));
        var g = new Tiles { Min = 200, Gap = Gap };
        foreach (var x in gear) g.Children.Add(GearCard.Compact(state, x, build));
        return g;
    }

    UIElement Conditions(List<(Requirement Need, string Of)> list) => Part(L.T("For full effect", "Für volle Wirkung"), Column(8, [.. list.Take(3).Select(x =>
    {
        var item = state.Item(x.Need.ItemId!);
        var have = state.Have(item.Id);
        var ok = have >= x.Need.Amount;
        return (UIElement)Column(4,
            Row(8, new Art(item.Icon, 30), Column(0, Big($"{L.Short(have)} / {L.Short(x.Need.Amount)}", 15, ok ? Theme.Good : Theme.Warn), Hint($"{L.T(item.Name)}, {x.Of}"))),
            Bar(have / (double)x.Need.Amount, ok ? Theme.Good : Theme.Warn, 4)).Tip(L.T(x.Need.Description));
    })]));
}
