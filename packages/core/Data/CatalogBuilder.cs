using System.Text.Json;
using System.Text.RegularExpressions;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

/// <summary>
/// Builds the catalog from the game's data tables. Nothing here knows a character, element, stat or material:
/// everything follows from the ids and references in the tables. What is missing or has an unknown shape costs
/// only that piece and is noted in <see cref="Catalog.Warnings"/>.
/// </summary>
public sealed partial class CatalogBuilder
{
    const string Awaken = "DataTable/Character/Awaken/";
    const string English = "Localization/en/game.json", GermanTexts = "Localization/de/game.json", ChineseTexts = "Localization/zh-CN/game.json";

    static readonly string[] TablePaths =
    [
        "DataTable/Character/DT_Character.json",
        "DataTable/Character/DT_CharacterBreakthroughDataTable.json",
        "DataTable/Character/DT_CharacterUpgradeDataTable.json",
        "DataTable/Character/DT_CharacterAbilityConfig.json",
        "DataTable/Character/DT_CharacterAbilityCityGroupConfig.json",
        "DataTable/Character/CultivationGuide/DT_CultivationGuideData.json",
        "DataTable/Skill/DT_GameplayAbilityTipsData.json",
        "DataTable/Skill/DT_SkillDamageData.json",
        "DataTable/DT_CharacterElementTypeData.json",
        "DataTable/Reaction/DT_ReactionElementTypeData.json",
        "DataTable/DT_RoleLevel.json",
        "DataTable/Fork/DT_ForkItemData.json",
        "DataTable/Fork/DT_ForkTypeData.json",
        "DataTable/Fork/DT_ForkBreakthroughData.json",
        "DataTable/Fork/DT_ForkUpgradeData.json",
        "DataTable/Fork/DT_ForkUpgradeStarDataTable.json",
        "DataTable/Fork/CT_ForkBuff.json",
        "DataTable/PackData/ModifyData/DT_ForkModifyData.json",
        "DataTable/PackData/ModifyData/DT_AttributeStaticData.json",
        "DataTable/PackData/ModifyData/DT_EquipmentModifySlotsEffect.json",
        "DataTable/Equipment/DT_Equipment.json",
        "DataTable/Equipment/DT_EquipmentStrengthData.json",
        "DataTable/Equipment/DT_EquipmentSuitData.json",
        "DataTable/Equipment/DT_EquipmentShapeFeatureData.json",
        "DataTable/Equipment/DT_EquipmentPlanData.json",
        "DataTable/Equipment/DT_CharacterEquipmentSlotsData.json",
        "DataTable/Equipment/CT_EquipmentBaseAttribute.json",
        "DataTable/Inventory/DT_ItemConfig.json",
        "DataTable/Inventory/DT_CapitalItemConfig.json",
        "DataTable/Inventory/DT_ComposeItem.json",
        "DataTable/Drop/Client/ClientDropGroupDataTable.json",
        "DataTable/Drop/DropSequenceDataTable.json",
        "DataTable/Food/DT_FoodItemData.json",
        "DataTable/LacrimosaCollection/DT_LacrimosaCollectionData.json",
        "DataTable/LikeabilitySystem/DT_LikeabilityGiftData.json",
        "DataTable/LikeabilitySystem/DT_LikeabilityRoleData.json",
        "DataTable/Shop/GoodsDataTable.json",
        "DataTable/Shop/ShopDataTable.json",
        "DataTable/DT_OutputSourceRowData.json",
        "DataTable/DT_OutputDetailSource.json",
        "DataTable/CloneSystem/CloneSystemDataTable.json",
    ];

    readonly Dictionary<string, Table> _tables = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _loadWarnings = [];
    Texts _texts = new(null, null);
    DateTime _now;

    // State of one pass.
    List<string> _warnings = [];
    Catalog _catalog = new();

    CatalogBuilder() { }

