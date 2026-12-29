using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

public sealed class StoreTests : IDisposable
{
    static readonly SourceSettings Settings = new() { FilesUrl = "https://raw.test", ApiUrl = "https://api.test" };
    readonly string _folder = Directory.CreateTempSubdirectory("nteplanner-test-").FullName;
    readonly DataStore _store;
    readonly FakeGame _game = FakeGame.New();
    readonly FakeGitHub _hub;
    readonly CatalogUpdater _updater;

    public StoreTests()
    {
        _store = new DataStore(_folder);
        _hub = new FakeGitHub(_game);
        _updater = new CatalogUpdater(new HttpClient(_hub), _store, Settings);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public async Task Catalog_survives_saving_with_ids_in_any_case()
    {
        var c = await _game.Build();
        _store.SaveCatalog(c);
        var loaded = _store.LoadCatalog()!;
        Assert.Equal(c.Characters["10"].Ascensions[1].Cost, loaded.Characters["10"].Ascensions[1].Cost);
        Assert.Equal("Fons", loaded.Items["FONS"].Id);
        Assert.True(loaded.GameBuilds[0].SkillLevels.ContainsKey("a_hit"));
        Assert.Equal(c.Gear["Bar_orange"].Shape, loaded.Gear["bar_orange"].Shape);
        Assert.False(loaded.Characters["20"].Released);
        Assert.True(_store.LoadCatalog(new DateTime(2028, 1, 1))!.Characters["20"].Released);
        Assert.DoesNotContain(Directory.GetFiles(_folder), f => f.EndsWith(".tmp"));
    }

    [Fact]
    public void A_broken_file_is_set_aside()
    {
        File.WriteAllText(Path.Combine(_folder, "userdata.json"), "{ \"SavedBuilds\": [");
        Assert.Empty(_store.LoadUserData().SavedBuilds);
        Assert.True(File.Exists(Path.Combine(_folder, "userdata.json.broken")));
        File.WriteAllText(Path.Combine(_folder, "catalog.json"), "null");
        Assert.Null(_store.LoadCatalog());
    }

    [Fact]
    public void Keeps_twenty_scans_and_falls_back_to_the_last_good_one()
    {
        for (var i = 0; i < 25; i++) _store.SaveAccount(new Account { ScannedAt = new DateTime(2026, 1, 1, 0, i, 0, DateTimeKind.Utc) });
        Assert.Equal(20, _store.AccountHistory().Count);
        Assert.Equal(24, _store.LoadAccount()!.ScannedAt.Minute);
        File.WriteAllText(Path.Combine(_folder, "account.json"), "");
        Assert.Equal(24, _store.LoadAccount()!.ScannedAt.Minute);
        Assert.Equal(5, _store.LoadAccountFrom(_store.AccountHistory()[^1])!.ScannedAt.Minute);
    }

    [Fact]
    public async Task Updates_only_when_something_changed()
    {
        Assert.Equal(UpdateOutcome.Updated, (await _updater.UpdateAsync()).Outcome);
        Assert.Equal(("1.0", "c1"), (_store.LoadCatalog()!.GameVersion, _store.LoadCatalog()!.SourceRevision));
        _hub.Requests.Clear();
        Assert.Equal(UpdateOutcome.UpToDate, (await _updater.UpdateAsync()).Outcome);
        Assert.Equal(2, _hub.Requests.Count);
        _hub.Commit = "c2";
        Assert.Equal(UpdateOutcome.Updated, (await _updater.UpdateAsync()).Outcome);
    }

    [Fact]
    public async Task Without_the_api_the_version_decides()
    {
        _hub.ApiLimited = true;
        Assert.Equal(UpdateOutcome.Updated, (await _updater.UpdateAsync()).Outcome);
        Assert.Equal(UpdateOutcome.UpToDate, (await _updater.UpdateAsync()).Outcome);
        _hub.Version = "1.1";
        Assert.Equal(UpdateOutcome.Updated, (await _updater.UpdateAsync()).Outcome);
        Assert.Equal("1.1", _store.LoadCatalog()!.GameVersion);
    }

    [Fact]
    public async Task A_poor_new_catalog_is_refused_and_no_connection_keeps_the_old_one()
    {
        await _updater.UpdateAsync();
        _hub.Commit = "c2";
        _game.Files.Remove("DataTable/Inventory/DT_ItemConfig.json");
        var refused = await _updater.UpdateAsync();
        Assert.Equal(UpdateOutcome.Refused, refused.Outcome);
        Assert.Contains("items", refused.Detail);
        Assert.Equal("c1", refused.Catalog!.SourceRevision);
        Assert.Equal("c1", _store.LoadCatalog()!.SourceRevision);
        _hub.Offline = true;
        var offline = await _updater.UpdateAsync();
        Assert.Equal((UpdateOutcome.Offline, "c1"), (offline.Outcome, offline.Catalog!.SourceRevision));
    }

    [Fact]
    public async Task Icons_ignore_case_and_load_once()
    {
        _game.Files["UI_Icon/item/ABC.png"] = "png";
        var icons = new IconStore(_game, _store.IconFolder);
        var file = await icons.GetAsync("/Game/UI/UI_Icon/Item/abc.abc");
        Assert.Equal("png", File.ReadAllText(file!));
        var reads = _game.Reads;
        Assert.Equal(file, await icons.GetAsync("/Game/UI/UI_Icon/Item/abc.abc"));
        Assert.Equal(file, await new IconStore(_game, _store.IconFolder).GetAsync("/Game/UI/UI_Icon/Item/abc.abc"));
        Assert.Null(await icons.GetAsync("/Game/UI/UI_Icon/Item/none.none"));
        Assert.Null(await icons.GetAsync("/Game/../../secret.x"));
        Assert.Null(await icons.GetAsync(null));
        Assert.Equal(reads, _game.Reads);
    }

    [Fact]
    public async Task Seed_fills_an_empty_store_only()
    {
        await _updater.UpdateAsync();
        _game.Files["UI_Icon/Face.png"] = "png";
        var icons = new IconStore(_game, _store.IconFolder);
        var missing = await Seed.LoadIconsAsync(_store.LoadCatalog()!, icons);
        Assert.DoesNotContain("/Game/UI/UI_Icon/Face.Face", missing);
        _store.SaveAccount(new Account());
        var zip = Path.Combine(_folder, "seed.zip");
        Seed.Pack(_store, zip);
        var other = new DataStore(Path.Combine(_folder, "other"));
        using (var stream = File.OpenRead(zip)) Seed.Unpack(stream, other);
        Assert.Equal("c1", other.LoadCatalog()!.SourceRevision);
        Assert.Null(other.LoadAccount());
        Assert.Single(Directory.GetFiles(other.IconFolder));
    }
}
