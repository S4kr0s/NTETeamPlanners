using System.Globalization;
using System.Text;

namespace NtePlanner.Core.Web;

/// <summary>One word of a text in comparable form, with the signs that stood before it.</summary>
public readonly record struct Word(string Text, string Gap);

public static class Words
{
    // Different spellings of the same thing in English guides. Applied to names and texts alike.
    static readonly Dictionary<string, string> Same = new()
    {
        ["damage"] = "dmg", ["attack"] = "atk", ["defense"] = "def", ["defence"] = "def", ["critical"] = "crit", ["chance"] = "rate",
        ["health"] = "hp", ["percent"] = "%", ["substat"] = "sub stat", ["substats"] = "sub stat", ["mainstat"] = "main stat", ["mainstats"] = "main stat",
        ["stats"] = "stat", ["subdps"] = "sub dps", ["bis"] = "best", ["ult"] = "ultimate", ["dupes"] = "awakening", ["awakenings"] = "awakening",
    };

    public static List<Word> Of(string text)
    {
        var words = new List<Word>();
        var gap = new StringBuilder();
        var word = new StringBuilder();
        var plain = text.Normalize(NormalizationForm.FormD);
        for (var i = 0; i <= plain.Length; i++)
        {
            var c = i < plain.Length ? plain[i] : ' ';
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '‘' or '`') continue;
            if (char.IsLetterOrDigit(c) || c == '.' && word.Length > 0 && char.IsDigit(word[^1]) && i + 1 < plain.Length && char.IsDigit(plain[i + 1]))
            {
                word.Append(char.ToLowerInvariant(c));
                continue;
            }
            if (word.Length > 0) Add(word.ToString());
            if (c == '%') Add("%");
            else if (!char.IsWhiteSpace(c)) gap.Append(c);
        }
        return words;

        void Add(string w)
        {
            foreach (var part in Same.GetValueOrDefault(w, w).Split(' '))
            {
                words.Add(new(part, gap.ToString()));
                gap.Clear();
            }
            word.Clear();
        }
    }

    public static string Key(string text) => string.Join(' ', Of(text).Select(w => w.Text));

    /// <summary>Number of single-letter changes between two texts, or more than <paramref name="limit"/>.</summary>
    public static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var up = row[j];
                row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                corner = up;
            }
        }
        return row[b.Length];
    }
}
