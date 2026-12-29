using System.Text.Json;

namespace NtePlanner.Core.Data;

/// <summary>One data table of the game: rows by id, in the game's order.</summary>
sealed class Table
{
    static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
    readonly Dictionary<string, JsonElement> _rows = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Ids { get; } = [];
    public JsonElement this[string id] => _rows.GetValueOrDefault(id);
    public bool Has(string id) => _rows.ContainsKey(id);
    public IEnumerable<(string Id, JsonElement Row)> Rows => Ids.Select(id => (id, _rows[id]));

    public static Table Parse(byte[] json)
    {
        var table = new Table();
        using var doc = JsonDocument.Parse(json, Options);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array) root = root.EnumerateArray().FirstOrDefault(e => e.O("Rows").ValueKind == JsonValueKind.Object);
        root = root.O("Rows");
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("no rows");
        root = root.Clone();
        foreach (var row in root.EnumerateObject())
            if (table._rows.TryAdd(row.Name, row.Value)) table.Ids.Add(row.Name);
        return table;
    }
}

/// <summary>Reading that never throws: a field that is missing or has another type gives an empty value.</summary>
static class Json
{
    public static JsonElement O(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) ? value : default;

    public static string S(this JsonElement e, string name)
    {
        var v = e.O(name);
        var s = v.ValueKind switch { JsonValueKind.String => v.GetString()!, JsonValueKind.Number => v.GetRawText(), _ => "" };
        return s == "None" ? "" : s;
    }

    public static double D(this JsonElement e, string name)
    {
        var v = e.O(name);
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble()
            : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
    }

    public static int I(this JsonElement e, string name) => (int)Math.Clamp(e.D(name), int.MinValue, int.MaxValue);
    public static bool B(this JsonElement e, string name) => e.O(name).ValueKind == JsonValueKind.True;

    public static IEnumerable<JsonElement> A(this JsonElement e, string name)
    {
        var v = e.O(name);
        return v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
    }

    public static IEnumerable<string> Strings(this JsonElement e, string name) =>
        e.A(name).Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Where(s => s is not ("" or "None"));

    /// <summary>The game writes dictionaries as lists of Key and Value.</summary>
    public static IEnumerable<(string Key, JsonElement Value)> Map(this JsonElement e, string name) =>
        e.A(name).Select(v => (v.S("Key"), v.O("Value"))).Where(v => v.Item1 != "");

    /// <summary>"EItemType::ITEM_TYPE_FORK" without the type and the given prefix: "FORK".</summary>
    public static string Enum(this JsonElement e, string name, string prefix = "")
    {
        var s = e.S(name);
        s = s[(s.LastIndexOf(':') + 1)..];
        return s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? s[prefix.Length..] : s;
    }

    /// <summary>First of the given fields that names an asset.</summary>
    public static string? Asset(this JsonElement e, params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            var v = e.O(name);
            var path = v.ValueKind == JsonValueKind.String ? v.GetString()! : v.S("AssetPathName");
            if (path is not ("" or "None")) return path;
        }
        return null;
    }
}
