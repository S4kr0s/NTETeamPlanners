using NtePlanner.Core.Model;

namespace NtePlanner.Core.Decode;

/// <summary>One owned thing. Everything the player owns, from a character to a coin, starts with the same fields.</summary>
public record ItemRecord(ulong Instance, string Id, long Count, DateTime Acquired);

public sealed record CharacterRecord(ulong Instance, string Id, long Count, DateTime Acquired) : ItemRecord(Instance, Id, Count, Acquired)
{
    public int Level { get; init; }
    public int Ascension { get; init; }
    public int Awakening { get; init; }
    public ulong Arc { get; init; }
    public double Hp { get; init; }
    /// <summary>Skills, unlocked passives (level 1) and city abilities.</summary>
    public Dictionary<string, int> Skills { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool SkillsRead { get; init; }
    public List<(ulong Gear, Cell Cell)> Cells { get; init; } = [];
    /// <summary>Blueprint paths of a skill and an enemy, for a character who learns skills from enemies.</summary>
    public List<string> Learned { get; init; } = [];
}

public sealed record ArcRecord(ulong Instance, string Id, long Count, DateTime Acquired) : ItemRecord(Instance, Id, Count, Acquired)
{
    public int Level { get; init; }
    public int Ascension { get; init; }
    public int Refinement { get; init; }
    public ulong Wearer { get; init; }
}

public sealed record GearRecord(ulong Instance, string Id, long Count, DateTime Acquired) : ItemRecord(Instance, Id, Count, Acquired)
{
    public int Level { get; init; }
    public ulong Wearer { get; init; }
    public bool Locked { get; init; }
    public bool Discarded { get; init; }
    public List<string> MainStats { get; init; } = [];
    public List<StatValue> SubStats { get; init; } = [];
}

/// <summary>The records of one block.</summary>
/// <param name="Announced">How many records the server said it sends. It writes the number in front of every list.</param>
/// <param name="Incomplete">Records of a known kind whose data could not be read.</param>
public sealed record Batch(List<ItemRecord> Records, int Announced, int Incomplete);

/// <summary>
/// Reads owned things out of a block. A record is recognised by its own shape (name, instance number, count and a
/// believable date), and what it is by which of its parts are filled: a character part, an arc part or a gear part.
/// No id has to be known for that. Known ids are used when the shape of a record has moved in a new game version.
/// </summary>
public sealed class RecordReader(IKnownIds ids)
{
    static readonly long Oldest = new DateTime(2024, 1, 1).Ticks, Newest = new DateTime(2100, 1, 1).Ticks;
    /// <summary>Where the parts may start if a version adds or drops fields before them, in bits.</summary>
    static readonly int[] Shifts = [0, 16, 32, 48, 64, 96, 128, -16, -32, -64];
    /// <summary>The shift that worked last. All records of a version share it.</summary>
    int shift;

    readonly record struct Head(int Start, int End, ulong Instance, string Id, long Count, DateTime Acquired);

    public Batch Read(Block block) => Read(block, Search.Texts(block.Data, block.Bits));

    public Batch Read(Block block, List<FoundText> texts)
    {
        var heads = new List<Head>();
        foreach (var t in texts)
        {
            if (heads.Count > 0 && t.Start < heads[^1].End) continue;
            if (ReadHead(block, t) is { } h) heads.Add(h);
        }
        if (heads.Count == 0) return new([], 0, 0);
        var announced = Lists(block, heads, out var listed);

        var records = new List<ItemRecord>(heads.Count);
        var incomplete = 0;
        var from = 0;
        for (var i = 0; i < heads.Count; i++)
        {
            var end = i + 1 < heads.Count ? heads[i + 1].Start : block.Bits;
            while (from < texts.Count && texts[from].Start < heads[i].End) from++;
            var to = from;
            while (to < texts.Count && texts[to].Start < end) to++;
            var inside = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(texts)[from..to];
            var kind = ids.KindOf(heads[i].Id);
            // Outside of a complete list only things that are known for sure are taken: saved data can look similar.
            if (listed[i] || kind != IdKind.Unknown)
            {
                var record = ReadParts(block, heads[i], kind, end, inside, out var whole);
                if (whole) records.Add(record);
                else if (listed[i]) incomplete++;
            }
            from = to;
        }
        return new(records, announced, incomplete);
    }

    /// <summary>
    /// Finds the lists: a number and that many records right after it. A message can hold several. Marks the records that
    /// belong to a list and returns how many were announced, including those of a list that is cut off.
    /// </summary>
    static int Lists(Block block, List<Head> heads, out bool[] listed)
    {
        listed = new bool[heads.Count];
        var announced = 0;
        for (var i = 0; i < heads.Count;)
        {
            var count = heads[i].Start < 16 ? 0 : (int)new BitReader(block.Data, block.Bits, heads[i].Start - 16).Bits(16);
            // A packed block is one list from start to end, so there the number is certain even if records are missing.
            var certain = block.Unpacked && heads[i].Start == 16;
            if (count == 0 || !certain && count > heads.Count - i) { i++; continue; }
            announced += count;
            for (var end = Math.Min(heads.Count, i + count); i < end; i++) listed[i] = true;
        }
        return announced;
    }

