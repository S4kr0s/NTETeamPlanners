using System.Collections.Concurrent;
using System.Net;

namespace NtePlanner.Core.Web;

/// <summary>
/// The manners towards every site, shared by all loaders: robots.txt first, one request at a time,
/// and a pause between two requests (the longer of ours and the site's own crawl delay).
/// </summary>
public sealed class SiteGate(HttpClient http, TimeSpan? pause = null)
{
    public const string UserAgent = "game-data-client/1.0";

    readonly TimeSpan pause = pause ?? TimeSpan.FromSeconds(1.5);
    readonly ConcurrentDictionary<string, Site> sites = new(StringComparer.OrdinalIgnoreCase);

    sealed class Site
    {
        public readonly SemaphoreSlim Turn = new(1, 1);
        public Robots? Robots;
        public DateTime Next;
    }

    /// <summary>Waits for this site's turn. Null if robots.txt does not allow the page. Dispose to end the turn.</summary>
    public async Task<IDisposable?> EnterAsync(Uri url, CancellationToken ct)
    {
        var site = sites.GetOrAdd(Key(url), _ => new Site());
        await site.Turn.WaitAsync(ct);
        try
        {
            var robots = await RobotsAsync(site, url, ct);
            if (!robots.Allows(url))
            {
                site.Turn.Release();
                return null;
            }
            await PauseAsync(site, ct);
            return new Turn(() =>
            {
                site.Next = DateTime.UtcNow + (robots.CrawlDelay > pause ? robots.CrawlDelay.Value : pause);
                site.Turn.Release();
            });
        }
        catch
        {
            site.Turn.Release();
            throw;
        }
    }

    public async Task<Robots> RobotsAsync(Uri url, CancellationToken ct)
    {
        var site = sites.GetOrAdd(Key(url), _ => new Site());
        await site.Turn.WaitAsync(ct);
        try { return await RobotsAsync(site, url, ct); }
        finally { site.Turn.Release(); }
    }

    async Task<Robots> RobotsAsync(Site site, Uri url, CancellationToken ct)
    {
        if (site.Robots is { } known) return known;
        await PauseAsync(site, ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, "/robots.txt"));
        request.Headers.UserAgent.ParseAdd(UserAgent);
        using var response = await http.SendAsync(request, ct);
        // No robots.txt means no rules. A server error means we do not know them, so we stay away.
        if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new HttpRequestException($"robots.txt: {(int)response.StatusCode}", null, response.StatusCode);
        site.Robots = Robots.Parse(response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : "");
        site.Next = DateTime.UtcNow + (site.Robots.CrawlDelay > pause ? site.Robots.CrawlDelay.Value : pause);
        return site.Robots;
    }

    static async Task PauseAsync(Site site, CancellationToken ct)
    {
        var wait = site.Next - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
    }

    static string Key(Uri url) => url.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? url.Host[4..] : url.Host;

    sealed class Turn(Action end) : IDisposable
    {
        Action? end = end;
        public void Dispose() => Interlocked.Exchange(ref end, null)?.Invoke();
    }
}
