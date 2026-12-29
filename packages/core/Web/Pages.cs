namespace NtePlanner.Core.Web;

public enum PageStatus
{
    Ok,
    /// <summary>The site shows a check that needs a person. The app shows the page, nobody answers it for the user.</summary>
    NeedsUser,
    /// <summary>robots.txt or the site itself says no. The app only links to it.</summary>
    Refused,
    NotFound,
    Failed,
}

public sealed record PageResult(Uri Url, PageStatus Status, string Html = "", string? Detail = null, bool FromCache = false);

public interface IPageLoader
{
    Task<PageResult> LoadAsync(Uri url, CancellationToken ct);
}

public static class BotCheck
{
    static readonly string[] Titles = ["just a moment", "attention required", "one moment, please", "verify you are human", "checking your browser", "access denied"];

    /// <summary>True if the page is a "are you a person" page instead of the content.</summary>
    public static bool Is(string html)
    {
        var start = html.IndexOf("<title", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return false;
        start = html.IndexOf('>', start) + 1;
        var end = html.IndexOf("</title", start, StringComparison.OrdinalIgnoreCase);
        var title = end > start ? html[start..end] : "";
        return Titles.Any(t => title.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
}