    public static async Task<Catalog> BuildAsync(IGameFiles files, string gameVersion, string revision,
        IProgress<(string Step, double Fraction)>? progress = null, CancellationToken cancel = default, DateTime? now = null)
    {
        var builder = new CatalogBuilder { _now = now ?? DateTime.UtcNow };
        await builder.LoadAsync(files, progress, cancel).ConfigureAwait(false);
        progress?.Report(("Catalog", 0.9));
        var catalog = builder.Pass(gameVersion, revision);
        if (builder._texts.NamesMissing)
        {
            builder._texts.AddChinese(await builder.TryRead(files, ChineseTexts, cancel).ConfigureAwait(false));
            catalog = builder.Pass(gameVersion, revision);
        }
        progress?.Report(("Catalog", 1));
        return catalog;
    }

    async Task LoadAsync(IGameFiles files, IProgress<(string, double)>? progress, CancellationToken cancel)
    {
        var list = await files.ListAsync(cancel).ConfigureAwait(false);
        var real = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in list) real.TryAdd(path, path);
        string Real(string path) => real.GetValueOrDefault(path, path);

        var done = 0;
        var texts = new byte[]?[2];
        // The awakening files are found by looking, their names are not all alike ("1019AwakenEffect1").
        var awaken = list.Where(p => p.StartsWith(Awaken, StringComparison.OrdinalIgnoreCase) && p.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList();
        var total = TablePaths.Length + awaken.Count + 2;

        async Task<byte[]?> Read(string path)
        {
            var bytes = await TryRead(files, Real(path), cancel).ConfigureAwait(false);
            progress?.Report((path[(path.LastIndexOf('/') + 1)..], 0.9 * Interlocked.Increment(ref done) / total));
            return bytes;
        }
        async Task ReadTable(string path)
        {
            if (await Read(path).ConfigureAwait(false) is { } bytes) AddTable(path, bytes);
        }

        // DT_Character is needed first when the file list is not available: it names the characters.
        await ReadTable(TablePaths[0]).ConfigureAwait(false);
        if (awaken.Count == 0)
        {
            _loadWarnings.Add("No file list: file names are guessed");
            awaken = [.. T("DT_Character").Ids.Select(id => $"{Awaken}{id}AwakenEffect.json")];
            total += awaken.Count;
        }
        using var limit = new SemaphoreSlim(8);
        async Task Limited(Func<Task> load)
        {
            await limit.WaitAsync(cancel).ConfigureAwait(false);
            try { await load().ConfigureAwait(false); } finally { limit.Release(); }
        }
        await Task.WhenAll([
            Limited(async () => texts[0] = await Read(English).ConfigureAwait(false)),
            Limited(async () => texts[1] = await Read(GermanTexts).ConfigureAwait(false)),
            .. TablePaths.Skip(1).Concat(awaken).Select(path => Limited(() => ReadTable(path)))]).ConfigureAwait(false);
        try { _texts = new Texts(texts[0], texts[1]); }
        catch (JsonException e) { _loadWarnings.Add($"Texts could not be read: {e.Message}"); }
    }

    async Task<byte[]?> TryRead(IGameFiles files, string path, CancellationToken cancel)
    {
        try
        {
            var bytes = await files.ReadAsync(path, cancel).ConfigureAwait(false);
            if (bytes is null) lock (_loadWarnings) _loadWarnings.Add($"Missing file: {path}");
            return bytes;
        }
        // No connection must fail the whole build: a catalog without some tables would replace a good one.
        catch (HttpRequestException e) { throw new HttpRequestException($"{path}: {e.Message}", e, e.StatusCode); }
    }

    void AddTable(string path, byte[] bytes)
    {
        var name = path[(path.LastIndexOf('/') + 1)..^".json".Length];
        try
        {
            var table = Table.Parse(bytes);
            lock (_tables) _tables[name] = table;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            lock (_loadWarnings) _loadWarnings.Add($"Unreadable file: {path}");
        }
    }

