using System.Buffers.Binary;
using System.Text;

namespace NtePlanner.Core.Decode;

/// <summary>
/// Reads bits, lowest first, at any position. Never throws: a read past the end gives 0 and sets <see cref="Failed"/>,
/// which stays set, so a caller can read a whole record and check once.
/// </summary>
public ref struct BitReader
{
    readonly ReadOnlySpan<byte> data;
    readonly int end;
    int position;

    public BitReader(ReadOnlySpan<byte> data, int bits, int start = 0)
    {
        this.data = data;
        end = (int)Math.Clamp(bits, 0, Math.Min(data.Length * 8L, int.MaxValue));
        position = start;
        if (start < 0 || start > end) { position = end; Failed = true; }
    }

    public bool Failed { get; private set; }
    public readonly int Position => position;
    public readonly int End => end;
    public readonly int Left => end - position;

    public ulong Bits(int count)
    {
        if (Failed || (uint)count > 64 || count > end - position) { Failed = true; return 0; }
        var value = Peek(data, position, count);
        position += count;
        return value;
    }

    /// <summary>Reads without any check but the array's own. The caller guarantees position + count is inside.</summary>
    internal static ulong Peek(ReadOnlySpan<byte> data, int position, int count)
    {
        if (count == 0) return 0;
        var at = position >> 3;
        var shift = position & 7;
        ulong value;
        if (at + 8 <= data.Length)
        {
            value = BinaryPrimitives.ReadUInt64LittleEndian(data[at..]) >> shift;
            if (shift + count > 64) value |= (ulong)data[at + 8] << 64 - shift;
        }
        else
        {
            value = 0;
            for (var i = shift + count - 1 >> 3; i >= 0; i--) value = value << 8 | data[at + i];
            value >>= shift;
        }
        return count == 64 ? value : value & (1UL << count) - 1;
    }

    public bool Bit() => Bits(1) != 0;
    public byte Byte() => (byte)Bits(8);
    public ushort UShort() => (ushort)Bits(16);
    public int Int() => (int)Bits(32);
    public uint UInt() => (uint)Bits(32);
    public long Long() => (long)Bits(64);
    public float Float() => BitConverter.UInt32BitsToSingle((uint)Bits(32));

    /// <summary>Unreal's packed integer: a "more follows" bit, then seven bits, up to five times.</summary>
    public uint Packed()
    {
        ulong value = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            var part = Bits(8);
            if (Failed) return 0;
            value |= part >> 1 << shift;
            if ((part & 1) == 0) return (uint)value;
        }
        Failed = true;
        return 0;
    }

    public void Skip(int count)
    {
        if (Failed || count < 0 || count > end - position) Failed = true;
        else position += count;
    }

    public byte[] Take(int bits)
    {
        if (Failed || bits < 0 || bits > end - position) { Failed = true; return []; }
        var copy = new byte[bits + 7 >> 3];
        Copy(data, position, bits, copy);
        position += bits;
        return copy;
    }

    /// <summary>Copies bits to the start of <paramref name="target"/>, the last byte filled up with zeros.</summary>
    internal static void Copy(ReadOnlySpan<byte> source, int position, int bits, Span<byte> target)
    {
        var at = position >> 3;
        var shift = position & 7;
        var size = bits + 7 >> 3;
        if (shift == 0) source.Slice(at, size).CopyTo(target);
        else
        {
            var i = 0;
            for (; i + 8 <= size && at + i + 9 <= source.Length; i += 8)
                BinaryPrimitives.WriteUInt64LittleEndian(target[i..],
                    BinaryPrimitives.ReadUInt64LittleEndian(source[(at + i)..]) >> shift | (ulong)source[at + i + 8] << 64 - shift);
            for (; i < size; i++)
                target[i] = (byte)(source[at + i] >> shift | (at + i + 1 < source.Length ? source[at + i + 1] << 8 - shift : 0));
        }
        if ((bits & 7) != 0) target[size - 1] &= (byte)((1 << (bits & 7)) - 1);
    }

    /// <summary>
    /// A text with its length in front. Unreal sends plain texts as bytes and others as UTF-16 with a negative length.
    /// Fails on anything that is no clean text, which is what makes a search for texts reliable.
    /// </summary>
    public string Text(int longest = 256)
    {
        var length = Int();
        if (Failed || length == 0) return "";
        var wide = length < 0;
        if (length == int.MinValue) { Failed = true; return ""; }
        var count = Math.Abs(length);
        if (count > longest || (long)count * (wide ? 16 : 8) > Left) { Failed = true; return ""; }
        var raw = Take(count * (wide ? 16 : 8));
        var text = (wide ? Encoding.Unicode : Encoding.Latin1).GetString(raw);
        if (text[^1] != '\0') { Failed = true; return ""; }
        text = text[..^1];
        foreach (var c in text) if (char.IsControl(c) && c is not ('\n' or '\r' or '\t')) { Failed = true; return ""; }
        return text;
    }

    /// <summary>
    /// An engine name: either a number for one of the engine's built-in names ("#123") or a text with a counter.
    /// The game sends <c>Food_10</c> as <c>Food</c> and 11.
    /// </summary>
    public string Name(int longest = 128)
    {
        if (Bit()) return $"#{Packed()}";
        var text = Text(longest);
        var number = UInt();
        if (number > 100_000_000) Failed = true;
        return Failed ? "" : number == 0 ? text : $"{text}_{number - 1}";
    }
}
