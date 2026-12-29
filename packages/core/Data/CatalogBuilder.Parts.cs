using System.Text.Json;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

public sealed partial class CatalogBuilder
{
    // --- gear ---

    void BuildGear()
    {
        Each("DT_EquipmentSuitData", (id, row) => _catalog.Sets[id] = new GearSet
        {
            Id = id,
            Name = _texts.Name(row.O("SuitTitle"), id),
            Icon = row.Asset("SuitIcon", "SuitLGrayIcon"),
            ShapeIds = [.. row.Strings("SuitGeometryCondition").Select(Tail)],
            Bonuses = [.. row.A("SuitStructList").Select(b => new SetBonus(b.I("SuitCondition"), _texts.Get(b.O("SuitBuffDescription"))))],
        });

        // "CritBase_Core_ITEM_QUALITY_ORANGE": the stat's value per level, by cartridge or module size and by rarity.
        var mains = T("CT_EquipmentBaseAttribute").Rows
            .Select(r => (Match: MainStatRow().Match(r.Id), r.Row)).Where(r => r.Match.Success)
            .ToLookup(r => (r.Match.Groups["size"].Value + "/" + r.Match.Groups["rarity"].Value).ToUpperInvariant(), r => (Stat: r.Match.Groups["stat"].Value, r.Row));

        Each("DT_Equipment", (id, row) =>
        {
            var data = row.O("ElementData");
            var core = data.B("IsCore");
            var shape = Tail(data.S("EquipmentGeometryType"));
            var maxLevel = data.I("MaxStrengthenLevel");
            var size = core ? "Core" : data.S("OwnGridNum");
            var gear = new GearItem
            {
                Id = id,
                Kind = core ? GearKind.Cartridge : GearKind.Module,
                Name = _texts.Name(row.O("ItemName"), id),
                Rarity = RarityOf(row),
                SetId = data.S("SuitPackID") is { Length: > 0 } set ? set : null,
                ShapeId = core ? "" : shape,
                Icon = row.Asset("ItemIcon", "ItemIconSmall"),
                Shape = core ? [] : [.. Row("DT_EquipmentShapeFeatureData", shape).A("Shape").Select(c => new Cell(c.I("X"), c.I("Y")))],
                ExpTable = data.S("StrengthPackId"),
                MaxLevel = maxLevel,
            };
            if (!_catalog.ExpTables.ContainsKey(gear.ExpTable)) _warnings.Add($"{id}: no experience table {gear.ExpTable}");
            foreach (var (stat, curve) in mains[$"{size}/{row.Enum("ItemQuality", "ITEM_QUALITY_")}".ToUpperInvariant()])
                if (Curve(curve, 0) is not null)
                    gear.MainStats[stat] = [.. Enumerable.Range(0, maxLevel + 1).Select(level => Math.Round(Curve(curve, level)!.Value, 6))];
            _catalog.Gear[id] = gear;
        });
    }

    static string Tail(string value) => value[(value.LastIndexOf(':') + 1)..];

    // --- arcs ---

