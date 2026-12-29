using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.App.Views;

/// <summary>Small questions the views ask about a character and its build.</summary>
public static class Checks
{
    /// <summary>Things that must be held for a bonus to be at its best, from the character and its equipped arc.</summary>
    public static IEnumerable<(Requirement Need, string Of)> Holdings(State s, Character c)
    {
        static bool Hold(Requirement r) => r is { Kind: RequirementKind.HoldItem, ItemId: not null, Amount: > 0 };
        if (s.ArcOf(c.Id) is { } a) foreach (var r in s.Arc(a.Id).Requirements.Where(Hold)) yield return (r, Ui.L.T(s.Arc(a.Id).Name));
        foreach (var k in c.Skills) foreach (var r in k.Requirements.Where(Hold)) yield return (r, Ui.L.T(k.Name));
        var awake = s.Owned(c.Id)?.Awakening ?? 0;
        foreach (var k in c.Awakenings.Where(a => a.Order <= awake)) foreach (var r in k.Requirements.Where(Hold)) yield return (r, Ui.L.T(k.Name));
    }

    /// <summary>How many points of the build are still open.</summary>
    public static int Open(State s, Character c, Build b) => Compare(s, c, b)?.Open ?? 0;

    static (Account?, Catalog?) mark;
    static readonly Dictionary<(string, Build), Comparison> done = [];
    /// <summary>Null without a scan. Kept until the next scan or update, because the overview asks for every character.</summary>
    public static Comparison? Compare(State s, Character c, Build b)
    {
        if (s.Account is null) return null;
        if (mark != (s.Account, s.Catalog)) { done.Clear(); mark = (s.Account, s.Catalog); }
        if (!done.TryGetValue((c.Id, b), out var result)) done[(c.Id, b)] = result = BuildCompare.Compare(b, s.Account, s.Catalog, c.Id);
        return result;
    }
}
