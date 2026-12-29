using System.Globalization;
using NtePlanner.Core.Model;

namespace NtePlanner.App.Ui;

/// <summary>Texts in both languages, written where they are used: L.T("Characters", "Charaktere").</summary>
public static class L
{
    public static string Language { get; private set; } = "en";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

    public static void Set(string language)
    {
        Language = language == "de" ? "de" : "en";
        Culture = CultureInfo.GetCultureInfo(Language == "de" ? "de-DE" : "en-US");
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Culture;
    }

    public static string T(string en, string de) => Language == "de" ? de : en;
    public static string T(Text? t) => t?.In(Language) ?? "";
    public static string N(long n) => n.ToString("N0", Culture);
    /// <summary>Short for tight places: 1.2M, 340k.</summary>
    public static string Short(long n) => n switch
    {
        >= 10_000_000 => (n / 1e6).ToString("0", Culture) + "M",
        >= 1_000_000 => (n / 1e6).ToString("0.#", Culture) + "M",
        >= 100_000 => (n / 1e3).ToString("0", Culture) + "k",
        >= 10_000 => (n / 1e3).ToString("0.#", Culture) + "k",
        _ => N(n),
    };

    public static string Ago(DateTime utc)
    {
        if (utc == default) return "";
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 2 ? T("just now", "gerade eben")
            : d.TotalHours < 1 ? T($"{(int)d.TotalMinutes} min ago", $"vor {(int)d.TotalMinutes} Min.")
            : d.TotalDays < 1 ? T($"{(int)d.TotalHours} h ago", $"vor {(int)d.TotalHours} Std.")
            : d.TotalDays < 14 ? T(d.TotalDays < 1.5 ? "yesterday" : $"{d.TotalDays:0} days ago", d.TotalDays < 1.5 ? "gestern" : $"vor {d.TotalDays:0} Tagen")
            : utc.ToLocalTime().ToString("d", Culture);
    }
}