    Catalog Pass(string gameVersion, string revision)
    {
        _warnings = [.. _loadWarnings];
        _catalog = new Catalog { GameVersion = gameVersion, SourceRevision = revision, BuiltAt = _now, Warnings = _warnings };
        Try("stats", BuildStats);
        Try("elements", BuildElements);
        Try("arc types", BuildArcTypes);
        Try("experience", BuildExpTables);
        Try("items", BuildItems);
        Try("recipes", BuildRecipes);
        Try("gear", BuildGear);
        Try("arcs", BuildArcs);
        Try("characters", BuildCharacters);
        Try("gifts", BuildGifts);
        Try("learned forms", () => Each("DT_LacrimosaCollectionData", (id, row) =>
            _catalog.LearnedForms[id] = new(id, _texts.Get(row.O("MonsterName")), _texts.Get(row.O("SkillDescription")), row.Asset("MonsterTextureSmall", "MonsterTextureBig"))));
        Try("categories", SetCategories);
        Try("recommendations", BuildGuides);
        return _catalog;
    }

    Table T(string name) => _tables.GetValueOrDefault(name) ?? Empty;
    static readonly Table Empty = new();

    void Try(string what, Action build)
    {
        try { build(); }
        catch (Exception e) when (e is not OperationCanceledException) { _warnings.Add($"{what}: {e.Message}"); }
    }

    void Each(string table, Action<string, JsonElement> build)
    {
        foreach (var (id, row) in T(table).Rows) Try($"{table}/{id}", () => build(id, row));
    }

    JsonElement Row(string table, string id)
    {
        if (id == "") return default;
        if (!T(table).Has(id)) { _warnings.Add($"{table}: no row {id}"); return default; }
        return T(table)[id];
    }

    // --- costs ---

