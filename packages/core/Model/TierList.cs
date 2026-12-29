using System.Text.Json.Serialization;

namespace NtePlanner.Core.Model;

[JsonConverter(typeof(JsonStringEnumConverter<TierListKind>))]
public enum TierListKind { Characters, Arcs, Sets, Teams }

/// <summary>One tier list of one website, with the site's own scale and order.</summary>
public sealed record TierList
{
    public BuildSource Source { get; init; }
    /// <summary>Page to credit and open.</summary>
    public required string Url { get; init; }
    /// <summary>As printed on the page.</summary>
    public string Title { get; init; } = "";
    public TierListKind Kind { get; init; }
    /// <summary>What sets this list apart from others on the same page (game mode, role), as printed. Null if the page has one list of this kind.</summary>
    public string? Mode { get; init; }
    public DateTime FetchedAt { get; init; }
    /// <summary>"Updated" date the page states.</summary>
    public DateTime? UpdatedAt { get; init; }
    /// <summary>Best first. A tier the site shows without entries is kept.</summary>
    public List<Tier> Tiers { get; init; } = [];
}

/// <summary>A tier as the site prints it ("S+", "T0.5"), its entries in the site's order.</summary>
public sealed record Tier(string Label, List<TierEntry> Entries);

/// <summary>
/// <see cref="Id"/> is a catalog id, for teams the id of a <see cref="TeamBuild"/>. A name the catalog does not know is its own id.
/// The same id can stand in two tiers with different notes ("A0", "A6").
/// </summary>
/// <param name="Role">Column or group inside the tier, as printed ("Main DPS", "Hybrid").</param>
/// <param name="Note">Short printed label ("A6", "New"), never a sentence.</param>
public sealed record TierEntry(string Id, string? Role = null, string? Note = null);
