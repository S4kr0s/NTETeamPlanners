namespace NtePlanner.Core.Decode;

/// <summary>A place in a line-up: the character's id and instance. Empty places are left out.</summary>
public readonly record struct Member(string Id, ulong Instance);

/// <summary>Reads what the server says about the player besides the things owned.</summary>
static class PlayerState
{
    /// <summary>
    /// Saved line-ups: lists of the same length (4 places today) of a name and an instance number, one list per preset,
    /// empty presets included. Whether the names are characters is checked later, when the characters are known.
    /// </summary>
    public static List<(string Name, List<Member> Members)> Teams(Block block, List<FoundText> texts)
    {
        const int Shortest = 2, Longest = 8, Between = 1024;
        // An empty place is one packed byte with a flag bit, and an instance number of 0.
        const int EmptyPlace = 9 + 64;
        foreach (var t in texts)
        {
            if (t.Value.Length < 3) continue;
            for (var before = 0; before < Longest; before++)
            {
                var start = t.Start - 17 - before * EmptyPlace;
                if (start < 0) break;
                if (List(block, start, 0, out var size, out var end) is not { } first || size is < Shortest or > Longest) continue;
                var lists = new List<(int Start, int End, List<Member> Members)> { (start, end, first) };
                // The other lists stand at a fixed distance, but that distance is only known by looking.
                for (int at = start - 1, stop = start - Between; at >= Math.Max(0, stop); at--)
                    if (List(block, at, size, out _, out var last) is { } empty && last <= start)
                    {
                        lists.Insert(0, (at, last, empty));
                        start = at;
                        stop = at - Between;
                    }
                for (int at = end, from = end; at < block.Bits && at - from < Between; at++)
                {
                    if (List(block, at, size, out _, out end) is not { } next) continue;
                    lists.Add((at, end, next));
                    from = end;
                    at = end - 1;
                }
                // Between two lists stands nothing with a text but the name. Before the first one anything can, so there
                // the name has to be close.
                var teams = new List<(string, List<Member>)>();
                for (var i = 0; i < lists.Count; i++)
                    teams.Add((TeamName(block, i == 0 ? Math.Max(0, start - Between) : lists[i - 1].End, lists[i].Start, i == 0 ? NameToList : Between), lists[i].Members));
                return teams;
            }
        }
        return [];
    }

    /// <summary>From the end of a preset's name to its list: 64 bits today. An empty name ends there too, so nothing before that is one.</summary>
    const int NameToList = 96;

    /// <summary>A preset's own name, "" if it has none. Players write in every script, so this does not go by <see cref="Search.Texts"/>.</summary>
    static string TeamName(Block block, int from, int to, int distance)
    {
        for (var at = from; at < to; at++)
        {
            var r = new BitReader(block.Data, to, at);
            var text = r.Text(64);
            if (!r.Failed && text.Length > 1 && to - r.Position <= distance && !text.Contains('\uFFFD')) return text;
        }
        return "";
    }

    static List<Member>? List(Block block, int at, int expected, out int size, out int end)
    {
        end = at;
        var r = new BitReader(block.Data, block.Bits, at);
        size = r.UShort();
        if (r.Failed || size == 0 || size > 16 || expected > 0 && size != expected) return null;
        var members = new List<Member>();
        for (var i = 0; i < size; i++)
        {
            var id = r.Name();
            var instance = r.Bits(64);
            if (r.Failed) return null;
            // "#0" is the engine's built-in name "None".
            var empty = id is "#0" or "None";
            if (empty != (instance == 0) || id.Length == 0 || !empty && ((uint)instance == 0 || instance >> 32 == 0 || id[0] == '#')) return null;
            if (!empty) members.Add(new(id, instance));
        }
        end = r.Position;
        return members;
    }

    /// <summary>
    /// Bond levels: the bond id as text, affection points, level, then more fields that are only checked for their shape.
    /// </summary>
    public static List<(string Id, int Level)> Bonds(Block block, List<FoundText> texts)
    {
        var bonds = new List<(string, int)>();
        foreach (var t in texts)
        {
            if (t.Value.Length < 3 || !t.Value.All(char.IsAsciiLetterOrDigit)) continue;
            var r = new BitReader(block.Data, block.Bits, t.End);
            var points = r.Int();
            var level = r.Int();
            r.Skip(32);
            var flag = r.Byte();
            r.Text(64);
            r.Text(64);
            r.Skip(32);
            var stages = r.UInt();
            if (r.Failed || points is < 0 or > 10_000_000 || level is < 0 or > 50 || flag > 1 || stages > 50) continue;
            var valid = stages > 0;
            for (var i = 0; i < stages && valid; i++) valid = r.Byte() <= 1;
            if (valid && !r.Failed) bonds.Add((t.Value, level));
        }
        return bonds;
    }

    /// <summary>A value the server sends under its name: the name, its counter 0, a size of 4 bytes and the number.</summary>
    public static int? Number(Block block, List<FoundText> texts, string name)
    {
        foreach (var t in texts)
        {
            if (!t.Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            var r = new BitReader(block.Data, block.Bits, t.End);
            if (r.Int() == 0 && r.Int() == 4 && r.Int() is var value && !r.Failed) return value;
        }
        return null;
    }

    /// <summary>
    /// The hunter level stands in the description of the player's own co-op party, which exists when playing alone too.
    /// With other members in it, it is not clear which one is the player, so nothing is returned.
    /// </summary>
    public static int? HunterLevel(Block block, List<FoundText> texts)
    {
        if (!texts.Any(t => t.Value == "RoleName")) return null;
        int? level = null;
        for (var i = 0; i + 1 < texts.Count; i++)
        {
            if (texts[i].Value != "Level") continue;
            var type = texts.Skip(i + 1).FirstOrDefault(t => t.Start >= texts[i].End);
            if (type.Value != "IntProperty" || type.Start != texts[i].End) continue;
            // After the type: an index, the size in bytes, a flag byte and the number.
            var r = new BitReader(block.Data, block.Bits, type.End);
            r.Skip(32);
            if (r.Int() != 4 || r.Byte() != 0) continue;
            var value = r.Int();
            if (r.Failed || value is < 1 or > 1000) continue;
            if (level is not null) return null;
            level = value;
        }
        return level;
    }
}