    void BuildArcs() => Each("DT_ForkItemData", (id, row) =>
    {
        var data = row.O("ElementData");
        var levels = data.S("UpgradePackId");
        var stages = Ascensions("DT_ForkBreakthroughData", data.S("BreakthroughPackId"), "MaxForkLevel");
        if (!_catalog.ExpTables.ContainsKey(levels)) _warnings.Add($"{id}: no experience table {levels}");

        var name = _texts.Name(row.O("ItemName"), id);
        // An arc is an item too: refining it costs copies of itself.
        _catalog.Items.TryAdd(id, new Item { Id = id, Name = name, Rarity = RarityOf(row), Icon = row.Asset("ItemIcon"), SortOrder = 1_000_000 + _catalog.Arcs.Count });

        var effects = new List<Text>();
        var refinements = new List<Refinement>();
        var effectName = Text.Empty;
        for (var rank = 1; T("DT_ForkUpgradeStarDataTable").Has($"{data.S("UpgradeStarPackID")}_{rank}"); rank++)
        {
            var star = T("DT_ForkUpgradeStarDataTable")[$"{data.S("UpgradeStarPackID")}_{rank}"];
            if (effectName.En == "") effectName = _texts.Get(star.O("Title"));
            var values = star.A("DataList").Select(v => new Fill(Curve(T("CT_ForkBuff")[v.S("NameId")], rank) ?? double.NaN, Percent: v.B("bIsPercent")))
                .TakeWhile(v => !double.IsNaN(v.Low)).ToList();
            var effect = Texts.Fill(_texts.Get(star.O("Description")), values, out var complete);
            if (!complete) _warnings.Add($"{id}: a number is missing in the effect of refinement {rank}");
            effects.Add(effect);
            if (rank > 1) refinements.Add(new Refinement(rank, [new Cost(id, 1), .. ParseCost(CostText("DT_ForkUpgradeStarDataTable", star, "NeedGolds"), star.S("NeedItems"))]));
        }

        var last = stages.LastOrDefault();
        _catalog.Arcs[id] = new Arc
        {
            Id = id,
            Name = name,
            Rarity = RarityOf(row),
            TypeId = ArcType(data.Enum("ApplyGroupType", "CHARACTER_GROUP_TYPE_")),
            Icon = row.Asset("ItemIcon", "ItemIconSmall"),
            EffectName = effectName,
            Effects = effects,
            Ascensions = stages,
            LevelExpTable = levels,
            Refinements = refinements,
            Stats = last is null ? [] : ArcStats(levels, data.S("BreakthroughPackId"), last.Stage, last.MaxLevel),
            Requirements = Requirements.Merge(effects.SelectMany(e => Requirements.FromText(e.En, _catalog))),
        };
    });

