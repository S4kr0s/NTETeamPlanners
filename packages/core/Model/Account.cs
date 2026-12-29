namespace NtePlanner.Core.Model;

// What the player owns, as read in one scan.

public sealed record Account
{
    public DateTime ScannedAt { get; init; }
    public List<OwnedCharacter> Characters { get; init; } = [];
    public List<OwnedArc> Arcs { get; init; } = [];
    public List<OwnedGear> Gear { get; init; } = [];
    public Dictionary<string, long> Items { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<OwnedTeam> Teams { get; init; } = [];
    /// <summary>Character ids of the team in use.</summary>
    public List<string> ActiveTeam { get; init; } = [];
    public int? HunterLevel { get; init; }
    public int? TycoonLevel { get; init; }
    public int? WorldLevel { get; init; }
    /// <summary>What the scan could not read, as plain facts for the user ("skills of 2 characters").</summary>
    public List<Text> Gaps { get; init; } = [];
}

public sealed record OwnedCharacter
{
    public required string Id { get; init; }
    public int Level { get; init; }
    public int Ascension { get; init; }
    public int Awakening { get; init; }
    public int? Bond { get; init; }
    /// <summary>Skill id to level. A skill that is missing here was not read, it is not level 0.</summary>
    public Dictionary<string, int> Skills { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Level of a skill, null if it was not read. The server leaves out passives that are not unlocked yet, so those are 0.</summary>
    public int? LevelOf(Skill skill) => Skills.TryGetValue(skill.Id, out var level) ? level
        : skill is { Kind: SkillKind.Passive, Steps.Count: > 0 } && Skills.Count > 0 ? 0 : null;
    /// <summary>What was learned from enemies, as the server sends it: blueprint paths of the skill and the enemy.</summary>
    public List<string> LearnedSkills { get; init; } = [];
    /// <summary>Final values from the game's stat panel, by stat id.</summary>
    public Dictionary<string, double> Stats { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record OwnedArc
{
    public required string InstanceId { get; init; }
    public required string Id { get; init; }
    public int Level { get; init; }
    public int Ascension { get; init; }
    public int Refinement { get; init; }
    public string? CharacterId { get; init; }
}

public sealed record OwnedGear
{
    public required string InstanceId { get; init; }
    public required string Id { get; init; }
    public int Level { get; init; }
    public List<string> MainStats { get; init; } = [];
    public List<StatValue> SubStats { get; init; } = [];
    public string? CharacterId { get; init; }
    /// <summary>Cells in the wearer's console, if the scan could read them.</summary>
    public List<Cell> Cells { get; init; } = [];
    public bool? Locked { get; init; }
}

/// <summary>The game's own unit: percent stats are fractions, 0.05 for 5 %.</summary>
public sealed record StatValue(string StatId, double Value);

public sealed record OwnedTeam(string Name, List<string> CharacterIds, bool FromGame = true);
