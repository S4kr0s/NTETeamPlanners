using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using NtePlanner.Core.Model;
using NtePlanner.Core.Web;

namespace NtePlanner.Core.Data;

/// <summary>
/// All data of the app in one folder. Files are replaced as a whole. A file that cannot be read is set aside as
/// ".broken" and counts as missing, so the app always starts.
/// </summary>
public sealed class DataStore(string folder)
{
    const int KeptAccounts = 20;

    public static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new IgnoreCaseDictionaries() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        IgnoreReadOnlyProperties = true,
    };

    readonly Lock _lock = new();

    public string Folder { get; } = Directory.CreateDirectory(folder).FullName;
    public string IconFolder => Path.Combine(Folder, "icons");
    public string FileListPath => Path.Combine(Folder, "files.txt");
    string AccountFolder => Path.Combine(Folder, "accounts");
    string FilePath(string name) => Path.Combine(Folder, name);

    /// <summary>Null if there is none yet, or one of another app version whose shape no longer fits. It can be of an older format; <see cref="CatalogUpdater"/> then rebuilds it.</summary>
    public Catalog? LoadCatalog(DateTime? now = null)
    {
        var catalog = Load<Catalog>("catalog.json");
        if (catalog is null || catalog.Format is < Catalog.OldestUsableFormat or > Catalog.CurrentFormat) return null;
        var time = now ?? DateTime.UtcNow;
        foreach (var characters in (Dictionary<string, Character>[])[catalog.Characters, catalog.OtherForms])
            foreach (var (id, c) in characters.Where(c => !c.Value.Released && c.Value.ReleasesAt <= time).ToList())
                characters[id] = c with { Released = true };
        return catalog;
    }

    public void SaveCatalog(Catalog catalog) => Save("catalog.json", catalog);

    public UserData LoadUserData() => Load<UserData>("userdata.json") ?? new UserData();
    public void SaveUserData(UserData data) => Save("userdata.json", data);
    /// <summary>Builds and teams from the websites, and how each site went last time.</summary>
    public WebBuilds LoadWeb() => Load<WebBuilds>("web.json") ?? new();
    public void SaveWeb(WebBuilds web) => Save("web.json", web);

    /// <summary>The newest scan. If its file is broken, the newest readable older one.</summary>
    public Account? LoadAccount()
    {
        if (Load<Account>("account.json") is { } account) return account;
        foreach (var file in AccountFiles().Reverse())
            if (LoadPath<Account>(file) is { } older) return older;
        return null;
    }

    public void SaveAccount(Account account)
    {
        lock (_lock)
        {
            var name = $"{account.ScannedAt.ToUniversalTime():yyyyMMdd-HHmmss-fff}.json";
            Save(Path.Combine("accounts", name), account);
            Save("account.json", account);
            foreach (var old in AccountFiles().SkipLast(KeptAccounts)) File.Delete(old);
        }
    }

    /// <summary>Times of the kept scans, newest first, for <see cref="LoadAccountFrom"/>.</summary>
    public List<string> AccountHistory() => [.. AccountFiles().Reverse().Select(f => Path.GetFileNameWithoutExtension(f))];
    public Account? LoadAccountFrom(string history) => LoadPath<Account>(Path.Combine(AccountFolder, Path.GetFileName(history) + ".json"));

    IEnumerable<string> AccountFiles() => Directory.Exists(AccountFolder)
        ? Directory.GetFiles(AccountFolder, "*.json").Order(StringComparer.Ordinal) : [];

    T? Load<T>(string name) where T : class => LoadPath<T>(FilePath(name));

    T? LoadPath<T>(string path) where T : class
    {
        lock (_lock)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (var stream = File.OpenRead(path))
                    if (JsonSerializer.Deserialize<T>(stream, Options) is { } value) return value;
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { }
            File.Move(path, path + ".broken", true);
            return null;
        }
    }

    void Save<T>(string name, T value)
    {
        lock (_lock) Files.Write(FilePath(name), stream => JsonSerializer.Serialize(stream, value, Options));
    }

    /// <summary>Ids are compared without case, also after loading.</summary>
    sealed class IgnoreCaseDictionaries : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>) && type.GetGenericArguments()[0] == typeof(string);
        public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Of<>).MakeGenericType(type.GetGenericArguments()[1]))!;

        sealed class Of<T> : JsonConverter<Dictionary<string, T>>
        {
            public override Dictionary<string, T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
                var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var key = reader.GetString()!;
                    reader.Read();
                    result[key] = JsonSerializer.Deserialize<T>(ref reader, options)!;
                }
                return result;
            }

            public override void Write(Utf8JsonWriter writer, Dictionary<string, T> value, JsonSerializerOptions options)
            {
                writer.WriteStartObject();
                foreach (var (key, item) in value)
                {
                    writer.WritePropertyName(key);
                    JsonSerializer.Serialize(writer, item, options);
                }
                writer.WriteEndObject();
            }
        }
    }
}