    static Head? ReadHead(Block block, FoundText t)
    {
        // The bit in front says "text follows" with 0.
        if (t.Start < 1 || t.Value.Length < 2) return null;
        var r = new BitReader(block.Data, block.Bits, t.Start - 1);
        var id = r.Name();
        var slot = r.UInt();
        var serial = r.UInt();
        var count = r.UInt();
        var expires = r.Long();
        var acquired = r.Long();
        if (r.Failed || slot is 0 or uint.MaxValue || serial is 0 or uint.MaxValue || count > int.MaxValue) return null;
        if (acquired < Oldest || acquired > Newest || expires < 0 || expires > DateTime.MaxValue.Ticks) return null;
        return new(t.Start - 1, r.Position, slot | (ulong)serial << 32, id, count, new DateTime(acquired, DateTimeKind.Utc));
    }

    ItemRecord ReadParts(Block block, Head h, IdKind kind, int end, ReadOnlySpan<FoundText> texts, out bool whole)
    {
        whole = true;
        var plain = new ItemRecord(h.Instance, h.Id, h.Count, h.Acquired);
        // Something used up is sent once more with a count of 0. Its parts no longer matter.
        if (h.Count == 0) return plain;
        var at = h.End + 64;
        if (Parts(block, h, end, at + shift, texts, kind) is { } found) return found;
        if (kind is IdKind.Character or IdKind.Arc or IdKind.Gear)
        {
            foreach (var s in Shifts)
                if (s != shift && Parts(block, h, end, at + s, texts, kind) is { } moved) { shift = s; return moved; }
            whole = false;
        }
        return plain;
    }

    static ItemRecord? Parts(Block block, Head h, int end, int at, ReadOnlySpan<FoundText> texts, IdKind kind)
    {
        // Three lists follow, of which at most one has an entry: character data, arc data, gear data.
        var r = new BitReader(block.Data, end, at);
        ItemRecord? record = null;
        if (r.UShort() == 1) record = ReadCharacter(block, h, end, r, texts);
        else if (r.UShort() == 1) record = ReadArc(h, r);
        else if (r.UShort() == 1) record = ReadGear(block, h, end, r, texts);
        return kind switch
        {
            IdKind.Character => record as CharacterRecord,
            IdKind.Arc => record as ArcRecord,
            IdKind.Gear => record as GearRecord,
            _ => record,
        };
    }

    static bool Reference(ulong value) => value == 0 || (uint)value is not (0 or uint.MaxValue) && value >> 32 is not (0 or uint.MaxValue);

    static ArcRecord? ReadArc(Head h, BitReader r)
    {
        var level = r.Int();
        var ascension = r.Int();
        var refinement = r.Int();
        r.Bit();
        var wearer = r.Bits(64);
        if (r.Failed || level is < 1 or > 200 || ascension is < 0 or > 20 || refinement is < 1 or > 20 || !Reference(wearer)) return null;
        return new(h.Instance, h.Id, h.Count, h.Acquired) { Level = level, Ascension = ascension, Refinement = refinement, Wearer = wearer };
    }

    static GearRecord? ReadGear(Block block, Head h, int end, BitReader r, ReadOnlySpan<FoundText> texts)
    {
        var level = r.Int();
        var wearer = r.Bits(64);
        r.Skip(32);
        var locked = r.Bit();
        var discarded = r.Bit();
        if (r.Failed || level is < 0 or > 200 || !Reference(wearer)) return null;
        // Main stats are a list of names, sub stats a list of names with a number, right behind each other.
        foreach (var t in texts)
        {
            if (t.Start - 17 < r.Position) continue;
            var s = new BitReader(block.Data, end, t.Start - 17);
            var main = Names(ref s, 8);
            var sub = main is null ? null : Values(ref s, 12);
            if (sub is null) continue;
            return new(h.Instance, h.Id, h.Count, h.Acquired)
            {
                Level = level, Wearer = wearer, Locked = locked, Discarded = discarded, MainStats = main!, SubStats = sub,
            };
        }
        return null;
    }

    static List<string>? Names(ref BitReader r, int most)
    {
        var count = r.UShort();
        if (count == 0 || count > most) return null;
        var list = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var name = r.Name();
            if (r.Failed || name.Length < 2) return null;
            list.Add(name);
        }
        return list;
    }

