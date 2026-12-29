using System.Buffers;
using System.Buffers.Binary;

namespace NtePlanner.Core.Decode;

/// <summary>A run of bits that may hold records: a message, or what was packed inside one.</summary>
public sealed record Block(byte[] Data, int Bits, bool Unpacked);

/// <summary>A text found by its shape: length in front, clean characters, a zero at the end.</summary>
/// <param name="Start">Position of the length.</param>
/// <param name="End">Position after the closing zero.</param>
public readonly record struct FoundText(int Start, int End, string Value);

/// <summary>
/// Finds things in messages without knowing the message. The game writes bits without padding and changes its
/// function numbers with every version, so positions are never assumed.
/// </summary>
public static class Search
{
    /// <summary>All texts of 1 to 126 plain characters, by position. Texts inside one another are all reported.</summary>
    public static List<FoundText> Texts(ReadOnlySpan<byte> data, int bits)
    {
        var found = new List<FoundText>();
        if (bits < 48) return found;
        var rented = ArrayPool<byte>.Shared.Rent((bits >> 3) + 1);
        try
        {
            for (var shift = 0; shift < 8; shift++)
            {
                var size = bits - shift >> 3;
                var view = rented.AsSpan(0, size);
                BitReader.Copy(data, shift, size * 8, view);
                for (var at = 0; at + 6 <= size; at++)
                {
                    var next = view[(at + 1)..].IndexOf([(byte)0, (byte)0, (byte)0]);
                    if (next < 0) break;
                    at += next;
                    var length = view[at];
                    if (length is < 2 or > 127 || at + 4 + length > size || view[at + 3 + length] != 0) continue;
                    var raw = view.Slice(at + 4, length - 1);
                    if (raw.ContainsAnyExceptInRange((byte)' ', (byte)'~')) continue;
                    found.Add(new(at * 8 + shift, (at + 4 + length) * 8 + shift, System.Text.Encoding.ASCII.GetString(raw)));
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        return found;
    }

    /// <summary>
    /// Packed parts of a message, at any position: size in bytes, two flag bytes, unpacked size in bits, a checksum and an
    /// LZ4 block. The flags have always been 3 and 1 but are not relied on. What counts is that all sizes agree.
    /// </summary>
    public static List<Block> Packed(ReadOnlySpan<byte> data, int bits)
    {
        const int Header = 12, Largest = 4 << 20;
        var found = new List<Block>();
        if (bits < (Header + 8) * 8) return found;
        var rented = ArrayPool<byte>.Shared.Rent((bits >> 3) + 1);
        byte[]? target = null;
        try
        {
            for (var shift = 0; shift < 8; shift++)
            {
                var size = bits - shift >> 3;
                var view = rented.AsSpan(0, size);
                BitReader.Copy(data, shift, size * 8, view);
                for (var at = 0; at + Header + 8 <= size; at++)
                {
                    int packed = BinaryPrimitives.ReadUInt16LittleEndian(view[at..]);
                    if (packed < Header + 4 || at + 2 + packed > size || view[at + 7] != 0) continue;
                    var unpackedBits = BinaryPrimitives.ReadInt32LittleEndian(view[(at + 4)..]);
                    var unpacked = unpackedBits + 7 >> 3;
                    // Packing is only used where it helps, and LZ4 cannot do better than 255 to 1.
                    if (unpacked < packed / 2 || unpacked > Largest || unpacked > packed * 255L) continue;
                    if (target is null || target.Length < unpacked)
                    {
                        if (target is not null) ArrayPool<byte>.Shared.Return(target);
                        target = ArrayPool<byte>.Shared.Rent(unpacked);
                    }
                    var body = view.Slice(at + Header, packed - Header + 2);
                    if (!Lz4.Unpack(body, target.AsSpan(0, unpacked), out var read) || body.Length - read > 16) continue;
                    found.Add(new(target.AsSpan(0, unpacked).ToArray(), unpackedBits, true));
                    at += Header + read - 1;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
            if (target is not null) ArrayPool<byte>.Shared.Return(target);
        }
        return found;
    }
}
