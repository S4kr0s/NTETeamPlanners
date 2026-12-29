using System.Text.Json;
using NtePlanner.Core.Decode;

/// <summary>Known ids straight from a checkout of the game's data tables, until the catalog is used here.</summary>
sealed class TableIds : IKnownIds
{
    readonly Dictionary<string, IdKind> kinds = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> bonds = new(StringComparer.OrdinalIgnoreCase);

    public TableIds(string folder)
    {
        foreach (var row in Rows(folder, "Inventory/DT_CapitalItemConfig.json")) kinds[row.Name] = IdKind.Item;
        foreach (var row in Rows(folder, "Inventory/DT_ItemConfig.json")) kinds[row.Name] = IdKind.Item;
        foreach (var row in Rows(folder, "Equipment/DT_Equipment.json")) kinds[row.Name] = IdKind.Gear;
        foreach (var row in Rows(folder, "Fork/DT_ForkItemData.json")) kinds[row.Name] = IdKind.Arc;
        foreach (var row in Rows(folder, "Character/DT_Character.json"))
        {
            kinds[row.Name] = IdKind.Character;
            if (Find(row.Value, "LikeabilityID") is { } bond) bonds[bond] = row.Name;
        }
    }

    public IdKind KindOf(string id) => kinds.GetValueOrDefault(id);
    public string? CharacterForBond(string bondId) => bonds.GetValueOrDefault(bondId);

    static IEnumerable<JsonProperty> Rows(string folder, string file)
    {
        var root = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, file))).RootElement;
        if (root.ValueKind == JsonValueKind.Array) root = root[0];
        return root.TryGetProperty("Rows", out var rows) ? rows.EnumerateObject() : root.EnumerateObject();
    }

    static string? Find(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
                if (p.NameEquals(name) && p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number) return p.Value.ToString();
                else if (Find(p.Value, name) is { } inner) return inner;
        if (e.ValueKind == JsonValueKind.Array)
            foreach (var i in e.EnumerateArray()) if (Find(i, name) is { } inner) return inner;
        return null;
    }
}
