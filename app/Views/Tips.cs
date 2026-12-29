using System.Windows;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>The long texts live here, in hover cards, so that the pages stay pictures and numbers.</summary>
public static class Tips
{
    static UIElement Make(string title, string? sub, params string[] texts) =>
        Column(6, [Title(title, 14), sub is null ? null : Hint(sub), .. texts.Where(t => t.Length > 0).Select(t => Say(t, 12.5, Theme.Text, wrap: true))]);

    public static UIElement Arc(Arc a, int refinement) => Make(L.T(a.Name), L.T(a.EffectName), a.Effects.Count == 0 ? "" : L.T(a.Effects[Math.Clamp(refinement - 1, 0, a.Effects.Count - 1)]));
    public static UIElement Set(GearSet s) => Make(L.T(s.Name), null, [.. s.Bonuses.Select(b => L.T(b.Description))]);
    public static UIElement Skill(Skill s, int level) => Make(L.T(s.Name), s.MaxLevel > 1 ? L.T($"Level {level} of {s.MaxLevel}", $"Level {level} von {s.MaxLevel}") : null, [L.T(s.Description), .. s.Requirements.Select(r => "• " + L.T(r.Description))]);
    public static UIElement Awakening(Awakening a) => Make($"{a.Order}. {L.T(a.Name)}", null, [L.T(a.Description), .. a.Requirements.Select(r => "• " + L.T(r.Description))]);
    public static UIElement City(CityAbility a) => Make(L.T(a.Name), null, [.. a.Levels.Select(l => $"{l.Level}. {L.T(l.Description)}" + (l.UnlockedBy is null ? "" : $" ({L.T(l.UnlockedBy)})"))]);
    public static UIElement Form(LearnedForm f) => Make(L.T(f.Name), null, L.T(f.Description));
    public static UIElement Item(Item i, long have) => Make(L.T(i.Name), L.T($"You have {L.N(have)}", $"Du hast {L.N(have)}"), [L.T(i.Description), .. i.Sources.Take(4).Select(s => "• " + L.T(s))]);
}

public static class Format
{
    public static string Stat(Stat s, double v) => s.Percent ? (v * 100).ToString("0.#", L.Culture) + " %" : v >= 1000 ? L.N((long)Math.Round(v)) : v.ToString("0.#", L.Culture);
}