    /// <summary>"gold:25000" or "itemA:5,itemB:2".</summary>
    List<Cost> ParseCost(params ReadOnlySpan<string> texts)
    {
        var result = new List<Cost>();
        foreach (var text in texts)
            foreach (var part in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part is "0" or "None") continue;
                var colon = part.LastIndexOf(':');
                if (colon > 0 && long.TryParse(part[(colon + 1)..], out var count)) AddCost(result, part[..colon].Trim(), count);
                else _warnings.Add($"Unreadable cost: {part}");
            }
        return result;
    }

    /// <summary>The tables write "no cost" as an empty field. A field that is not there was renamed, and the step would look free.</summary>
    string CostText(string table, JsonElement row, string field)
    {
        CheckField(table, row, field);
        return row.S(field);
    }

    bool CheckField(string table, JsonElement row, string field)
    {
        if (row.ValueKind != JsonValueKind.Object || row.TryGetProperty(field, out _)) return true;
        var warning = $"{table}: field {field} is missing";
        if (!_warnings.Contains(warning)) _warnings.Add(warning);
        return false;
    }

    void AddCost(List<Cost> costs, string item, long count)
    {
        if (item is "" or "None" || count <= 0) return;
        // The tables write ids in different letter case ("gold", "Gold"). The item's own spelling wins.
        if (_catalog.Items.TryGetValue(item, out var known)) item = known.Id;
        else _warnings.Add($"Cost names an unknown item: {item}");
        costs.Add(new Cost(item, count));
    }

    List<Cost> CostItems(JsonElement step)
    {
        const string Table = "DT_CharacterAbilityConfig";
        var result = new List<Cost>();
        CheckField(Table, step, "CostItems");
        foreach (var c in step.A("CostItems"))
            if (CheckField(Table, c, "ID") & CheckField(Table, c, "Number")) AddCost(result, c.S("ID"), (long)c.D("Number"));
        return result;
    }

    List<Ascension> Ascensions(string table, string pack, string maxLevel)
    {
        var result = new List<Ascension>();
        for (var stage = 0; T(table).Has($"{pack}_{stage}"); stage++)
        {
            var row = T(table)[$"{pack}_{stage}"];
            result.Add(new Ascension(stage, row.I(maxLevel), HunterLevel(row.I("NeedMaxWorldLevel")), ParseCost(CostText(table, row, "NeedItems"), CostText(table, row, "NeedGolds"))));
        }
        if (result.Count == 0) _warnings.Add($"{table}: no rows for {pack}");
        return result;
    }

    /// <summary>The tables count in world levels, which rise at certain hunter levels.</summary>
    int HunterLevel(int worldLevel)
    {
        if (worldLevel <= 0) return 0;
        foreach (var (id, row) in T("DT_RoleLevel").Rows)
            if (row.I("UpgradeWorldLevel") >= worldLevel && int.TryParse(id, out var level)) return level;
        return 0;
    }

    // --- experience ---

    void BuildExpTables()
    {
        // Rows are "pack_n": what it takes to reach level n. Characters and arcs start at level 1, gear at level 0.
        Add("DT_CharacterUpgradeDataTable", 2);
        Add("DT_ForkUpgradeData", 2);
        Add("DT_EquipmentStrengthData", 1);

        void Add(string table, int first)
        {
            foreach (var pack in T(table).Ids.Select(PackOf).Where(p => p != "").Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var steps = new List<int>();
                for (var level = first; T(table).Has($"{pack}_{level}"); level++)
                {
                    var row = T(table)[$"{pack}_{level}"];
                    // No table is better than one of zeros: the planner then says that it does not know.
                    if (!CheckField(table, row, "NeedExp")) return;
                    steps.Add(row.I("NeedExp"));
                }
                _catalog.ExpTables[pack] = [.. steps];
            }
        }
    }

    /// <summary>"char_up_12" is a row of "char_up".</summary>
    static string PackOf(string id) => id.LastIndexOf('_') is > 0 and var i && int.TryParse(id.AsSpan(i + 1), out _) ? id[..i] : "";

    // --- stats, elements, arc types ---

    void BuildStats() => Each("DT_AttributeStaticData", (id, row) =>
    {
        // The filter's name tells "ATK Bonus" (percent) from "ATK"; the plain text is the same for both.
        var name = _texts.Get(row.O("AttributeFilterData").O("FilterViewName"));
        if (name.En == "") name = _texts.Name(row.O("AttributeText"), id);
        _catalog.Stats[id] = new Stat { Id = id, Name = name, Percent = row.B("bShowPercent"), Icon = row.Asset("AttributeIcon"), PointValue = row.D("Score") };
    });

    const string ElementPrefix = "CHARACTER_ELEMENT_TYPE_";

    void BuildElements() => Each("DT_ReactionElementTypeData", (id, row) =>
    {
        var element = id.StartsWith(ElementPrefix, StringComparison.OrdinalIgnoreCase) ? id[ElementPrefix.Length..] : id;
        _catalog.Elements[element] = new Label(element, _texts.Name(row.O("ElementText"), element), row.Asset("ActiveReactionBigIcon", "ActiveReactionImage"));
    });

    void BuildArcTypes() => Each("DT_ForkTypeData", (id, row) =>
        _catalog.ArcTypes[id] = new Label(id, _texts.Name(row.O("TypeName"), id), row.Asset("TypeIcon", "ApplyTypeIcon")));

    /// <summary>Characters and arcs name the type in words ("CHARACTER_GROUP_TYPE_FOUR"), the type table counts.</summary>
    static string ArcType(string word)
    {
        string[] numbers = ["ZERO", "ONE", "TWO", "THREE", "FOUR", "FIVE", "SIX", "SEVEN", "EIGHT", "NINE", "TEN"];
        var i = Array.IndexOf(numbers, word.ToUpperInvariant());
        return i < 0 ? word : i.ToString();
    }

    static Rarity RarityOf(JsonElement row) => row.Enum("ItemQuality", "ITEM_QUALITY_").ToUpperInvariant() switch
    {
        "WHITE" => Rarity.White,
        "GREEN" => Rarity.Green,
        "BLUE" => Rarity.Blue,
        "PURPLE" => Rarity.Purple,
        "" => Rarity.White,
        _ => Rarity.Orange,
    };

    // --- items ---

    void BuildItems()
    {
        var order = 0;
        foreach (var table in (string[])["DT_CapitalItemConfig", "DT_ItemConfig", "DT_FoodItemData"])
            Each(table, (id, row) =>
            {
                order++;
                var tags = row.Strings("ItemTags").ToHashSet(StringComparer.OrdinalIgnoreCase);
                var type = row.Enum("ItemType", "ITEM_TYPE_").ToUpperInvariant();
                var data = row.O("ElementData");
                var category = type switch
                {
                    "CAPITAL" => ItemCategory.Currency,
                    "FORK_MATERIAL" => ItemCategory.ArcExp,
                    "EQUIPMENT_MATERIAL" => ItemCategory.GearExp,
                    "CONSUMABLE" when data.D("EXP") > 0 => ItemCategory.CharacterExp,
                    "CHARACTER_FRAGMENT" => ItemCategory.Awakening,
                    "COOK_FOOD" or "COOK_MATERIAL" => ItemCategory.Food,
                    _ when tags.Contains("Gift") => ItemCategory.Gift,
                    _ when tags.Contains("Food") || tags.Contains("FoodMaterial") => ItemCategory.Food,
                    _ => ItemCategory.Other,
                };
                var exp = category is ItemCategory.CharacterExp or ItemCategory.ArcExp or ItemCategory.GearExp;
                _catalog.Items.TryAdd(id, new Item
                {
                    Id = id,
                    Name = _texts.Name(row.O("ItemName"), id),
                    Description = _texts.Get(row.O("UseContext")) is { En: not "" } use ? use : _texts.Get(row.O("Description")),
                    Rarity = RarityOf(row),
                    Icon = row.Asset("ItemIcon", "ItemIconSmall"),
                    Category = category,
                    Exp = exp ? data.I("EXP") : 0,
                    SortOrder = order,
                    Sources = [.. ItemSources(row).Select(s => _texts.Get(s.O("ContentDesc"))).Where(t => t.En != "").Distinct()],
                });
            });
        // Costs refer to items, so they come after all items are known.
        foreach (var (id, item) in _catalog.Items.Where(i => i.Value.Exp > 0).ToList())
            _catalog.Items[id] = item with { UseCost = ParseCost(CostText("DT_ItemConfig", T("DT_ItemConfig")[id].O("ElementData"), "CostGold")) };
        Try("boxes", BuildBoxes);
    }

    /// <summary>
    /// A selection box names a drop. Each row of the drop is one choice, which names a list with the item:
    /// box, "drop_x", rows "drop_x_0", "drop_x_1" …, each with "droplist_y", row "droplist_y_0".
    /// </summary>
    void BuildBoxes()
    {
        var drops = ByPack("ClientDropGroupDataTable");
        var lists = ByPack("DropSequenceDataTable");
        Each("DT_ItemConfig", (id, row) =>
        {
            var drop = row.A("ToolDatas").Where(t => t.Enum("TreasureBoxType").EndsWith("OPTIONAL", StringComparison.OrdinalIgnoreCase)).Select(t => t.S("DropID")).FirstOrDefault();
            if (drop is null) return;
            var choices = drops[drop].Select(d => Choice(d, lists[d.S("SequenceId")].ToList())).ToList();
            // One choice that cannot be read makes the whole box unknown: a list with a gap would look complete.
            if (choices.Count == 0 || choices.Contains(null)) { choices = []; _warnings.Add($"{id}: contents of the box are unknown"); }
            _catalog.Items[id] = _catalog.Items[id] with { Choices = [.. choices.OfType<Cost>()] };
        });

        ILookup<string, JsonElement> ByPack(string table) => T(table).Rows.ToLookup(r => PackOf(r.Id), r => r.Row, StringComparer.OrdinalIgnoreCase);

        Cost? Choice(JsonElement drop, List<JsonElement> list)
        {
            if (list.Count != 1 || drop.A("DropConditions").Any() || !list[0].Enum("SequenceNumType").EndsWith("FIXED", StringComparison.OrdinalIgnoreCase)) return null;
            var (item, count) = (list[0].S("ItemID"), (long)drop.D("ModifyNum") * (long)list[0].D("Num"));
            return item == "" || count <= 0 ? null : new Cost(_catalog.Items.GetValueOrDefault(item)?.Id ?? item, count);
        }
    }

    IEnumerable<JsonElement> ItemSources(JsonElement item) =>
        T("DT_OutputSourceRowData")[item.S("OutputSourceID")].Strings("SourceArray").Select(s => T("DT_OutputDetailSource")[s]);

    /// <summary>Does it come from a dungeon with a weekly reward?</summary>
    bool FromWeeklyBoss(string item) => ItemSources(T("DT_ItemConfig")[item])
        .Select(s => s.O("JumpToUIData").O("JumpConfig").S("CloneID"))
        .Any(clone => clone != "" && T("CloneSystemDataTable")[clone].Enum("CloneType").StartsWith("Weekly", StringComparison.OrdinalIgnoreCase));

    void BuildRecipes() => Each("DT_ComposeItem", (id, row) =>
    {
        var from = new List<Cost>();
        CheckField("DT_ComposeItem", row, "PieceItems");
        foreach (var piece in row.A("PieceItems"))
            if (CheckField("DT_ComposeItem", piece, "PieceItemID") & CheckField("DT_ComposeItem", piece, "PieceAmount")) AddCost(from, piece.S("PieceItemID"), (long)piece.D("PieceAmount"));
        // The lowest tier is listed too, with nothing to make it from but coins or nothing at all.
        if (from.Any(c => !IsCurrency(c.ItemId)) && _catalog.Items.TryGetValue(id, out var item)) _catalog.Recipes.Add(new Recipe(item.Id, from));
    });

    bool IsCurrency(string item) => _catalog.Items.GetValueOrDefault(item)?.Category == ItemCategory.Currency;

    /// <summary>What a material is for follows from the costs that ask for it.</summary>
    void SetCategories()
    {
        var characters = _catalog.Characters.Values.ToList();
        var ascension = Ids(characters.SelectMany(c => c.Ascensions).SelectMany(a => a.Cost));
        var skills = Ids(characters.SelectMany(c => c.Skills).SelectMany(s => s.Steps).SelectMany(s => s.Cost)
            .Concat(characters.SelectMany(c => c.CityAbilities).SelectMany(a => a.Levels).SelectMany(l => l.Cost)));
        var arcs = Ids(_catalog.Arcs.Values.SelectMany(a => a.Ascensions).SelectMany(a => a.Cost));
        var awakenings = Ids(characters.SelectMany(c => c.Awakenings).SelectMany(a => a.Cost));

        foreach (var (id, item) in _catalog.Items.ToList())
        {
            if (item.Category is ItemCategory.Currency || item.Exp > 0) continue;
            var uses = (ascension.Contains(id) ? 1 : 0) + (skills.Contains(id) ? 1 : 0) + (arcs.Contains(id) ? 1 : 0);
            var category =
                uses > 1 ? ItemCategory.EnemyDrop
                : ascension.Contains(id) ? ItemCategory.Ascension
                : arcs.Contains(id) ? ItemCategory.ArcAscension
                : awakenings.Contains(id) ? ItemCategory.Awakening
                : FromWeeklyBoss(id) ? ItemCategory.WeeklyBoss
                : skills.Contains(id) ? ItemCategory.SkillMaterial
                : item.Category;
            // Quest items, furniture and the like only need a name, in case the inventory lists them.
            _catalog.Items[id] = category == ItemCategory.Other && item.Choices is null
                ? item with { Icon = null, Description = Text.Empty, Sources = [] }
                : item with { Category = category };
        }
        static HashSet<string> Ids(IEnumerable<Cost> costs) => costs.Select(c => c.ItemId).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // --- curves ---

    /// <summary>Value of a curve table at a point, linear between its keys, constant outside.</summary>
    static double? Curve(JsonElement curve, double time)
    {
        (double Time, double Value)? before = null;
        foreach (var key in curve.A("Keys"))
        {
            var point = (Time: key.D("Time"), Value: key.D("Value"));
            if (point.Time == time) return point.Value;
            if (point.Time > time)
                return before is { } b ? b.Value + (point.Value - b.Value) * (time - b.Time) / (point.Time - b.Time) : point.Value;
            before = point;
        }
        return before?.Value;
    }

    [GeneratedRegex(@"^(?<stat>.+)_(?<size>Core|\d+)_ITEM_QUALITY_(?<rarity>\w+)$", RegexOptions.IgnoreCase)]
    private static partial Regex MainStatRow();
}
