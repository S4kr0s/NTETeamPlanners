using NtePlanner.Core.Decode;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>The ids of the catalog, for the decoder.</summary>
public sealed class CatalogIds(Catalog catalog) : IKnownIds
{
    readonly Dictionary<string, string> _bonds = catalog.Characters.Values.Concat(catalog.OtherForms.Values).Where(c => !string.IsNullOrEmpty(c.BondId))
        .GroupBy(c => c.BondId!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

    public IdKind KindOf(string id) =>
        catalog.Find(id) is not null ? IdKind.Character : catalog.Arcs.ContainsKey(id) ? IdKind.Arc : catalog.Gear.ContainsKey(id) ? IdKind.Gear
        : catalog.Items.ContainsKey(id) ? IdKind.Item : catalog.Stats.ContainsKey(id) ? IdKind.Stat : IdKind.Unknown;

    public string? CharacterForBond(string bondId) => _bonds.GetValueOrDefault(bondId);
}