    List<StatRange> ArcStats(string levels, string stages, int lastStage, int maxLevel)
    {
        var low = Values(1, 0);
        var high = Values(maxLevel, lastStage);
        return [.. high.Select(h => new StatRange(h.Key, low.GetValueOrDefault(h.Key), h.Value))];

        Dictionary<string, double> Values(int level, int stage)
        {
            var sum = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var pack in (string[])[T("DT_ForkUpgradeData")[$"{levels}_{level}"].S("ModifyPack"), T("DT_ForkBreakthroughData")[$"{stages}_{stage}"].S("ModifyPackID")])
                foreach (var m in Row("DT_ForkModifyData", pack).A("ModifyData"))
                    if (m.S("PropName") is { Length: > 0 } stat) sum[stat] = Math.Round(sum.GetValueOrDefault(stat) + m.D("PropValue"), 6);
            return sum;
        }
    }

    // --- characters ---

    void BuildCharacters()
    {
        // All forms of one character share the item that awakens them. The game also keeps copies for quests and
        // bosses: they are never public. A character that is not out yet is the only one with its item.
        var groups = T("DT_Character").Rows.GroupBy(r => ParseId(r.Row.O("ElementData").S("AwakenCostItem"), r.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var forms = group.OrderByDescending(r => r.Row.O("ElementData").B("bIsPublic")).ThenBy(r => r.Id.Length).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
            var main = forms[0];
            Try($"DT_Character/{main.Id}", () => _catalog.Characters[main.Id] = BuildCharacter(main.Id, main.Row));
            foreach (var other in forms.Skip(1).Where(f => f.Row.O("ElementData").B("bIsPublic")))
                Try($"DT_Character/{other.Id}", () => _catalog.OtherForms[other.Id] = BuildCharacter(other.Id, other.Row) with { FormOf = main.Id });
        }
        static string ParseId(string cost, string fallback) => cost == "" ? fallback : cost.Split(':')[0];
    }

    Character BuildCharacter(string id, JsonElement row)
    {
        var data = row.O("ElementData");
        var skills = Skills(id);
        var awakenCost = ParseCost(CostText("DT_Character", data, "AwakenCostItem"));
        var (awakenings, resonances) = Awakenings(id, awakenCost, data.I("MaxAwakenLevel"), skills);
        var slots = Row("DT_CharacterEquipmentSlotsData", data.S("EquipmentSlotID"));
        var release = ReleaseTime(data);
        var exp = data.S("UpgradePackId");
        if (!_catalog.ExpTables.ContainsKey(exp)) _warnings.Add($"{id}: no experience table {exp}");

        return new Character
        {
            Id = id,
            Name = _texts.Name(row.O("ItemName"), AssetName(data) ?? id),
            Rarity = RarityOf(row),
            ElementId = data.Enum("CharacterElementType", ElementPrefix),
            ArcTypeId = ArcType(data.Enum("CharacterGroupType", "CHARACTER_GROUP_TYPE_")),
            BondId = data.S("LikeabilityID"),
            MaxBond = T("DT_LikeabilityRoleData")[data.S("LikeabilityID")].A("LevelInfo").Count(),
            Icon = row.Asset("ItemIconBig", "ItemIcon"),
            Portrait = data.Asset("AbilityUIIcon", "CharacterIllustration"),
            Tags = [.. row.A("PlayerViewTagArray").Select(t => new Label(t.O("TagText").S("Key"), _texts.Get(t.O("TagText")), t.Asset("TagIcon"))).Where(t => t.Name.En != "")],
            Released = data.B("bIsPublic") || release <= _now,
            ReleasesAt = data.B("bIsPublic") ? null : release,
            Ascensions = Ascensions("DT_CharacterBreakthroughDataTable", data.S("BreakthroughPackId"), "MaxCharacterLevel"),
            LevelExpTable = exp,
            Skills = skills,
            Awakenings = awakenings,
            Resonances = resonances,
            CityAbilities = CityAbilities(id),
            Grid = [.. slots.Strings("EquipmentSlots").Select(line => line.Split(',').Select(c => int.TryParse(c, out var cell) ? cell : -1).ToArray())],
            GridBonus = GridBonus(slots),
            GridBonusCells = slots.I("OwnerGridCount"),
        };
    }

    /// <summary>"…/player_078_Nitsa.player_078_Nitsa_C" gives "Nitsa": better than a number while no name is known.</summary>
    static string? AssetName(JsonElement data)
    {
        var path = data.Asset("CharacterActorClass");
        if (path is null) return null;
        var name = path[(path.LastIndexOf('/') + 1)..].Split('.')[0].Split('_')[^1];
        return name.Length > 1 && char.IsLetter(name[0]) ? char.ToUpperInvariant(name[0]) + name[1..] : null;
    }

    static DateTime? ReleaseTime(JsonElement data)
    {
        if (!data.B("bCheckShowTime")) return null;
        var t = data.O("ShowTime").O("OverseaTime");
        try { return t.I("Year") < 2000 ? null : new DateTime(t.I("Year"), t.I("Month"), t.I("Day"), t.I("Hour"), t.I("minute"), t.I("Second"), DateTimeKind.Utc); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    Text? GridBonus(JsonElement slots)
    {
        var text = _texts.Get(slots.O("Desc"));
        if (text.En == "") return null;
        var bonus = Row("DT_EquipmentModifySlotsEffect", slots.S("ModifyPropID")).A("ModifyData").FirstOrDefault();
        var stat = _catalog.Stats.GetValueOrDefault(bonus.S("PropName"));
        if (stat is null) return null;
        return Texts.Fill(text, [new Fill(0, Text: stat.Name), new Fill(bonus.D("PropValue"), Percent: stat.Percent)], out _);
    }

    List<Skill> Skills(string character)
    {
        var config = Row("DT_CharacterAbilityConfig", character);
        var result = new List<Skill>();
        Add("CharacterAbilityList", SkillKind.Active, 0);
        Add("PassiveAbilityList", SkillKind.Passive, 100);
        Add("PeculiarityList", SkillKind.Passive, 200);
        return [.. result.OrderBy(s => s.Order)];

        void Add(string list, SkillKind kind, int offset)
        {
            foreach (var (id, value) in config.Map(list))
                Try($"{character}/{id}", () =>
                {
                    var tips = T("DT_GameplayAbilityTipsData")[id];
                    if (tips.ValueKind != JsonValueKind.Object) { _warnings.Add($"{character}: no texts for skill {id}"); }
                    // "Level" is the level the step starts from; a passive starts from 0, which means locked.
                    var steps = value.A("LevelsCostItems").Select(s => new SkillStep(s.I("Level") + 1, s.I("RequireTupoLevel"), s.I("RequireAwakenLevel"), CostItems(s))).OrderBy(s => s.ToLevel).ToList();
                    var description = SkillText(tips);
                    var requirements = new List<Requirement>();
                    if (kind == SkillKind.Passive && steps.Count > 0)
                    {
                        if (steps[0].NeedsAscension > 0) requirements.Add(Requirements.Of(RequirementKind.Ascension, steps[0].NeedsAscension));
                        if (steps[0].NeedsAwakening > 0) requirements.Add(Requirements.Of(RequirementKind.Awakening, steps[0].NeedsAwakening));
                    }
                    requirements.AddRange(Requirements.FromText(description.En, _catalog));
                    result.Add(new Skill
                    {
                        Id = id,
                        Kind = kind,
                        Order = offset + value.I("AbilityIndex"),
                        Name = _texts.Name(tips.O("Name"), id),
                        Description = description,
                        Icon = tips.Asset("icon"),
                        Steps = steps,
                        MaxLevel = steps.Count == 0 ? 1 : steps[^1].ToLevel,
                        Requirements = Requirements.Merge(requirements),
                    });
                });
        }
    }

    Text SkillText(JsonElement tips)
    {
        var en = new List<string>();
        var de = new List<string>();
        // ADT_AFFIX is a line of poetry, not an effect.
        foreach (var part in tips.A("AbilityDescription").Where(p => p.Enum("AbilityDesType") != "ADT_AFFIX"))
        {
            var title = _texts.Get(part.O("DescriptionTitle"));
            var text = _texts.Get(part.O("Description"));
            if (text.En == "") continue;
            en.Add(title.En == "" ? text.En : $"{title.En}\n{text.En}");
            de.Add(title.En == "" ? text.In("de") : $"{title.In("de")}\n{text.In("de")}");
        }
        return en.Count == 0 ? Text.Empty : new Text(string.Join("\n\n", en), string.Join("\n\n", de));
    }

    (List<Awakening>, List<Awakening>) Awakenings(string character, List<Cost> cost, int max, List<Skill> skills)
    {
        var awakenings = new List<Awakening>();
        var resonances = new List<Awakening>();
        var effects = _tables.Where(t => t.Key.Contains("AwakenEffect", StringComparison.OrdinalIgnoreCase)).Select(t => t.Value[character])
            .FirstOrDefault(r => r.ValueKind == JsonValueKind.Object).A("AwakenEffectStructList").ToList();
        if (effects.Count == 0) _warnings.Add($"{character}: no awakenings");
        foreach (var effect in effects)
        {
            var resonance = effect.Enum("AwakenType").Contains("Resonance", StringComparison.OrdinalIgnoreCase);
            // "Effect3" is the third awakening, "resonance_3" comes with the third.
            var digits = new string([.. effect.S("EffectID").Reverse().TakeWhile(char.IsAsciiDigit).Reverse()]);
            var order = int.TryParse(digits, out var n) ? n : awakenings.Count + 1;
            // Damage values follow the level of a skill: shown from level 1 to its highest.
            var values = effect.Strings("GEIdArray").Select(id => Damage(id)).TakeWhile(v => v is not null).Select(v => v!.Value).ToList();
            var text = Texts.Fill(_texts.Get(effect.O("Desc")), values, out var complete);
            if (!complete) _warnings.Add($"{character}: a number is missing in {effect.S("EffectID")}");
            var requirements = Requirements.FromText(text.En, _catalog).ToList();
            if (resonance) requirements.Insert(0, Requirements.Of(RequirementKind.Awakening, order));
            (resonance ? resonances : awakenings).Add(new Awakening
            {
                Order = order,
                Name = _texts.Name(effect.O("Title"), effect.S("EffectID")),
                Description = text,
                Icon = effect.Asset("AwakenIcon"),
                Cost = resonance ? [] : [.. cost],
                Requirements = Requirements.Merge(requirements),
            });
        }
        if (max > 0 && awakenings.Count > 0 && awakenings.Count != max) _warnings.Add($"{character}: {awakenings.Count} awakenings, the game says {max}");
        return ([.. awakenings.OrderBy(a => a.Order)], [.. resonances.OrderBy(a => a.Order)]);

        Fill? Damage(string id)
        {
            var row = T("DT_SkillDamageData")[id];
            var rates = row.A("AtkRateBaseArray").Where(v => v.ValueKind == JsonValueKind.Number).Select(v => v.GetDouble()).ToList();
            if (rates.Count == 0) return null;
            var levels = skills.FirstOrDefault(s => s.Id.Equals(row.S("GAName"), StringComparison.OrdinalIgnoreCase))?.MaxLevel ?? 1;
            return new Fill(rates[0], rates[Math.Clamp(levels, 1, rates.Count) - 1], true);
        }
    }

    List<CityAbility> CityAbilities(string character)
    {
        var result = new List<CityAbility>();
        foreach (var (id, value) in T("DT_CharacterAbilityConfig")[character].Map("CityList").OrderBy(c => c.Value.I("AbilityIndex")))
            Try($"{character}/{id}", () =>
            {
                var group = Row("DT_CharacterAbilityCityGroupConfig", id);
                var costs = value.A("LevelsCostItems").DistinctBy(s => s.I("Level")).ToDictionary(s => s.I("Level") + 1);
                var levels = group.A("AbilityCityAttributeArray").Select((a, i) =>
                {
                    var level = a.I("AttributeLevel") is > 0 and var n ? n : i + 1;
                    var step = costs.GetValueOrDefault(level);
                    var text = _texts.Get(a.O("Description"));
                    var requirements = new List<Requirement>();
                    if (step.I("RequireTupoLevel") is > 0 and var ascension) requirements.Add(Requirements.Of(RequirementKind.Ascension, ascension));
                    if (step.I("RequireAwakenLevel") is > 0 and var awakening) requirements.Add(Requirements.Of(RequirementKind.Awakening, awakening));
                    var unlockedBy = requirements.Count == 0 ? null : requirements[0].Description;
                    requirements.AddRange(Requirements.FromText(text.En, _catalog));
                    return new CityAbilityLevel(level, text, unlockedBy) { Cost = CostItems(step), Requirements = Requirements.Merge(requirements) };
                }).ToList();
                result.Add(new CityAbility { Id = id, Name = _texts.Name(group.O("AbilityName"), id), Icon = group.Asset("icon"), Levels = levels });
            });
        return result;
    }

    // --- the game's own recommendations ---

    void BuildGuides()
    {
        foreach (var character in _catalog.Characters.Values.Concat(_catalog.OtherForms.Values).ToList())
        {
            var guide = T("DT_CultivationGuideData")[character.Id];
            var plan = T("DT_EquipmentPlanData")[character.Id];
            if (guide.ValueKind != JsonValueKind.Object && plan.ValueKind != JsonValueKind.Object) { _warnings.Add($"{character.Id}: no recommendation"); continue; }
            Try($"recommendation {character.Id}", () =>
            {
                // One entry per world level. The last one is the goal for a finished character.
                var goal = guide.A("WorldLevelRecommendList").LastOrDefault();
                var levels = goal.A("SkillRecommendGradeList").Where(s => s.S("AbilityId") != "")
                    .Select(s => (Id: OwnSkill(character, s.S("AbilityId")), Level: s.I("RecommendLevel"))).ToList();
                var core = plan.S("CoreID") is { Length: > 0 } id ? id : goal.S("CoreID");
                var set = _catalog.Gear.GetValueOrDefault(core)?.SetId;
                var sub = plan.Strings("RecommendAttrList").ToList();
                if (sub.Count == 0) sub = [.. guide.Strings("RecommendAttrList")];
                var build = new Build
                {
                    Id = $"game-{character.Id}",
                    Source = BuildSource.Game,
                    FetchedAt = _now,
                    CharacterId = character.Id,
                    Name = new Text("In-game recommendation", "Empfehlung im Spiel"),
                    Roles = [.. character.Tags.Select(t => t.Name.En.ToLowerInvariant())],
                    Arcs = [.. guide.A("RecommendForkList").Where(f => f.S("ForkItemId") != "").Select((f, i) => new Pick(f.S("ForkItemId"), i == 0 ? "best" : null))],
                    Sets = set is null ? [] : [new Pick(set)],
                    MainStats = [.. plan.Strings("CoreMainAttrList")],
                    SubStats = [.. sub.Select(s => new List<string> { s })],
                    Layout = Layout(character, plan),
                    SkillPriority = [.. levels.Select(s => s.Id)],
                    Level = Positive(goal.I("CharacterRecommendLevel")),
                    ArcLevel = Positive(goal.I("ForkRecommendLevel")),
                    GearLevel = Positive(plan.I("EquipmentLvl")) ?? Positive(goal.I("EquipLvl")),
                };
                foreach (var (skill, level) in levels) build.SkillLevels[skill] = level;
                foreach (var arc in build.Arcs.Where(a => !_catalog.Arcs.ContainsKey(a.Id))) _warnings.Add($"{character.Id}: recommendation names an unknown arc {arc.Id}");
                _catalog.GameBuilds.Add(build);
            });
        }
        static int? Positive(int value) => value > 0 ? value : null;
    }

    /// <summary>The recommendation for one form can name the skills of the other form. They match by their place.</summary>
    string OwnSkill(Character character, string skill)
    {
        if (character.Skills.Any(s => s.Id.Equals(skill, StringComparison.OrdinalIgnoreCase))) return skill;
        var main = character.FormOf ?? character.Id;
        var order = _catalog.Characters.Values.Concat(_catalog.OtherForms.Values).Where(c => (c.FormOf ?? c.Id) == main)
            .SelectMany(c => c.Skills).FirstOrDefault(s => s.Id.Equals(skill, StringComparison.OrdinalIgnoreCase))?.Order;
        if (character.Skills.FirstOrDefault(s => s.Order == order) is { } own) return own.Id;
        _warnings.Add($"{character.Id}: recommendation names an unknown skill {skill}");
        return skill;
    }

    /// <summary>The plan is the console grid with a module's id in the cell where the module's own cell (0,0) lies.</summary>
    List<PlacedModule> Layout(Character character, JsonElement plan)
    {
        var result = new List<PlacedModule>();
        var used = new HashSet<Cell>();
        var fits = true;
        foreach (var (line, row) in plan.Strings("EquipmentSlots").Select((l, i) => (l, i)))
            foreach (var (value, column) in line.Split(',').Select((v, i) => (v.Trim(), i)))
            {
                if (value is "0" or "-1" or "") continue;
                if (!_catalog.Gear.TryGetValue(value, out var gear)) { _warnings.Add($"{character.Id}: layout names unknown gear {value}"); continue; }
                var cells = gear.Shape.Select(c => new Cell(row + c.Row, column + c.Column)).ToList();
                foreach (var cell in cells)
                    fits &= used.Add(cell) && cell.Row >= 0 && cell.Row < character.Grid.Length && cell.Column >= 0
                        && cell.Column < character.Grid[cell.Row].Length && character.Grid[cell.Row][cell.Column] != -1;
                result.Add(new PlacedModule(gear.Id, cells));
            }
        if (!fits) _warnings.Add($"{character.Id}: the recommended layout does not fit the console");
        return result;
    }
}
