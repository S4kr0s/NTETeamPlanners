using System.Security.Cryptography;
using System.Text.Json;

namespace NtePlanner.Core.Data;

public sealed record AppRelease(Version Version, string Setup, string Hash);

/// <summary>Looks for a newer version of this app among its GitHub releases and fetches the setup.</summary>
/// <param name="trusted">Files are only taken from addresses that begin like this.</param>
public sealed class AppUpdate(HttpClient http, string latest = AppUpdate.Latest, string trusted = AppUpdate.Home + "/releases/download/")
{
    public const string Home = "https://github.com/S4kr0s/NTETeamPlanners";
    public const string Latest = "https://api.github.com/repos/S4kr0s/NTETeamPlanners/releases/latest";

    public static string SetupName(Version v) => $"NTEPlanner-{v}-Setup.exe";

    /// <summary>The newest release if it is newer than <paramref name="current"/> and complete, else null. Throws if GitHub cannot be reached.</summary>
    public async Task<AppRelease?> FindAsync(Version current, CancellationToken cancel)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, latest);
        ask.Headers.UserAgent.ParseAdd("NTEPlanner");
        using var answer = await http.SendAsync(ask, cancel);
        answer.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(cancel));
        if (!Version.TryParse(json.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || version <= current) return null;
        string? File(string name) => json.RootElement.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == name)
            .Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault(u => u?.StartsWith(trusted, StringComparison.Ordinal) == true);
        return File(SetupName(version)) is { } setup && File(SetupName(version) + ".sha256") is { } hash ? new(version, setup, hash) : null;
    }

    /// <summary>The checked setup on disk. One that is already there is not loaded again. Null if what came is not what the release says.</summary>
    public async Task<string?> FetchAsync(AppRelease release, string folder, IProgress<double>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, SetupName(release.Version));
        foreach (var old in Directory.EnumerateFiles(folder).Where(f => f != file && f != file + ".sha256")) try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var wanted = (await http.GetStringAsync(release.Hash, cancel)).Split(' ', '\r', '\n')[0];
        if (File.Exists(file) && await Matches(file, wanted, cancel)) return file;
        var part = file + ".part";
        using (var answer = await http.GetAsync(release.Setup, HttpCompletionOption.ResponseHeadersRead, cancel))
        {
            answer.EnsureSuccessStatusCode();
            var all = answer.Content.Headers.ContentLength ?? 0;
            await using var from = await answer.Content.ReadAsStreamAsync(cancel);
            await using var to = File.Create(part);
            var buffer = new byte[1 << 17];
            long done = 0;
            for (int n; (n = await from.ReadAsync(buffer, cancel)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, n), cancel);
                done += n;
                if (all > 0) progress?.Report((double)done / all);
            }
        }
        if (!await Matches(part, wanted, cancel)) { File.Delete(part); return null; }
        File.Move(part, file, true);
        await File.WriteAllTextAsync(file + ".sha256", wanted, cancel);
        return file;
    }

    /// <summary>A setup from an earlier run that is newer than this app and still what the release said.</summary>
    public static (Version Version, string File)? Loaded(string folder, Version current)
    {
        try
        {
            foreach (var hash in Directory.Exists(folder) ? Directory.GetFiles(folder, "NTEPlanner-*-Setup.exe.sha256") : [])
            {
                var file = hash[..^".sha256".Length];
                if (!Version.TryParse(Path.GetFileName(file)["NTEPlanner-".Length..^"-Setup.exe".Length], out var version) || version <= current || !File.Exists(file)) continue;
                using var s = File.OpenRead(file);
                if (Convert.ToHexString(SHA256.HashData(s)).Equals(File.ReadAllText(hash), StringComparison.OrdinalIgnoreCase)) return (version, file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    static async Task<bool> Matches(string file, string wanted, CancellationToken cancel)
    {
        await using var s = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(s, cancel)).Equals(wanted, StringComparison.OrdinalIgnoreCase);
    }
}
