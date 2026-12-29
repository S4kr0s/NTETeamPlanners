using NtePlanner.Core.Data;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.App;

/// <summary>Everything the views show. Views read it and are rebuilt when <see cref="Changed"/> fires.</summary>
public sealed class State
{
    public Catalog Catalog { get; set; } = new();
    public Account? Account { get; set; }
    public WebBuilds Web { get; set; } = new();
    public List<TeamBuild> WebTeams => Web.Teams;
    public UserData User { get; set; } = new();
    public event Action? Changed;
    public void Touch() => Changed?.Invoke();

    public IEnumerable<Build> Builds => Catalog.GameBuilds.Concat(Web.Builds);

    public OwnedCharacter? Owned(string id) => Account?.Characters.FirstOrDefault(c => SameCharacter(c.Id, id));
    public OwnedArc? ArcOf(string id) => Account?.Arcs.FirstOrDefault(a => SameCharacter(a.CharacterId, id));
    public IEnumerable<OwnedGear> GearOf(string id) => Account?.Gear.Where(g => SameCharacter(g.CharacterId, id)) ?? [];
    public long Have(string itemId) => Account?.Items.GetValueOrDefault(itemId) ?? 0;

    /// <summary>The catalog entry, or a stand-in with the bare id for something newer than the catalog.</summary>
    public Character Character(string id) => Catalog.Find(id) ?? new() { Id = id, Name = new(id), Rarity = Rarity.Orange };
    public Arc Arc(string id) => Catalog.Arcs.GetValueOrDefault(id) ?? new() { Id = id, Name = new(id) };
    public GearItem Gear(string id) => Catalog.Gear.GetValueOrDefault(id) ?? new() { Id = id, Name = new(id) };
    public Item Item(string id) => Catalog.Items.GetValueOrDefault(id) ?? new() { Id = id, Name = new(id), Category = ItemCategory.Other };
    public Stat Stat(string id) => Catalog.Stats.GetValueOrDefault(id) ?? new() { Id = id, Name = new(id) };

    public Build? LinkedBuild(string characterId) =>
        User.CharacterBuilds.GetValueOrDefault(Catalog.MainId(characterId)) is { } id ? User.SavedBuilds.FirstOrDefault(b => b.Id == id) : null;
    public IEnumerable<Build> SavedBuilds(string characterId) => User.SavedBuilds.Where(b => SameCharacter(b.CharacterId, characterId));
    public Rank? Rank(Build b) => Ranking.Of(b, Web.TierLists, SameCharacter);
    public bool IsSaved(Build b) => User.SavedBuilds.Any(s => s.Id == b.Id);

    /// <summary>The two leads are one character in two forms; whichever is played, builds, gear and bond are the same.</summary>
    public bool SameCharacter(string? a, string? b) => a is not null && b is not null && Same(Catalog.MainId(a), Catalog.MainId(b));
    /// <summary>The form the player has, else the usual one.</summary>
    public Character Played(Character c) => Owned(c.Id) is { } own && !Same(own.Id, c.Id) ? Character(own.Id) : c;

    public static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
