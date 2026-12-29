using System.Globalization;

namespace NtePlanner.Core.Web;

/// <summary>One site's robots.txt, as far as it concerns us.</summary>
public sealed class Robots
{
    readonly List<(string Path, bool Allow)> rules = [];

    public TimeSpan? CrawlDelay { get; private set; }
    public List<Uri> Sitemaps { get; } = [];

    public static Robots Parse(string text, string agent = "game-data-client")
    {
        var groups = new List<(List<string> Agents, List<(string Key, string Value)> Lines)>();
        var result = new Robots();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#')[0].Trim();
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim().ToLowerInvariant();
            var value = line[(colon + 1)..].Trim();
            if (key == "sitemap")
            {
                if (Uri.TryCreate(value, UriKind.Absolute, out var map)) result.Sitemaps.Add(map);
            }
            else if (key == "user-agent")
            {
                if (groups.Count == 0 || groups[^1].Lines.Count > 0) groups.Add(([], []));
                groups[^1].Agents.Add(value.ToLowerInvariant());
            }
            else if (groups.Count > 0) groups[^1].Lines.Add((key, value));
        }
        var mine = groups.Where(g => g.Agents.Any(a => a.Length > 0 && a != "*" && agent.Contains(a))).ToList();
        if (mine.Count == 0) mine = groups.Where(g => g.Agents.Contains("*")).ToList();
        foreach (var (key, value) in mine.SelectMany(g => g.Lines))
        {
            if (key is "allow" or "disallow" && value.Length > 0) result.rules.Add((value, key == "allow"));
            if (key == "crawl-delay" && double.TryParse(value, CultureInfo.InvariantCulture, out var s) && s is >= 0 and < 3600)
                result.CrawlDelay = TimeSpan.FromSeconds(s);
        }
        return result;
    }

    /// <summary>The longest matching rule wins, "allow" on a tie.</summary>
    public bool Allows(Uri url)
    {
        var best = rules.Where(r => Matches(url.PathAndQuery, r.Path))
            .OrderByDescending(r => r.Path.Length).ThenByDescending(r => r.Allow).FirstOrDefault();
        return best.Path is null || best.Allow;
    }

    static bool Matches(string path, string rule)
    {
        var whole = rule.EndsWith('$');
        var parts = (whole ? rule[..^1] : rule).Split('*');
        if (!path.StartsWith(parts[0], StringComparison.Ordinal)) return false;
        var at = parts[0].Length;
        for (var i = 1; i < parts.Length; i++)
        {
            var last = whole && i == parts.Length - 1;
            var next = last ? (path.EndsWith(parts[i], StringComparison.Ordinal) ? path.Length - parts[i].Length : -1) : path.IndexOf(parts[i], at, StringComparison.Ordinal);
            if (next < at) return false;
            at = next + parts[i].Length;
        }
        return !whole || at == path.Length;
    }
}
