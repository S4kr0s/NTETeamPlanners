using System.Text.Json.Serialization;

namespace NtePlanner.Core.Model;

// What the game contains. Built from the game's own data tables, so a new game version brings new
// characters, costs and items without an app update. Every id is the game's own id (string, compared
// without case). Nothing here may be an enum of characters, elements, stats or materials.

/// <summary>A text in the languages the app speaks. A missing language falls back to English.</summary>
public sealed record Text(string En, string? De = null)
{
    public static readonly Text Empty = new("");
    public string In(string language) => language == "de" && !string.IsNullOrWhiteSpace(De) ? De : En;
}

public sealed record Catalog
{
    /// <summary>
    /// Raise it whenever the builder would make another catalog from the same game data: a new or changed property,
    /// a new section, a corrected reading. Installed apps then rebuild even if the game data did not change.
    /// 2: other forms, bonds, gifts, learned forms, recipes, refinements. 3: contents of selection boxes.
    /// </summary>
    public const int CurrentFormat = 3;
    /// <summary>Older files from this format on stay in use until the rebuild is done. Raise it to
    /// <see cref="CurrentFormat"/> when a property changes its type or meaning; new properties do not need that.</summary>
    public const int OldestUsableFormat = 1;
    /// <summary>An older file is rebuilt, never migrated.</summary>
    public int Format { get; init; } = CurrentFormat;
    /// <summary>Game version as the data source names it, for example "1.6.6 (CN)".</summary>
    public string GameVersion { get; init; } = "";
    public string SourceRevision { get; init; } = "";
    public DateTime BuiltAt { get; init; }
    public Dictionary<string, Character> Characters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Second forms of a character the player can own instead, such as the other lead. They have their own
    /// skill ids, so an account can refer to them, but lists of characters must not show them. See <see cref="Find"/>.</summary>
    public Dictionary<string, Character> OtherForms { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Arc> Arcs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, GearSet> Sets { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Cartridges and modules, by item id.</summary>
    public Dictionary<string, GearItem> Gear { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Item> Items { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Stat> Stats { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Label> Elements { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Label> ArcTypes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Experience needed per gear level, by rarity and kind, see <see cref="GearItem.ExpTable"/>.</summary>
    public Dictionary<string, int[]> ExpTables { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The game's own recommendations, already in the app's build format.</summary>
    public List<Build> GameBuilds { get; init; } = [];
    /// <summary>What can be crafted from lower tiers.</summary>
    public List<Recipe> Recipes { get; init; } = [];
    /// <summary>What can be learned from enemies (Lacrimosa's morphs), by skill id.</summary>
    public Dictionary<string, LearnedForm> LearnedForms { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The form an account's <see cref="OwnedCharacter.LearnedSkills"/> entry stands for: the last part of its path.</summary>
    public LearnedForm? FormOf(string path) => LearnedForms.GetValueOrDefault(path[(path.LastIndexOfAny(['.', '/']) + 1)..] is var name && name.EndsWith("_C", StringComparison.Ordinal) ? name[..^2] : name);
    /// <summary>Everything that raises the bond with a character, with points and prices.</summary>
    public List<Gift> Gifts { get; init; } = [];
    /// <summary>What the builder could not read. Empty when the game's tables have the expected shape.</summary>
    public List<string> Warnings { get; init; } = [];

    /// <summary>The character with this id, also if it is a second form.</summary>
    public Character? Find(string characterId) => Characters.GetValueOrDefault(characterId) ?? OtherForms.GetValueOrDefault(characterId);
    /// <summary>The id under which lists and websites know this character: both leads give the same id.</summary>
    public string MainId(string characterId) => OtherForms.GetValueOrDefault(characterId)?.FormOf ?? characterId;
}

/// <summary>A name with a picture. Icons are paths inside the data source, resolved by <c>IconStore</c>.</summary>
public sealed record Label(string Id, Text Name, string? Icon = null);

[JsonConverter(typeof(JsonStringEnumConverter<Rarity>))]
public enum Rarity { White, Green, Blue, Purple, Orange }

public sealed record Cost(string ItemId, long Count);

public sealed record LearnedForm(string Id, Text Name, Text Description, string? Icon);

/// <param name="Points">For everyone who is not in <see cref="Liked"/>.</param>
/// <param name="Liked">Character id to points, for those who like it more.</param>
/// <param name="OnlyFor">Id of the one character that takes it.</param>
public sealed record Gift(string ItemId, int Points, Dictionary<string, int> Liked, string? OnlyFor, List<Offer> Offers)
{
    /// <summary>0 if this character does not take it.</summary>
    public int PointsFor(string characterId) => Liked.TryGetValue(characterId, out var points) ? points
        : OnlyFor is null || OnlyFor.Equals(characterId, StringComparison.OrdinalIgnoreCase) ? Points : 0;
}

/// <summary>Price of one piece. <see cref="Limit"/> is set where only a few can be bought, <see cref="Until"/> for goods sold for a limited time.</summary>
public sealed record Offer(string CurrencyId, double Price, Text Shop, int? Limit = null, DateTime? Until = null);

/// <summary>One <see cref="ItemId"/> is made from all of <see cref="From"/>, coins included.</summary>
public sealed record Recipe(string ItemId, List<Cost> From);

public sealed record Character
{
    public required string Id { get; init; }
    public required Text Name { get; init; }
    public Rarity Rarity { get; init; }
    public string ElementId { get; init; } = "";
    public string ArcTypeId { get; init; } = "";
    /// <summary>The server sends bond levels under this id.</summary>
    public string? BondId { get; init; }
    /// <summary>Highest bond level, 0 if unknown.</summary>
    public int MaxBond { get; init; }
    public string? Icon { get; init; }
    /// <summary>Large picture of the character with transparent background.</summary>
    public string? Portrait { get; init; }
    /// <summary>Role and style tags the game shows, such as "DPS" or "Damage over time".</summary>
    public List<Label> Tags { get; init; } = [];
    /// <summary>False for characters in the data that are not released.</summary>
    public bool Released { get; init; } = true;
    /// <summary>Release time the game states (UTC). <c>DataStore</c> sets <see cref="Released"/> when it has passed.</summary>
    public DateTime? ReleasesAt { get; init; }
    /// <summary>Set for entries of <see cref="Catalog.OtherForms"/>: id of the main form.</summary>
    public string? FormOf { get; init; }
    public List<Ascension> Ascensions { get; init; } = [];
    /// <summary>Index 0 is the experience from level 1 to 2.</summary>
    public string LevelExpTable { get; init; } = "";
    public int MaxLevel => Ascensions.Count == 0 ? 1 : Ascensions.Max(a => a.MaxLevel);
    public List<Skill> Skills { get; init; } = [];
    public List<Awakening> Awakenings { get; init; } = [];
    /// <summary>Extra effects that come free with an awakening; <see cref="Awakening.Order"/> is the awakening they need.</summary>
    public List<Awakening> Resonances { get; init; } = [];
    /// <summary>City abilities: Chiz's fons payouts, Lacrimosa's flight and the like.</summary>
    public List<CityAbility> CityAbilities { get; init; } = [];
    /// <summary>Console grid, rows of cells: -1 no cell, 0 free cell.</summary>
    public int[][] Grid { get; init; } = [];
    /// <summary>Text for "each type III module adds …".</summary>
    public Text? GridBonus { get; init; }
    public int GridBonusCells { get; init; }
}

/// <summary>One ascension. <see cref="Cost"/> unlocks this stage, <see cref="MaxLevel"/> is the level it allows.</summary>
public sealed record Ascension(int Stage, int MaxLevel, int HunterLevel, List<Cost> Cost);

[JsonConverter(typeof(JsonStringEnumConverter<SkillKind>))]
public enum SkillKind { Active, Passive }

public sealed record Skill
{
    public required string Id { get; init; }
    public SkillKind Kind { get; init; }
    public int Order { get; init; }
    public required Text Name { get; init; }
    public Text Description { get; init; } = Text.Empty;
    public string? Icon { get; init; }
    /// <summary>Steps upwards: the first one leads from level 1 to 2 (or unlocks a passive).</summary>
    public List<SkillStep> Steps { get; init; } = [];
    public int MaxLevel { get; init; } = 1;
    public List<Requirement> Requirements { get; init; } = [];
}

public sealed record SkillStep(int ToLevel, int NeedsAscension, int NeedsAwakening, List<Cost> Cost);

public sealed record Awakening
{
    public int Order { get; init; }
    public required Text Name { get; init; }
    public Text Description { get; init; } = Text.Empty;
    public string? Icon { get; init; }
    public List<Cost> Cost { get; init; } = [];
    public List<Requirement> Requirements { get; init; } = [];
}

public sealed record CityAbility
{
    public required string Id { get; init; }
    public required Text Name { get; init; }
    public string? Icon { get; init; }
    public List<CityAbilityLevel> Levels { get; init; } = [];
}

public sealed record CityAbilityLevel(int Level, Text Description, Text? UnlockedBy = null)
{
    public List<Cost> Cost { get; init; } = [];
    public List<Requirement> Requirements { get; init; } = [];
}

/// <summary>
/// Something that must be true for an effect to work or to be at its best, taken from the game's data:
/// "ascension 4", "1,000,000 fons held".
/// </summary>
public sealed record Requirement(Text Description, RequirementKind Kind, string? ItemId = null, long Amount = 0, bool ForMaximum = false);

[JsonConverter(typeof(JsonStringEnumConverter<RequirementKind>))]
public enum RequirementKind { Other, Level, Ascension, Awakening, SkillLevel, HoldItem, HunterLevel, Bond, Quest, TycoonLevel }

public sealed record Arc
{
    public required string Id { get; init; }
    public required Text Name { get; init; }
    public Rarity Rarity { get; init; }
    public string TypeId { get; init; } = "";
    public string? Icon { get; init; }
    public Text EffectName { get; init; } = Text.Empty;
    /// <summary>Effect text per refinement, index 0 is refinement 1, numbers filled in.</summary>
    public List<Text> Effects { get; init; } = [];
    public List<Ascension> Ascensions { get; init; } = [];
    public string LevelExpTable { get; init; } = "";
    public int MaxLevel => Ascensions.Count == 0 ? 1 : Ascensions.Max(a => a.MaxLevel);
    /// <summary>Cost to reach each refinement from 2 on, the needed copies of the arc included.</summary>
    public List<Refinement> Refinements { get; init; } = [];
    /// <summary>Main and second stat at level 1 and at the highest level.</summary>
    public List<StatRange> Stats { get; init; } = [];
    public List<Requirement> Requirements { get; init; } = [];
}

public sealed record Refinement(int Rank, List<Cost> Cost);

public sealed record StatRange(string StatId, double Low, double High);

public sealed record GearSet
{
    public required string Id { get; init; }
    public required Text Name { get; init; }
    public string? Icon { get; init; }
    public List<SetBonus> Bonuses { get; init; } = [];
    /// <summary>Modules of these shapes count as pieces of the set, see <see cref="GearItem.ShapeId"/>.</summary>
    public List<string> ShapeIds { get; init; } = [];
}

public sealed record SetBonus(int Pieces, Text Description);

[JsonConverter(typeof(JsonStringEnumConverter<GearKind>))]
public enum GearKind { Cartridge, Module }

public sealed record GearItem
{
    public required string Id { get; init; }
    public GearKind Kind { get; init; }
    public required Text Name { get; init; }
    public Rarity Rarity { get; init; }
    public string? SetId { get; init; }
    public string ShapeId { get; init; } = "";
    public string? Icon { get; init; }
    /// <summary>Cells the module covers, relative to its first cell. Empty for cartridges.</summary>
    public List<Cell> Shape { get; init; } = [];
    public string ExpTable { get; init; } = "";
    public int MaxLevel { get; init; }
    /// <summary>Main stat value per level (index = level). The server does not send main stat values.</summary>
    public Dictionary<string, double[]> MainStats { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public readonly record struct Cell(int Row, int Column);

public sealed record Item
{
    public required string Id { get; init; }
    public required Text Name { get; init; }
    public Text Description { get; init; } = Text.Empty;
    public Rarity Rarity { get; init; }
    public string? Icon { get; init; }
    public ItemCategory Category { get; init; }
    /// <summary>Experience this item gives, 0 if it is no experience item.</summary>
    public int Exp { get; init; }
    /// <summary>What the game charges for using one of them, such as coins per experience item.</summary>
    public List<Cost> UseCost { get; init; } = [];
    public int SortOrder { get; init; }
    /// <summary>Where it drops, as the game says it.</summary>
    public List<Text> Sources { get; init; } = [];
    /// <summary>Set for a box that gives one of these when it is opened. Empty if the data does not say what is in it.</summary>
    public List<Cost>? Choices { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<ItemCategory>))]
public enum ItemCategory { Currency, CharacterExp, ArcExp, GearExp, Ascension, ArcAscension, SkillMaterial, EnemyDrop, WeeklyBoss, Awakening, Gift, Food, Other }

public sealed record Stat
{
    public required string Id { get; init; }
    public required Text Name { get; init; }
    /// <summary>Values are fractions: 0.05 is shown as 5 %.</summary>
    public bool Percent { get; init; }
    /// <summary>How much of this stat the game counts as one point when it rates gear. 0 if it does not rate it.</summary>
    public double PointValue { get; init; }
    public string? Icon { get; init; }
}
