using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NtePlanner.Core.Web;

/// <summary>
/// Loads pages with plain requests under our own name. Keeps the last answer on disk so an unchanged
/// page costs the site only a "304".
/// </summary>
public sealed class HttpPageLoader(HttpClient http, SiteGate gate, string? cacheFolder = null, TimeSpan? retryAfter = null) : IPageLoader
{
    const int Tries = 3;
    readonly TimeSpan retryAfter = retryAfter ?? TimeSpan.FromSeconds(4);

    sealed record Stored(string Url, string? ETag, DateTimeOffset? LastModified);

    public async Task<PageResult> LoadAsync(Uri url, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            TimeSpan wait;
            string problem;
            try
            {
                using var turn = await gate.EnterAsync(url, ct);
                if (turn is null) return new(url, PageStatus.Refused, Detail: "robots.txt");
                var stored = ReadStored(url);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd(SiteGate.UserAgent);
                request.Headers.Accept.ParseAdd("text/html, application/xml;q=0.9, */*;q=0.5");
                request.Headers.AcceptLanguage.ParseAdd("en");
                if (stored?.ETag is { } tag && EntityTagHeaderValue.TryParse(tag, out var parsed)) request.Headers.IfNoneMatch.Add(parsed);
                if (stored?.LastModified is { } date) request.Headers.IfModifiedSince = date;
                using var response = await http.SendAsync(request, ct);
                if (response.StatusCode == HttpStatusCode.NotModified && ReadBody(url) is { } old) return new(url, PageStatus.Ok, old, FromCache: true);
                var body = await response.Content.ReadAsStringAsync(ct);
                if (BotCheck.Is(body)) return new(url, PageStatus.NeedsUser, Detail: "bot check");
                if (response.IsSuccessStatusCode)
                {
                    Store(url, new(url.ToString(), response.Headers.ETag?.ToString(), response.Content.Headers.LastModified), body);
                    return new(response.RequestMessage?.RequestUri ?? url, PageStatus.Ok, body);
                }
                var code = (int)response.StatusCode;
                if (code is 404 or 410) return new(url, PageStatus.NotFound, Detail: $"{code}");
                if (code is 401 or 403 or 451) return new(url, PageStatus.Refused, Detail: $"{code}");
                if (code < 500 && code is not (408 or 429)) return new(url, PageStatus.Failed, Detail: $"{code}");
                wait = response.Headers.RetryAfter?.Delta ?? retryAfter * Math.Pow(3, attempt - 1);
                problem = $"{code}";
            }
            catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !ct.IsCancellationRequested)
            {
                wait = retryAfter * Math.Pow(3, attempt - 1);
                problem = e is OperationCanceledException ? "timeout" : e.Message;
            }
            if (attempt == Tries || wait > TimeSpan.FromMinutes(2)) return new(url, PageStatus.Failed, Detail: problem);
            await Task.Delay(wait, ct);
        }
    }

    string? PathOf(Uri url, string ending) => cacheFolder is null ? null
        : Path.Combine(cacheFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url.ToString())))[..32] + ending);

    Stored? ReadStored(Uri url)
    {
        try { return PathOf(url, ".json") is { } p && File.Exists(p) && File.Exists(PathOf(url, ".gz")) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(p)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    string? ReadBody(Uri url)
    {
        try
        {
            using var reader = new StreamReader(new GZipStream(File.OpenRead(PathOf(url, ".gz")!), CompressionMode.Decompress));
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Without the note the next try asks for the full page again.
            try { File.Delete(PathOf(url, ".json")!); } catch (IOException) { }
            return null;
        }
    }

    void Store(Uri url, Stored note, string body)
    {
        if (cacheFolder is null || note is { ETag: null, LastModified: null }) return;
        try
        {
            Directory.CreateDirectory(cacheFolder);
            File.Delete(PathOf(url, ".json")!);
            using (var writer = new StreamWriter(new GZipStream(File.Create(PathOf(url, ".gz")!), CompressionLevel.Optimal))) writer.Write(body);
            File.WriteAllText(PathOf(url, ".json")!, JsonSerializer.Serialize(note));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a cache */ }
    }
}
