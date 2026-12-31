using System.Net;
using System.Text;
using System.Text.Json;
using NtePlanner.Core.Data;
using NtePlanner.Core.Model;

namespace NtePlanner.Tests;

/// <summary>A tiny made-up game in the shape of the real tables.</summary>
sealed class FakeGame : IGameFiles
{
    public Dictionary<string, string> Files { get; } = [];
    public bool Listed { get; set; } = true;
    public int Reads;

    public Task<byte[]?> ReadAsync(string path, CancellationToken cancel = default)
    {
        Interlocked.Increment(ref Reads);
        return Task.FromResult(Files.TryGetValue(path, out var text) ? Encoding.UTF8.GetBytes(text) : null);
    }
    public Task<IReadOnlyList<string>> ListAsync(CancellationToken cancel = default) => Task.FromResult<IReadOnlyList<string>>(Listed ? [.. Files.Keys] : []);
    public Task<Catalog> Build(DateTime? now = null) => CatalogBuilder.BuildAsync(this, "1.0", "abc", now: now ?? new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

    public void Table(string path, object rows) => Files[$"DataTable/{path}.json"] = JsonSerializer.Serialize(new[] { new { Type = "DataTable", Rows = rows } });

    static object T(string key, string table = "ST_Test") => new { TableId = $"/Game/Text/{table}.{table}", Key = key, SourceString = "源" + key };
    static object Icon(string name) => new { AssetPathName = $"/Game/UI/UI_Icon/{name}.{name}" };

    static object Character(string name, string awaken, bool isPublic, bool showTime = false, string source = "") => new
    {
        ItemQuality = "EItemQuality::ITEM_QUALITY_ORANGE",
        ItemName = new { TableId = "/Game/Text/ST_Test.ST_Test", Key = name, SourceString = source },
        ItemIconBig = Icon("Face"),
        PlayerViewTagArray = new[] { new { TagText = T("tag"), TagIcon = Icon("Tag") } },
        ElementData = new
        {
            CharacterElementType = "ECharacterElementType::CHARACTER_ELEMENT_TYPE_FIRE",
            CharacterGroupType = "ECharacterGroupType::CHARACTER_GROUP_TYPE_TWO",
            CharacterActorClass = new { AssetPathName = $"/Game/B/player_009_{name}.player_009_{name}_C" },
            UpgradePackId = "char_up", BreakthroughPackId = "Hero_Break", AwakenCostItem = awaken + ":1", MaxAwakenLevel = 1,
            EquipmentSlotID = "Slots", bIsPublic = isPublic, bCheckShowTime = showTime,
            ShowTime = new { OverseaTime = new { Year = 2027, Month = 1, Day = 2, Hour = 3, minute = 4, Second = 0 } },
        },
    };

    static object Abilities(string prefix) => new
    {
        CharacterAbilityList = new[] { new { Key = prefix + "_Hit", Value = new { AbilityIndex = 1, LevelsCostItems = new object[]
        {
            new { Level = 1, RequireTupoLevel = 1, RequireAwakenLevel = 0, CostItems = new[] { new { ID = "gold", Number = 100 }, new { ID = "Drop_1", Number = 2 }, new { ID = "Boss", Number = 1 } } },
            new { Level = 2, RequireTupoLevel = 1, RequireAwakenLevel = 1, CostItems = new[] { new { ID = "gold", Number = 200 }, new { ID = "Drop_2", Number = 3 } } },
        } } } },
        PassiveAbilityList = new[] { new { Key = prefix + "_Pas", Value = new { AbilityIndex = 1, LevelsCostItems = new[] { new { Level = 0, RequireTupoLevel = 1, CostItems = new[] { new { ID = "gold", Number = 50 } } } } } } },
    };

    static object Awakens(string id) => new Dictionary<string, object> { [id] = new { AwakenEffectStructList = new object[]
    {
        new { EffectID = "Effect1", Title = T("awake"), Desc = T("awake_text"), AwakenType = "EAwakenEffect::Awaken_Effect", GEIdArray = new[] { "Damage" } },
        new { EffectID = "resonance_1", Title = T("res"), Desc = T("res_text"), AwakenType = "EAwakenEffect::Awaken_Resonance" },
    } } };

    static object Item(string type, string name, string quality = "BLUE", object? data = null, string[]? tags = null, string source = "None", string? box = null) => new
    {
        ItemType = "EItemType::ITEM_TYPE_" + type, ItemName = T(name), ItemQuality = "EItemQuality::ITEM_QUALITY_" + quality,
        ItemIcon = Icon(name), ItemTags = tags ?? [], ElementData = data, OutputSourceID = source,
        ToolDatas = box is null ? new object?[] { null } : [new { TreasureBoxType = "E::ITEM_TREASURE_BOX_TYPE_OPTIONAL", DropID = box }],
    };

    static object Curve(params (double Time, double Value)[] keys) => new { Keys = keys.Select(k => new { k.Time, k.Value }) };

    public static FakeGame New()
    {
        var g = new FakeGame();
        g.Table("Character/DT_Character", new Dictionary<string, object>
        {
            ["10"] = Character("Hero", "Shard", true),
            ["11"] = Character("HeroB", "Shard", true),
            ["12"] = Character("HeroCopy", "Shard", false),
            ["20"] = Character("Newbie", "Shard2", false, true, "新人"),
        });
        g.Table("Character/DT_CharacterBreakthroughDataTable", new Dictionary<string, object>
        {
            ["Hero_Break_0"] = new { MaxCharacterLevel = 2, NeedMaxWorldLevel = 0, NeedItems = "", NeedGolds = "" },
            ["Hero_Break_1"] = new { MaxCharacterLevel = 4, NeedMaxWorldLevel = 2, NeedItems = "Drop_1:5,World:2", NeedGolds = "gold:1000" },
        });
        g.Table("DT_RoleLevel", new Dictionary<string, object> { ["9"] = new { UpgradeWorldLevel = 1 }, ["15"] = new { UpgradeWorldLevel = 2 } });
        g.Table("Character/DT_CharacterUpgradeDataTable", Enumerable.Range(1, 4).ToDictionary(i => $"char_up_{i}", i => new { NeedExp = i == 1 ? 9999 : i * 1000 }));
        g.Table("Character/DT_CharacterAbilityConfig", new Dictionary<string, object> { ["10"] = Abilities("A"), ["11"] = Abilities("B"), ["20"] = Abilities("A") });
        g.Table("Character/Awaken/10AwakenEffect1", Awakens("10"));
        g.Table("Character/Awaken/11AwakenEffect", Awakens("11"));
        g.Table("Character/Awaken/20AwakenEffect", Awakens("20"));
        g.Table("Skill/DT_SkillDamageData", new Dictionary<string, object> { ["Damage"] = new { GAName = "A_Hit", AtkRateBaseArray = new[] { 0.5, 0.6, 0.755, 0.9 } } });
        g.Table("Skill/DT_GameplayAbilityTipsData", new[] { "A_Hit", "B_Hit", "A_Pas", "B_Pas" }.ToDictionary(k => k, k => new { Name = T("skill"), AbilityDescription = new object[]
        {
            new { AbilityDesType = "EAbilityDesType::ADT_DES", DescriptionTitle = T("skill_title"), Description = T("skill_text") },
            new { AbilityDesType = "EAbilityDesType::ADT_AFFIX", Description = T("poem") },
        } }));
        g.Table("Character/CultivationGuide/DT_CultivationGuideData", new[] { "10", "11" }.ToDictionary(k => k, k => new
        {
            RecommendForkList = new[] { new { ForkItemId = "fork_a" } },
            WorldLevelRecommendList = new[] { 1, 3 }.Select(level => new { SkillRecommendGradeList = new[] { new { AbilityId = "B_Hit", RecommendLevel = level } }, CharacterRecommendLevel = 4, ForkRecommendLevel = 3 }),
        }));
        g.Table("Equipment/DT_EquipmentPlanData", new Dictionary<string, object> { ["10"] = new
        {
            CoreID = "Core_orange", CoreMainAttrList = new[] { "Crit", "AtkUp" }, RecommendAttrList = new[] { "Crit", "AtkUp" }, EquipmentLvl = 2,
            EquipmentSlots = new[] { "-1,-1,-1", "-1,Bar_orange,0", "0,0,-1" },
        } });
        g.Table("Equipment/DT_CharacterEquipmentSlotsData", new Dictionary<string, object> { ["Slots"] = new { EquipmentSlots = new[] { "-1,-1,-1", "-1,0,0", "0,0,-1" }, Desc = T("slots"), OwnerGridCount = 2, ModifyPropID = "Bonus" } });
        g.Table("PackData/ModifyData/DT_EquipmentModifySlotsEffect", new Dictionary<string, object> { ["Bonus"] = new { ModifyData = new[] { new { PropName = "AtkUp", PropValue = 0.1 } } } });
        g.Table("PackData/ModifyData/DT_AttributeStaticData", new Dictionary<string, object>
        {
            ["Crit"] = new { AttributeText = T("crit"), bShowPercent = true, Score = 0.01 },
            ["AtkUp"] = new { AttributeText = T("atk"), AttributeFilterData = new { FilterViewName = T("atk_bonus") }, bShowPercent = true, Score = 0.0125 },
            ["AtkAdd"] = new { AttributeText = T("atk"), bShowPercent = false, Score = 16.0 },
        });
        g.Table("Reaction/DT_ReactionElementTypeData", new Dictionary<string, object> { ["CHARACTER_ELEMENT_TYPE_FIRE"] = new { ElementText = T("fire") } });
        g.Table("DT_CharacterElementTypeData", new Dictionary<string, object>());
        g.Table("Character/DT_CharacterAbilityCityGroupConfig", new Dictionary<string, object>());
        g.Table("Fork/DT_ForkTypeData", new Dictionary<string, object> { ["2"] = new { TypeName = T("liquid") } });
        g.Table("Equipment/DT_EquipmentSuitData", new Dictionary<string, object> { ["Suit1"] = new { SuitTitle = T("suit"), SuitGeometryCondition = new[] { "Geo_Bar", "Geo_Dot" }, SuitStructList = new[] { new { SuitCondition = 2, SuitBuffDescription = T("suit_text") } } } });
        g.Table("Equipment/DT_EquipmentShapeFeatureData", new Dictionary<string, object> { ["Geo_Bar"] = new { Shape = new[] { new { X = 0, Y = 0 }, new { X = 0, Y = 1 } } }, ["Geo_Dot"] = new { Shape = new[] { new { X = 0, Y = 0 } } } });
        g.Table("Equipment/DT_Equipment", new Dictionary<string, object>
        {
            ["Core_orange"] = new { ItemName = T("core"), ItemQuality = "EItemQuality::ITEM_QUALITY_ORANGE", ElementData = new { IsCore = true, StrengthPackId = "gear", SuitPackID = "Suit1", MaxStrengthenLevel = 2, EquipmentGeometryType = "E::Geo_Core" } },
            ["Bar_orange"] = new { ItemName = T("bar"), ItemQuality = "EItemQuality::ITEM_QUALITY_ORANGE", ElementData = new { OwnGridNum = "2", StrengthPackId = "gear", MaxStrengthenLevel = 2, EquipmentGeometryType = "E::Geo_Bar" } },
            ["Dot_orange"] = new { ItemName = T("dot"), ItemQuality = "EItemQuality::ITEM_QUALITY_ORANGE", ElementData = new { OwnGridNum = "1", StrengthPackId = "gear", MaxStrengthenLevel = 2, EquipmentGeometryType = "E::Geo_Dot" } },
        });
        g.Table("Equipment/DT_EquipmentStrengthData", new Dictionary<string, object> { ["gear_1"] = new { NeedExp = 100 }, ["gear_2"] = new { NeedExp = 150 } });
        g.Table("Equipment/CT_EquipmentBaseAttribute", new Dictionary<string, object> { ["Crit_Core_ITEM_QUALITY_ORANGE"] = Curve((0, 0.1), (2, 0.3)), ["AtkUp_Core_ITEM_QUALITY_ORANGE"] = Curve((0, 0.1), (2, 0.25)), ["AtkAdd_2_ITEM_QUALITY_ORANGE"] = Curve((0, 10), (2, 20)) });
        g.Table("Fork/DT_ForkItemData", new Dictionary<string, object> { ["fork_a"] = new { ItemName = T("arc"), ItemQuality = "EItemQuality::ITEM_QUALITY_PURPLE", ElementData = new { UpgradePackId = "arc_up", BreakthroughPackId = "arc_break", UpgradeStarPackID = "arc_star", ApplyGroupType = "E::CHARACTER_GROUP_TYPE_TWO" } } });
        g.Table("Fork/DT_ForkBreakthroughData", new Dictionary<string, object> { ["arc_break_0"] = new { MaxForkLevel = 2, NeedItems = "", NeedGolds = "", ModifyPackID = "stage0" }, ["arc_break_1"] = new { MaxForkLevel = 3, NeedItems = "Drop_1:1,ArcStone:4", NeedGolds = "gold:500", ModifyPackID = "stage1" } });
        g.Table("Fork/DT_ForkUpgradeData", new Dictionary<string, object> { ["arc_up_1"] = new { NeedExp = 0, ModifyPack = "lv1" }, ["arc_up_2"] = new { NeedExp = 300, ModifyPack = "lv2" }, ["arc_up_3"] = new { NeedExp = 400, ModifyPack = "lv3" } });
        g.Table("PackData/ModifyData/DT_ForkModifyData", new Dictionary<string, object>
        {
            ["lv1"] = Mod("AtkAdd", 30), ["lv2"] = Mod("AtkAdd", 60), ["lv3"] = Mod("AtkAdd", 90), ["stage0"] = Mod("Crit", 0.1), ["stage1"] = new { ModifyData = new[] { new { PropName = "AtkAdd", PropValue = 10.0 }, new { PropName = "Crit", PropValue = 0.2 } } },
        });
        g.Table("Fork/DT_ForkUpgradeStarDataTable", new[] { 1, 2, 3 }.ToDictionary(i => $"arc_star_{i}", i => new { Title = T("effect"), Description = T("effect_text"), NeedGolds = "gold:7", DataList = new object[] { new { NameId = "coins", bIsPercent = false }, new { NameId = "bonus", bIsPercent = true } } }));
        g.Table("Fork/CT_ForkBuff", new Dictionary<string, object> { ["coins"] = Curve((1, 100000)), ["bonus"] = Curve((1, 0.025), (3, 0.045)) });
        g.Table("Inventory/DT_CapitalItemConfig", new Dictionary<string, object> { ["Gold"] = Item("CAPITAL", "gold"), ["Fons"] = Item("CAPITAL", "fons") });
        g.Table("Inventory/DT_ItemConfig", new Dictionary<string, object>
        {
            ["Exp_1"] = Item("CONSUMABLE", "exp1", data: new { EXP = 1000, CostGold = "gold:10" }), ["Exp_2"] = Item("CONSUMABLE", "exp2", data: new { EXP = 5000, CostGold = "gold:50" }),
            ["ArcExp"] = Item("FORK_MATERIAL", "arcexp", data: new { EXP = 100, CostGold = "gold:3" }), ["GearExp"] = Item("EQUIPMENT_MATERIAL", "gearexp", data: new { EXP = 100, CostGold = "gold:2" }),
            ["Drop_1"] = Item("CONSUMABLE", "drop1"), ["Drop_2"] = Item("CONSUMABLE", "drop2"), ["Drop_3"] = Item("CONSUMABLE", "drop3"), ["World"] = Item("CONSUMABLE", "world"),
            ["Boss"] = Item("CONSUMABLE", "boss", source: "boss_source"), ["ArcStone"] = Item("CONSUMABLE", "arcstone"), ["Shard"] = Item("CHARACTER_FRAGMENT", "shard"), ["Shard2"] = Item("CHARACTER_FRAGMENT", "shard"),
            ["Flowers"] = Item("CONSUMABLE", "flowers", tags: ["Gift"]), ["Chair"] = Item("FURNITURE", "no text for this"), ["Box"] = Item("CONSUMABLE", "box", box: "drop_box"),
        });
        g.Table("Drop/Client/ClientDropGroupDataTable", new Dictionary<string, object>
        {
            ["Drop_Box_0"] = new { SequenceId = "list_drop", ModifyNum = 8, DropConditions = Array.Empty<object>() }, ["Drop_Box_7"] = new { SequenceId = "list_coins", ModifyNum = 150_000, DropConditions = Array.Empty<object>() },
            ["drop_box_big_0"] = new { SequenceId = "list_drop", ModifyNum = 99, DropConditions = Array.Empty<object>() },
        });
        g.Table("Drop/DropSequenceDataTable", new Dictionary<string, object> { ["list_drop_0"] = new { ItemID = "drop_1", SequenceNumType = "E::FIXED", Num = 1 }, ["list_coins_0"] = new { ItemID = "gold", SequenceNumType = "E::FIXED", Num = 1 } });
        g.Table("Food/DT_FoodItemData", new Dictionary<string, object> { ["Cake"] = Item("COOK_FOOD", "cake") });
        g.Table("LacrimosaCollection/DT_LacrimosaCollectionData", new Dictionary<string, object> { ["GA_bear"] = new { MonsterName = T("bear"), SkillDescription = T("bear_text"), MonsterTextureSmall = Icon("Bear") } });
        g.Table("LikeabilitySystem/DT_LikeabilityRoleData", new Dictionary<string, object> { ["10"] = new { LevelInfo = new[] { new { MaxValue = 100 }, new { MaxValue = 500 } } } });
        g.Table("LikeabilitySystem/DT_LikeabilityGiftData", new Dictionary<string, object>
        {
            ["Cake"] = new { DefaultLikeabilityValue = 100, SpeicalGiftDatas = new[] { new { RoleId = "10", LikeabilityValue = 400 } }, ExclusiveLikeabilityID = "None" },
            ["Ring"] = new { DefaultLikeabilityValue = 300, ExclusiveLikeabilityID = "20" },
        });
        object Goods(string shop, double price, int limit, params int[] extra) => new { OwnerShopID = shop, ItemID = "Cake", CurrencyID = "Fons", Price = price, MixAmount = 1, LimitAmount = limit, LimitsFunctionAmount = extra.Select(e => new { AddAmount = e }) };
        g.Table("Shop/GoodsDataTable", new Dictionary<string, object> { ["1"] = Goods("a", 600, 999), ["2"] = Goods("b", 600, 999), ["3"] = Goods("a", 100, -1, 2, 3) });
        g.Table("Shop/ShopDataTable", new Dictionary<string, object> { ["a"] = new { ShopName = T("shop") }, ["b"] = new { ShopName = T("shop") } });
        g.Table("Inventory/DT_ComposeItem", new Dictionary<string, object>
        {
            ["Drop_1"] = new { PieceItems = new object[] { } },
            ["Drop_2"] = new { PieceItems = new[] { new { PieceItemID = "Drop_1", PieceAmount = 3 }, new { PieceItemID = "gold", PieceAmount = 5 } } },
            ["Drop_3"] = new { PieceItems = new[] { new { PieceItemID = "Drop_2", PieceAmount = 3 }, new { PieceItemID = "gold", PieceAmount = 5 } } },
        });
        g.Table("DT_OutputSourceRowData", new Dictionary<string, object> { ["boss_source"] = new { SourceArray = new[] { "boss_clone" } } });
        g.Table("DT_OutputDetailSource", new Dictionary<string, object> { ["boss_clone"] = new { ContentDesc = T("boss_place"), JumpToUIData = new { JumpConfig = new { CloneID = "Clone1" } } } });
        g.Table("CloneSystem/CloneSystemDataTable", new Dictionary<string, object> { ["Clone1"] = new { CloneType = "ECloneType::Weekly_Clone" } });

        var en = new Dictionary<string, string>
        {
            ["Hero"] = "Hero", ["HeroB"] = "Hero", ["HeroCopy"] = "Hero", ["npc"] = "Rookie", ["tag"] = "Main DPS", ["skill"] = "Slash", ["skill_title"] = "<Title>Attack</>",
            ["skill_text"] = "Deals <NumGreen>1</> hit.\r\nIncreasing the Tycoon Level to 25 raises the cap to 500 Fons.", ["poem"] = "A poem.", ["awake"] = "Wake", ["awake_text"] = "Deals <NumGreen>{0}%</> of ATK.",
            ["res"] = "Echo", ["res_text"] = "More.", ["crit"] = "CRIT Rate", ["atk"] = "ATK", ["atk_bonus"] = "ATK Bonus", ["fire"] = "Fire", ["liquid"] = "Liquid", ["suit"] = "Suit", ["suit_text"] = "Strong.",
            ["core"] = "Cartridge", ["bar"] = "Bar", ["dot"] = "Dot", ["arc"] = "Cat", ["effect"] = "Greed", ["effect_text"] = "Increases DMG by <lv>{1}</> for every <lv>{0}</> Fons the wearer holds, up to <lv>10</> stacks.",
            ["slots"] = "Increases {0} by {1}% for each Module.", ["gold"] = "Beetle Coin", ["fons"] = "Fons", ["exp1"] = "Guide", ["exp2"] = "Big Guide", ["arcexp"] = "Dye", ["gearexp"] = "Oil", ["drop1"] = "Whisper", ["drop2"] = "Shout",
            ["drop3"] = "Scream", ["world"] = "Tear", ["boss"] = "Stamp", ["arcstone"] = "Seed", ["shard"] = "Shard", ["flowers"] = "Flowers", ["boss_place"] = "Big Boss", ["box"] = "Box",
        };
        var de = en.ToDictionary(x => x.Key, x => x.Value);
        de["npc"] = "Neuling"; de["effect_text"] = "Erhöht SCH um <lv>{1}</> je <lv>{0}</> Fons, bis zu 10 Stapel."; de["slots"] = "Erhöht {0} um {1} % je Modul."; de["fire"] = "Feuer"; de["gold"] = "Käfermünze";
        g.Texts("en", en); g.Texts("de", de);
        g.Texts("zh-CN", new() { ["npc"] = "新人" });
        return g;

        static object Mod(string stat, double value) => new { ModifyData = new[] { new { PropName = stat, PropValue = value } } };
    }

    public void Texts(string language, Dictionary<string, string> texts) => Files[$"Localization/{language}/game.json"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["ST_Test"] = texts });
}

