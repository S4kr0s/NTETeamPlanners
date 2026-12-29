namespace NtePlanner.Core.Decode;

/// <summary>Unpacks one raw LZ4 block.</summary>
public static class Lz4
{
    /// <summary>
    /// Fills <paramref name="target"/> completely or says no. Data after the point where the target is full is ignored:
    /// the game adds a few bytes there. <paramref name="read"/> is how far the block was read.
    /// </summary>
    public static bool Unpack(ReadOnlySpan<byte> source, Span<byte> target, out int read)
    {
        int from = 0, to = 0;
        read = 0;
        while (from < source.Length)
        {
            var token = source[from++];
            if (!Length(source, ref from, token >> 4, out var literals)) return false;
            var fits = Math.Min(literals, target.Length - to);
            if (fits > source.Length - from) return false;
            source.Slice(from, fits).CopyTo(target[to..]);
            from += fits;
            to += fits;
            if (to == target.Length) { read = from; return true; }
            if (source.Length - from < 2) return false;
            var back = source[from] | source[from + 1] << 8;
            from += 2;
            if (back == 0 || back > to || !Length(source, ref from, token & 15, out var match)) return false;
            match = Math.Min(match + 4, target.Length - to);
            // The areas may overlap on purpose, so this goes byte by byte.
            for (var i = 0; i < match; i++, to++) target[to] = target[to - back];
            if (to == target.Length) { read = from; return true; }
        }
        return false;
    }

    static bool Length(ReadOnlySpan<byte> source, ref int from, int start, out int length)
    {
        length = start;
        if (start != 15) return true;
        while (from < source.Length)
        {
            var more = source[from++];
            length += more;
            if (more != 255) return true;
            if (length > 1 << 28) return false;
        }
        return false;
    }
}
