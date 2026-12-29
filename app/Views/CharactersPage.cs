using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

public sealed class CharactersPage : Page
{
    enum Show { Owned, All, Missing }
    static Show show = Show.Owned;
    static string? element;
    /// <summary>Ids in the order last shown, for stepping from one character to the next.</summary>
    public static List<string> Order { get; private set; } = [];
    readonly State state;
    readonly Shell shell;
    readonly Panel tiles = Columns(350, 10);

    public CharactersPage(State state, Shell shell) : base(L.T("Characters", "Charaktere"), Count(state))
    {
        this.state = state;
        this.shell = shell;
        Scroll.Content = tiles;
        Refresh();
    }

    static string Count(State s)
    {
        if (s.Account is null) return "";
        var (own, all) = (s.Account.Characters.Count, s.Catalog.Characters.Values.Count(c => c.Released));
        return own > all ? own.ToString() : L.T($"{own} of {all}", $"{own} von {all}");
    }

    void Refresh()
    {
        var view = state.Account is null ? Show.All : show;
        Filters.Children.Clear();
        if (element is not null && !state.Catalog.Elements.ContainsKey(element)) element = null;
        var bar = Wrap(14, []);
        foreach (var part in (UIElement?[])[state.Account is null ? null : Choice([(Show.Owned, L.T("Owned", "Im Besitz")), (Show.All, L.T("All", "Alle")), (Show.Missing, L.T("Not owned", "Fehlen"))], show, v => { show = v; Refresh(); }), ..  state.Catalog.Elements.Values.Where(e => state.Catalog.Characters.Values.Any(c => State.Same(c.ElementId, e.Id))).Select(e =>
                Toggle(L.T(e.Name), element == e.Id, () => { element = element == e.Id ? null : e.Id; Refresh(); }, e.Icon, tint: false))])
            if (part is FrameworkElement f) { f.Margin = new(0, 0, bar.Children.Count == 0 ? 14 : 6, 8); f.VerticalAlignment = VerticalAlignment.Center; bar.Children.Add(f); }
        bar.Margin = new(0, 0, 0, -8);
        Filters.Children.Add(bar);

        // Characters the account has but the catalog does not know yet are shown with what the scan knows.
        var known = state.Catalog.Characters.Values.Where(c => c.Released || state.Owned(c.Id) is not null).Select(state.Played);
        var unknown = state.Account?.Characters.Where(o => state.Catalog.Find(o.Id) is null).Select(o => state.Character(o.Id)) ?? [];
        var list = known.Concat(unknown).Where(c => element is null || State.Same(c.ElementId, element))
            .Select(c => (C: c, Own: state.Owned(c.Id)))
            .Where(x => view == Show.All || view == Show.Owned == (x.Own is not null))
            .OrderByDescending(x => x.Own is not null).ThenByDescending(x => x.Own?.Level).ThenByDescending(x => x.Own?.Awakening).ThenByDescending(x => x.C.Rarity).ThenBy(x => L.T(x.C.Name)).ToList();
        Order = [.. list.Select(x => x.C.Id)];
        if (list.Count == 0) { Scroll.Content = state.Catalog.Characters.Count == 0
            ? Empty("\uE896", L.T("The game data is not here yet", "Die Spieldaten sind noch nicht da"), L.T("Press Update with an internet connection.", "Drücke mit Internetverbindung auf Aktualisieren."))
            : Empty("\uE716", L.T("No characters here", "Hier sind keine Charaktere"), ""); return; }
        Scroll.Content = tiles;
        Fill(tiles, list.Select(x => (Func<System.Windows.UIElement>)(() => CharacterCard.Make(state, x.C, () => shell.OpenCharacter(x.C.Id)))), 24);
    }
}
