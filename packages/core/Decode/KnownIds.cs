namespace NtePlanner.Core.Decode;

public enum IdKind { Unknown, Character, Arc, Gear, Item, Stat, Skill }

/// <summary>
/// What the app already knows about the game's ids. Only a help for the decoder: a record with an unknown id is kept,
/// because that is how a new character shows up before the game data has it.
/// </summary>
public interface IKnownIds
{
    IdKind KindOf(string id);
    /// <summary>Bond values are sent under a separate id. Null if there is no character for it.</summary>
    string? CharacterForBond(string bondId);
}

public sealed class NoKnownIds : IKnownIds
{
    public static readonly NoKnownIds Instance = new();
    public IdKind KindOf(string id) => IdKind.Unknown;
    public string? CharacterForBond(string bondId) => null;
}