/// <summary>GitHub as the updater sees it.</summary>
sealed class FakeGitHub(FakeGame game) : HttpMessageHandler
{
    public string Commit = "c1", Version = "1.0";
    public bool ApiLimited, Offline;
    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
        lock (Requests) Requests.Add(url);
        Assert.Equal(Http.UserAgent, request.Headers.UserAgent.ToString());
        if (Offline) throw new HttpRequestException("offline", null, HttpStatusCode.Forbidden);
        if (url.StartsWith("https://api.test/"))
        {
            if (ApiLimited) return Answer(null, HttpStatusCode.Forbidden);
            return url.Contains("/commits/") ? Answer($$"""{"sha":"{{Commit}}"}""")
                : Answer(JsonSerializer.Serialize(new { truncated = false, tree = game.Files.Keys.Select(p => new { path = p, type = "blob", sha = "x" }) }));
        }
        var path = url["https://raw.test/".Length..];
        path = path[(path.IndexOf('/') + 1)..];
        return path == "README.md" ? Answer($"# Data\n\n> Version: {Version}\n") : game.Files.TryGetValue(path, out var text) ? Answer(text) : Answer(null, HttpStatusCode.NotFound);
    }

    static Task<HttpResponseMessage> Answer(string? text, HttpStatusCode code = HttpStatusCode.OK) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(text ?? "") });
}
