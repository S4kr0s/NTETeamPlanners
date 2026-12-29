using System.Collections.Concurrent;

namespace NtePlanner.Core.Data;

/// <summary>Gives the picture file for a path from the catalog. Every picture is downloaded once, when it is first needed.</summary>
public sealed class IconStore
{
    readonly IGameFiles _files;
    readonly string _folder;
    readonly SemaphoreSlim _downloads = new(8);
    readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _icons = new(StringComparer.OrdinalIgnoreCase);
    readonly Lazy<Task<Dictionary<string, string>>> _paths;

    public IconStore(IGameFiles files, string folder)
    {
        _files = files;
        _folder = folder;
        _paths = new(async () =>
        {
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in await files.ListAsync().ConfigureAwait(false))
                if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) paths.TryAdd(path, path);
            return paths;
        });
    }

    /// <summary>Path of a PNG on disk, or null if there is none. A failed one is tried again after the next start.</summary>
    public Task<string?> GetAsync(string? assetPath) => string.IsNullOrEmpty(assetPath)
        ? Task.FromResult<string?>(null)
        : _icons.GetOrAdd(assetPath, path => new(() => LoadAsync(path))).Value;

    async Task<string?> LoadAsync(string assetPath)
    {
        var candidates = Candidates(assetPath);
        if (candidates.Count == 0) return null;
        var file = Path.Combine(_folder, FileName(candidates[0]));
        if (File.Exists(file)) return file;
        await _downloads.WaitAsync().ConfigureAwait(false);
        try
        {
            var paths = await _paths.Value.ConfigureAwait(false);
            foreach (var candidate in candidates)
            {
                // Folders and names differ in letter case between the tables and the repository.
                if (paths.Count > 0 && !paths.ContainsKey(candidate)) continue;
                if (await _files.ReadAsync(paths.GetValueOrDefault(candidate, candidate)).ConfigureAwait(false) is not { Length: > 0 } bytes) continue;
                Files.Write(file, stream => stream.Write(bytes));
                return file;
            }
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException) { return null; }
        finally { _downloads.Release(); }
    }

    /// <summary>"/Game/UI/UI_Icon/Item/x.x" is "UI_Icon/Item/x.png" in the repository.</summary>
    internal static List<string> Candidates(string assetPath)
    {
        var path = assetPath.Replace('\\', '/').TrimStart('/');
        var slash = path.LastIndexOf('/');
        var dot = path.IndexOf('.', slash + 1);
        if (dot > 0) path = path[..dot];
        if (path.Split('/').Any(p => p is "" or "." or "..")) return [];
        var result = new List<string>();
        foreach (var root in (string[])["Game/UI/", "Game/", ""])
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) result.Add(path[root.Length..] + ".png");
        return result;
    }

    /// <summary>One flat folder with lower case names, the same on every file system.</summary>
    internal static string FileName(string repositoryPath) => string.Concat(repositoryPath.ToLowerInvariant().Replace('/', '~').Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or '?' or '*' ? '_' : c));
}
