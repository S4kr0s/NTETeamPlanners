namespace NtePlanner.Core.Decode;

/// <summary>
/// Final values of the characters on the field. The server only sends them for the active team, as properties with a number
/// instead of a name, and the numbers move when a version adds an attribute. So a set of numbers is only used when the
/// result fits what is known from elsewhere: the HP in the character record and the crit values of the worn gear.
/// </summary>
sealed class Panel
{
    sealed record Layout(int CritRate, int CritDamage);
    static readonly Layout[] Layouts = [new(26, 34), new(24, 32)];

    readonly Dictionary<int, float> basics = [], finals = [];
    /// <summary>Positions in the message that opened this character's channel, searched once the characters are known.</summary>
    Block? opening;

    /// <summary>True if the message held values.</summary>
    public bool Read(Message message, Block block)
    {
        var any = false;
        for (var at = 0; at + 200 < block.Bits; at++)
        {
            // Property 1 or 18 first. Checking one byte keeps this cheap.
            var head = BitReader.Peek(block.Data, at, 8);
            if (head is not (2 or 36)) continue;
            var run = Run(block, at);
            if (run.Count < 4) continue;
            var target = head == 2 && run.TryGetValue(2, out var b) && b == run[1] && b >= 100 ? basics
                : head == 36 && run.TryGetValue(19, out var x) && run.TryGetValue(20, out var y) && x == run[18] && y == x && x >= 100 ? finals : null;
            if (target is null) continue;
            foreach (var (k, v) in run) target[k] = v;
            any = true;
            at += run.Count * 40 - 1;
        }
        if (message.Opens) opening = block;
        return any;
    }

    static Dictionary<int, float> Run(Block block, int at)
    {
        var run = new Dictionary<int, float>();
        var r = new BitReader(block.Data, block.Bits, at);
        var last = 0u;
        while (true)
        {
            var number = r.Packed();
            var value = r.Float();
            if (r.Failed || number <= last || number - last > 60 || !float.IsFinite(value) || value != 0 && Math.Abs(value) is < 1e-4f or > 1e8f) return run;
            run[(int)number] = value;
            last = number;
        }
    }

    /// <summary>The character is named by its two instance numbers, sent as two properties in a row.</summary>
    public CharacterRecord? Owner(IEnumerable<CharacterRecord> characters)
    {
        if (opening is not { } block || basics.Count == 0) return null;
        foreach (var c in characters)
            for (var at = 0; at + 72 <= block.Bits; at++)
                if (BitReader.Peek(block.Data, at, 32) == (uint)c.Instance && BitReader.Peek(block.Data, at + 40, 32) == c.Instance >> 32) return c;
        return null;
    }

    /// <summary>HP and attack always come with the finals. Crit values only if a known numbering fits.</summary>
    public (double Hp, double Attack, double? CritRate, double? CritDamage)? Values(double gearCritRate, double gearCritDamage)
    {
        if (!finals.TryGetValue(18, out var hp) || !finals.TryGetValue(23, out var attack) || attack < 1) return null;
        foreach (var l in Layouts)
        {
            var rate = basics.GetValueOrDefault(l.CritRate);
            var damage = basics.GetValueOrDefault(l.CritDamage);
            if (rate < 0.04 + gearCritRate || rate > 0.7 + gearCritRate * 3 + 1 || damage < 0.45 + gearCritDamage || damage > 8) continue;
            return (hp, attack, rate, damage);
        }
        return (hp, attack, null, null);
    }
}
