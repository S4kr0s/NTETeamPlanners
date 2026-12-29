using System.Net;
using System.Security.Cryptography;
using NtePlanner.Core.Data;

namespace NtePlanner.Tests;

public sealed class AppUpdateTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("nte-update-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    sealed class Server(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken cancel)
        {
            Asked.Add(r.RequestUri!.ToString());
            return Task.FromResult(files.TryGetValue(r.RequestUri.ToString(), out var f) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f) } : new(HttpStatusCode.NotFound));
        }
    }

    static readonly byte[] Setup = [1, 2, 3, 4];

    static Dictionary<string, byte[]> Release(string version, string at = AppUpdate.Home + "/releases/download/", string? hash = null)
    {
        var name = $"NTEPlanner-{version}-Setup.exe";
        return new()
        {
            [AppUpdate.Latest] = System.Text.Encoding.UTF8.GetBytes($$"""{"tag_name":"v{{version}}","assets":[{"name":"{{name}}","browser_download_url":"{{at}}s"},{"name":"{{name}}.sha256","browser_download_url":"{{at}}h"}]}"""),
            [at + "s"] = Setup, [at + "h"] = System.Text.Encoding.UTF8.GetBytes((hash ?? Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant()) + "  " + name),
        };
    }

    [Fact]
    public async Task Newer_release_is_fetched_once_and_old_setups_go()
    {
        var server = new Server(Release("1.10.0"));
        var update = new AppUpdate(new(server));
        var found = await update.FindAsync(new(1, 9, 0), default);
        Assert.Equal(new Version(1, 10, 0), found!.Version);
        File.WriteAllText(Path.Combine(folder, "NTEPlanner-1.9.0-Setup.exe"), "old");
        var file = await update.FetchAsync(found, folder, null, default);
        Assert.Equal(Setup, File.ReadAllBytes(file!));
        Assert.Equal([file!, file + ".sha256"], Directory.GetFiles(folder).Order());
        Assert.Equal((new Version(1, 10, 0), file!), AppUpdate.Loaded(folder, new(1, 9, 0)));
        Assert.Null(AppUpdate.Loaded(folder, new(1, 10, 0)));
        await update.FetchAsync(found, folder, null, default);
        Assert.Single(server.Asked, a => a.EndsWith("/s"));
        File.AppendAllText(file!, "x");
        Assert.Null(AppUpdate.Loaded(folder, new(1, 9, 0)));
    }

    [Theory]
    [InlineData("1.9.0", AppUpdate.Home + "/releases/download/")]
    [InlineData("1.8.5", AppUpdate.Home + "/releases/download/")]
    [InlineData("2.0.0", "https://elsewhere.test/")]
    public async Task Same_older_or_foreign_is_no_update(string version, string at) =>
        Assert.Null(await new AppUpdate(new(new Server(Release(version, at)))).FindAsync(new(1, 9, 0), default));

    [Fact]
    public async Task A_damaged_setup_is_thrown_away()
    {
        var update = new AppUpdate(new(new Server(Release("2.0.0", hash: new('0', 64)))));
        Assert.Null(await update.FetchAsync((await update.FindAsync(new(1, 0, 0), default))!, folder, null, default));
        Assert.Empty(Directory.GetFiles(folder));
    }
}