    static List<StatValue>? Values(ref BitReader r, int most)
    {
        var count = r.UShort();
        if (r.Failed || count > most) return null;
        var list = new List<StatValue>(count);
        for (var i = 0; i < count; i++)
        {
            var name = r.Name();
            var value = r.Float();
            if (r.Failed || name.Length < 2 || !float.IsFinite(value) || value < 0 || value > 1e6f) return null;
            // A 32-bit number holds about seven digits; more would only be noise.
            list.Add(new(name, Math.Round((double)value, value < 10 ? 6 : 3)));
        }
        return list;
    }

    static CharacterRecord? ReadCharacter(Block block, Head h, int end, BitReader r, ReadOnlySpan<FoundText> texts)
    {
        var level = r.Int();
        var ascension = r.Int();
        var arc = r.Bits(64);
        var awakening = r.Int();
        if (r.Failed || level is < 1 or > 200 || ascension is < 0 or > 20 || awakening is < 0 or > 20 || !Reference(arc)) return null;
        // Current HP as a share, then the final HP. A character that was never on the field still has the engine's 100.
        var share = r.Float();
        var hp = r.Float();
        if (r.Failed || share is not (>= 0 and <= 1.001f) || hp is not (> 100 and < 1e7f)) hp = 0;
        var skills = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var cells = new List<(ulong Gear, Cell Cell)>();
        var placed = new HashSet<ulong>();
        var learned = new List<string>();
        var read = false;
        var at = r.Position;
        foreach (var t in texts)
        {
            if (t.Start < at) continue;
            if (!read && Leveled(block, end, t, out var after) is { } main)
            {
                foreach (var (id, value) in main) skills[id] = value;
                read = true;
                at = after;
            }
            else if (GridCell(block, end, t) is { } cell)
            {
                cells.Add((cell.Gear, cell.Cell));
                if (cell.First) placed.Add(cell.Gear);
            }
            else if (t.Value.StartsWith("/Game/", StringComparison.Ordinal)) learned.Add(t.Value);
            else if (Abilities(block, end, t, out after) is { } more)
            {
                foreach (var (id, value) in more) skills.TryAdd(id, value);
                at = after;
            }
        }
        return new(h.Instance, h.Id, h.Count, h.Acquired)
        {
            Level = level, Ascension = ascension, Awakening = awakening, Arc = arc, Hp = hp, Skills = skills, SkillsRead = read,
            // Every module has one first cell. The cartridge is listed the same way, but without one: it has no place in the grid.
            Cells = [.. cells.Where(c => placed.Contains(c.Gear))],
            Learned = learned,
        };
    }

    /// <summary>The skill list: how many, then skill, type of skill and level for each.</summary>
    static List<(string, int)>? Leveled(Block block, int end, FoundText t, out int after)
    {
        after = 0;
        if (t.Start < 17) return null;
        var r = new BitReader(block.Data, end, t.Start - 17);
        var count = r.UShort();
        if (count is 0 or > 40) return null;
        var list = new List<(string, int)>();
        for (var i = 0; i < count; i++)
        {
            var name = r.Name();
            r.Name();
            var level = r.Int();
            if (r.Failed || name.Length < 3 || level is < 0 or > 100) return null;
            list.Add((name, level));
        }
        after = r.Position;
        return list;
    }

    /// <summary>Unlocked passives are a list of names, city abilities a list of names with levels. The names tell them apart.</summary>
    static List<(string, int)>? Abilities(Block block, int end, FoundText t, out int after)
    {
        after = 0;
        var city = t.Value.StartsWith("City_", StringComparison.OrdinalIgnoreCase);
        if (t.Start < 17 || !city && !t.Value.StartsWith("GA_", StringComparison.OrdinalIgnoreCase)) return null;
        var r = new BitReader(block.Data, end, t.Start - 17);
        var count = r.UShort();
        if (count is 0 or > 40) return null;
        var list = new List<(string, int)>();
        for (var i = 0; i < count; i++)
        {
            var name = r.Name();
            var level = city ? r.Int() : 1;
            if (r.Failed || name.Length < 3 || level is < 0 or > 100) return null;
            list.Add((name, level));
        }
        after = r.Position;
        return list;
    }

    /// <summary>A filled cell of the console: a 1, the module's id and instance, "first cell of the module", row and column.</summary>
    static (ulong Gear, Cell Cell, bool First)? GridCell(Block block, int end, FoundText t)
    {
        if (t.Start < 33) return null;
        var r = new BitReader(block.Data, end, t.Start - 33);
        if (r.Int() != 1) return null;
        r.Name();
        var gear = r.Bits(64);
        var first = r.Bit();
        var row = r.Int();
        var column = r.Int();
        if (r.Failed || gear == 0 || !Reference(gear) || row is < 0 or > 30 || column is < 0 or > 30) return null;
        return (gear, new(row, column), first);
    }
}
