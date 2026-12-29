using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>A value for a placeholder. Percent values are fractions.</summary>
readonly record struct Fill(double Low, double? High = null, bool Percent = false, Text? Text = null);

/// <summary>The game's texts in English and German: looks them up, removes markup, fills in numbers.</summary>
sealed partial class Texts
{
    readonly Dictionary<string, Dictionary<string, string>> _en, _de;
    readonly Dictionary<string, Text> _bySource = new(StringComparer.Ordinal);
    static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Set when a name had no English text. The Chinese texts can then help, see <see cref="AddChinese"/>.</summary>
    public bool NamesMissing { get; private set; }

    public Texts(byte[]? en, byte[]? de)
    {
        _en = Parse(en);
        _de = Parse(de);
    }

    static Dictionary<string, Dictionary<string, string>> Parse(byte[]? json)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (json is null) return result;
        using var doc = JsonDocument.Parse(json);
        foreach (var space in doc.RootElement.EnumerateObject())
        {
            if (space.Value.ValueKind != JsonValueKind.Object) continue;
            if (!result.TryGetValue(space.Name, out var keys)) result[space.Name] = keys = new(StringComparer.OrdinalIgnoreCase);
            foreach (var text in space.Value.EnumerateObject())
                if (text.Value.ValueKind == JsonValueKind.String) keys.TryAdd(text.Name, text.Value.GetString()!);
        }
        return result;
    }

    /// <summary>
    /// The data runs ahead of the translation: a new character's own name is still missing while the same Chinese
    /// word is already translated elsewhere, as the name of the person in the city. So look it up by the word.
    /// </summary>
    public void AddChinese(byte[]? chinese)
    {
        foreach (var (space, keys) in Parse(chinese))
            foreach (var (key, source) in keys)
                if (source.Length is > 1 and < 40 && Usable(_en, space, key) is { } en)
                    _bySource.TryAdd(source, new Text(en, Usable(_de, space, key)));
    }

    static string? Usable(Dictionary<string, Dictionary<string, string>> texts, string space, string key)
    {
        if (!texts.TryGetValue(space, out var keys) || !keys.TryGetValue(key, out var raw)) return null;
        var text = Clean(raw);
        return text == "" || Chinese().IsMatch(text) ? null : text;
    }

    public Text Get(JsonElement text)
    {
        if (text.ValueKind != JsonValueKind.Object) return Text.Empty;
        var key = text.S("Key");
        if (key == "")
        {
            var fixedText = Clean(text.S("CultureInvariantString"));
            return fixedText == "" || Chinese().IsMatch(fixedText) ? Text.Empty : new Text(fixedText);
        }
        var table = text.S("TableId");
        foreach (var space in (string[])[text.S("Namespace"), table[(table.LastIndexOf('.') + 1)..], ""])
            if (Usable(_en, space, key) is { } en) return new Text(en, Usable(_de, space, key));
        return Text.Empty;
    }

    /// <summary>A name is never empty: without a translation it falls back to the given id.</summary>
    public Text Name(JsonElement text, string fallback)
    {
        var found = Get(text);
        if (found.En != "") return found;
        var source = text.S("SourceString");
        if (_bySource.TryGetValue(source, out var same)) return same;
        // Some names are the same in every language, such as the arc "e8=Q#".
        if (Clean(source) is { Length: > 0 } plain && !Chinese().IsMatch(plain)) return new Text(plain);
        NamesMissing = true;
        return new Text(fallback);
    }

    public static string Clean(string raw)
    {
        // "<!>" marks notes of the developers.
        if (raw.StartsWith("<!>", StringComparison.Ordinal) || raw.StartsWith("<！>", StringComparison.Ordinal)) return "";
        var text = Tags().Replace(raw.Replace("\r\n", "\n"), "");
        return Spaces().Replace(text, " ").Trim();
    }

    /// <summary>Replaces {0}, {1} … A number without a known value becomes "?".</summary>
    public static Text Fill(Text text, IReadOnlyList<Fill> values, out bool complete)
    {
        var ok = true;
        var result = new Text(In(text.En, false), text.De is null ? null : In(text.De, true));
        complete = ok;
        return result;

        string In(string s, bool german) => Placeholder().Replace(s, m =>
        {
            if (!int.TryParse(m.Groups[1].Value, out var i) || i >= values.Count) { ok = false; return "?"; }
            var v = values[i];
            if (v.Text is not null) return v.Text.In(german ? "de" : "en");
            var rest = s.AsSpan(m.Index + m.Length).TrimStart();
            var sign = v.Percent && (rest.IsEmpty || rest[0] != '%') ? (german ? " %" : "%") : "";
            return (v.High is { } high && high != v.Low ? $"{Number(v.Low, v.Percent, german)}–{Number(high, v.Percent, german)}" : Number(v.Low, v.Percent, german)) + sign;
        });
    }

    static string Number(double value, bool percent, bool german) =>
        Math.Round(percent ? value * 100 : value, 4).ToString("#,0.####", german ? German : CultureInfo.InvariantCulture);

    [GeneratedRegex(@"</?[A-Za-z!][^<>]*>|</>")] private static partial Regex Tags();
    [GeneratedRegex(@"[ \t]{2,}")] private static partial Regex Spaces();
    [GeneratedRegex(@"\{(\w+)\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"[\u3400-\u9FFF\uF900-\uFAFF]")] internal static partial Regex Chinese();
}
