using System.Text.Json.Serialization;

namespace NtePlanner.Core.Model;

// One shape for every recommendation, wherever it comes from.

[JsonConverter(typeof(JsonStringEnumConverter<BuildSource>))]
public enum BuildSource { Game, Prydwen, Kaiden, NteBuild, IcyVeins, Own }

public sealed record Build
{
    /// <summary>Stable across updates: source, character and variant.</summary>
    public required string Id { get; init; }
    public BuildSource Source { get; init; }
    /// <summary>Page to credit and open. Null for the game and own builds.</summary>
    public string? Url { get; init; }
    public DateTime FetchedAt { get; init; }
    /// <summary>"Updated" date the page states.</summary>
    public DateTime? UpdatedAt { get; init; }
    public required string CharacterId { get; init; }
    public Text Name { get; init; } = Text.Empty;
    /// <summary>Free role words in English, lower case: "main dps", "support", "healer", "break".</summary>
    public List<string> Roles { get; init; } = [];
    public string? Tier { get; init; }
    /// <summary>Best first.</summary>
    public List<Pick> Arcs { get; init; } = [];
    public List<Pick> Sets { get; init; } = [];
    /// <summary>Wanted cartridge main stats, best first.</summary>
    public List<string> MainStats { get; init; } = [];
    /// <summary>Wanted sub stats, best first. Stats in one inner list count the same.</summary>
    public List<List<string>> SubStats { get; init; } = [];
    /// <summary>Console layout, if the source shows one.</summary>
    public List<PlacedModule> Layout { get; init; } = [];
    /// <summary>Skill ids, most important first.</summary>
    public List<string> SkillPriority { get; init; } = [];
    public Dictionary<string, int> SkillLevels { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int? Level { get; init; }
    public int? ArcLevel { get; init; }
    public int? GearLevel { get; init; }
    public List<int> Awakenings { get; init; } = [];
    /// <summary>Wanted panel values, such as "CRIT Rate 70 %".</summary>
    public List<StatValue> StatGoals { get; init; } = [];
    /// <summary>0 to 1: how much of a full build a website's page gave. 1 for everything that is not read from a website.</summary>
    public double Confidence { get; init; } = 1;
}

/// <summary>A ranked choice. <see cref="Note"/> is a few words of our own ("best", "free to play"), never the site's article text.</summary>
public sealed record Pick(string Id, string? Note = null);

public sealed record PlacedModule(string GearId, List<Cell> Cells);

public sealed record TeamBuild
{
    public required string Id { get; init; }
    public BuildSource Source { get; init; }
    public string? Url { get; init; }
    public DateTime FetchedAt { get; init; }
    public Text Name { get; init; } = Text.Empty;
    public string? Tier { get; init; }
    public List<TeamSlot> Slots { get; init; } = [];
    /// <summary>See <see cref="Build.Confidence"/>.</summary>
    public double Confidence { get; init; } = 1;
}

public sealed record TeamSlot(string CharacterId, string? Role, List<string> Alternatives);

/// <summary>What the user decided: saved builds and what they are linked to.</summary>
public sealed record UserData
{
    public List<Build> SavedBuilds { get; init; } = [];
    public List<TeamBuild> SavedTeams { get; init; } = [];
    /// <summary>Character id to saved build id.</summary>
    public Dictionary<string, string> CharacterBuilds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Own team name to saved team id.</summary>
    public Dictionary<string, string> TeamBuilds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Teams made in the app, for when the scan has none.</summary>
    public List<OwnedTeam> OwnTeams { get; init; } = [];
    public FarmingChoice Farming { get; set; } = new();
}

/// <summary>What counts for a character's maximum, besides its level, ascension and abilities.</summary>
public sealed record NeedScope(bool Arc = true, bool Console = true, bool Awakening = false, bool CityAbilities = false);

[JsonConverter(typeof(JsonStringEnumConverter<FarmingPick>))]
public enum FarmingPick { TopRank, Owned, Goals, Own }

/// <summary>What the farming list shows. A pick other than <see cref="FarmingPick.Own"/> follows the account: a new character is in it at once.</summary>
public sealed record FarmingChoice
{
    public FarmingPick Pick { get; init; }
    /// <summary>Character ids for <see cref="FarmingPick.Own"/>.</summary>
    public List<string> Characters { get; init; } = [];
    public NeedScope Scope { get; init; } = new();
    public bool UseBoxes { get; init; }
    public bool ShowFinished { get; init; }
}
