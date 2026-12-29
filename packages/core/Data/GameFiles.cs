using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NtePlanner.Core.Data;

/// <summary>Where the game's data files come from. Paths are relative to the root of the data repository.</summary>
public interface IGameFiles
{
    /// <summary>Null if the file does not exist.</summary>
    Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default);
    /// <summary>All file paths, or an empty list if the source cannot list them right now.</summary>
    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancel = default);
}

public sealed record SourceSettings
{
    public string FilesUrl { get; init; } = "https://raw.githubusercontent.com/Waifus-Grace/NTE_Assets";
    public string ApiUrl { get; init; } = "https://api.github.com/repos/Waifus-Grace/NTE_Assets";
    public string Branch { get; init; } = "main";
}

public static class Http
{
    public const string UserAgent = "game-data-client";

    /// <summary>A client as this app needs it. The text files are large and shrink to a fifth when compressed.</summary>
    public static HttpClient Create() => new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>Null for "not found". Tries again when the line or the server fails.</summary>
    internal static async Task<byte[]?> GetAsync(HttpClient http, string url, CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, null));
                using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (attempt < 3 && !cancel.IsCancellationRequested && Temporary(e))
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancel).ConfigureAwait(false);
            }
        }
    }

    static bool Temporary(Exception e) => e switch
    {
        HttpRequestException { StatusCode: null } or IOException or TaskCanceledException => true,
        HttpRequestException { StatusCode: var code } => (int)code! >= 500,
        _ => false,
    };
}

/// <summary>Files of one revision of the repository on GitHub.</summary>
/// <param name="revision">Empty when the commit is not known, as in <see cref="Model.Catalog.SourceRevision"/>: then the newest state of the branch.</param>
public sealed class GitHubFiles(HttpClient http, SourceSettings settings, string revision, string? listCache = null) : IGameFiles
{
    readonly string _revision = revision == "" ? settings.Branch : revision;
    readonly SemaphoreSlim _listing = new(1);
    IReadOnlyList<string>? _list;

    public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default) =>
        Http.GetAsync(http, $"{settings.FilesUrl}/{_revision}/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}", cancel);

    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken cancel = default)
    {
        await _listing.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (_list is not null) return _list;
            // The first line names the revision. A list of another revision is only used when there is no newer one.
            string[]? cached = listCache is not null && File.Exists(listCache) ? await File.ReadAllLinesAsync(listCache, cancel).ConfigureAwait(false) : null;
            if (cached is { Length: > 1 } && cached[0] == _revision && _revision != settings.Branch) return _list = cached[1..];
            try
            {
                var paths = await TreeAsync("", _revision, cancel).ConfigureAwait(false);
                if (paths.Count == 0) throw new JsonException("empty file list");
                if (listCache is not null) Files.Write(listCache, stream =>
                {
                    using var writer = new StreamWriter(stream, leaveOpen: true);
                    writer.WriteLine(_revision);
                    foreach (var path in paths) writer.WriteLine(path);
                });
                return _list = paths;
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException or KeyNotFoundException or InvalidOperationException)
            {
                return _list = cached is { Length: > 1 } ? cached[1..] : [];
            }
        }
        finally { _listing.Release(); }
    }

    async Task<List<string>> TreeAsync(string prefix, string tree, CancellationToken cancel)
    {
        var all = await GetTree(tree, true, cancel).ConfigureAwait(false);
        var paths = new List<string>();
        if (!all.GetProperty("truncated").GetBoolean())
        {
            foreach (var e in all.GetProperty("tree").EnumerateArray())
                if (e.GetProperty("type").GetString() == "blob") paths.Add(prefix + e.GetProperty("path").GetString());
            return paths;
        }
        // Too many files for one answer: ask folder by folder.
        var level = await GetTree(tree, false, cancel).ConfigureAwait(false);
        foreach (var e in level.GetProperty("tree").EnumerateArray())
        {
            var path = prefix + e.GetProperty("path").GetString();
            if (e.GetProperty("type").GetString() == "blob") paths.Add(path);
            else if (e.GetProperty("type").GetString() == "tree") paths.AddRange(await TreeAsync(path + "/", e.GetProperty("sha").GetString()!, cancel).ConfigureAwait(false));
        }
        return paths;
    }

    async Task<JsonElement> GetTree(string tree, bool recursive, CancellationToken cancel)
    {
        var bytes = await Http.GetAsync(http, $"{settings.ApiUrl}/git/trees/{tree}{(recursive ? "?recursive=1" : "")}", cancel).ConfigureAwait(false)
            ?? throw new HttpRequestException("file list not found");
        using var doc = JsonDocument.Parse(bytes);
        return doc.RootElement.Clone();
    }
}

/// <summary>A copy of the repository, or of a part of it, on disk.</summary>
public sealed class FolderFiles(string root) : IGameFiles
{
    public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default)
    {
        var file = Path.Combine(root, path);
        return File.Exists(file) ? await File.ReadAllBytesAsync(file, cancel).ConfigureAwait(false) : null;
    }

    public Task<IReadOnlyList<string>> ListAsync(CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>(
        [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal)]);
}

/// <summary>Keeps every file it reads on disk, so that repeated builds of one revision need no network.</summary>
public sealed class CachedFiles(IGameFiles source, string folder) : IGameFiles
{
    readonly ConcurrentDictionary<string, byte> _missing = new();

    public async Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default)
    {
        var file = Path.Combine(folder, path);
        if (File.Exists(file)) return await File.ReadAllBytesAsync(file, cancel).ConfigureAwait(false);
        if (_missing.ContainsKey(path)) return null;
        var bytes = await source.ReadAsync(path, cancel).ConfigureAwait(false);
        if (bytes is null) _missing[path] = 0;
        else Files.Write(file, stream => stream.Write(bytes));
        return bytes;
    }

    public Task<IReadOnlyList<string>> ListAsync(CancellationToken cancel = default) => source.ListAsync(cancel);
}

public static class Files
{
    /// <summary>Writes to a temporary file first, so a crash or a full disk never leaves half a file.</summary>
    public static void Write(string path, Action<Stream> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                write(stream);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        catch
        {
            try { File.Delete(temp); } catch (IOException) { }
            throw;
        }
    }
}
