using System.Diagnostics;
using NtePlanner.Core.Capture;
using NtePlanner.Core.Decode;
using static NtePlanner.Tests.Decode.Fake;

namespace NtePlanner.Tests.Decode;

public class LowLevelTests
{
    [Fact]
    public void ReadsBitsAtEveryPosition()
    {
        var random = new Random(1);
        for (var round = 0; round < 2000; round++)
        {
            var skip = random.Next(130);
            var width = random.Next(1, 65);
            var value = (ulong)random.NextInt64() ^ (ulong)random.NextInt64() << 1;
            if (width < 64) value &= (1UL << width) - 1;
            var w = new BitWriter().Bits(ulong.MaxValue, Math.Min(skip, 64)).Bits(0, Math.Max(0, skip - 64)).Bits(value, width).Packed(300_000).Name("Food", 11).Name(null).Text("");
            var r = new BitReader(w.Data, w.Count);
            r.Skip(skip);
            Assert.Equal(value, r.Bits(width));
            Assert.Equal(300_000u, r.Packed());
            Assert.Equal("Food_10", r.Name());
            Assert.Equal("#0", r.Name());
            Assert.Equal("", r.Text());
            Assert.Equal(0, r.Left);
            Assert.False(r.Failed);
            var from = random.Next(w.Count);
            var part = new BitReader(w.Data, w.Count, from).Take(w.Count - from);
            Assert.Equal(new BitWriter().Add(w.Data, w.Count - from, from).Data, part);
        }
    }

    [Fact]
    public void FailsQuietlyPastTheEnd()
    {
        var r = new BitReader([255, 255], 12);
        Assert.Equal(0u, r.UInt());
        Assert.True(r.Failed);
        Assert.False(r.Bit());
        Assert.True(new BitReader([1], 8, 9).Failed);
        Assert.True(new BitReader([1], 8, -1).Failed);
        Assert.Empty(new BitReader([1], 8).Take(int.MaxValue));
    }

    [Fact]
    public void UnpacksLz4AndRefusesGarbage()
    {
        var random = new Random(2);
        for (var round = 0; round < 300; round++)
        {
            var data = new byte[random.Next(1, 5000)];
            for (var i = 0; i < data.Length; i++) data[i] = (byte)(random.Next(4) == 0 ? random.Next(256) : i % 7);
            var packed = Lz4Pack(data);
            var target = new byte[data.Length];
            Assert.True(Lz4.Unpack(packed, target, out var read));
            Assert.Equal(data, target);
            Assert.Equal(packed.Length, read);
            Assert.False(Lz4.Unpack(packed.AsSpan(0, packed.Length / 2), target, out _));
            Assert.False(Lz4.Unpack(packed, new byte[data.Length + 1], out _));
        }
        for (var round = 0; round < 20_000; round++)
        {
            var junk = new byte[random.Next(64)];
            random.NextBytes(junk);
            Lz4.Unpack(junk, new byte[random.Next(500)], out _);
        }
    }

    [Fact]
    public void SequenceNumbersWrapAround()
    {
        // Far more packets and bunches than both counters hold.
        var s = new FakeServer(packet: 10, bunch: 3);
        for (var i = 0; i < 20_000; i++) s.Send(new BitWriter().Int(i));
        var got = new List<int>();
        var stream = new NtePlanner.Core.Decode.Stream(m => got.Add(new BitReader(m.Data, m.Bits).Int()));
        foreach (var p in s.Sent) stream.Feed(p.Time, p.Payload);
        Assert.Equal(Enumerable.Range(0, 20_000), got);
        Assert.Equal(20_000, stream.Stats.Clean);
        Assert.False(stream.Pending);
    }

    [Fact]
    public void JoinsUnreliablePiecesOnlyWhenNoneIsMissing()
    {
        var s = new FakeServer();
        s.Send(new BitWriter().Bits(1, 8), 9, reliable: false);
        s.Send(new BitWriter().Text(new string('x', 100)), 9, 200, reliable: false);
        foreach (var lose in new[] { -1, 3 })
        {
            var whole = 0;
            var stream = new NtePlanner.Core.Decode.Stream(m => { if (!m.Damaged && m.Bits == 840) whole++; });
            foreach (var p in s.Sent.Where((_, i) => i != lose)) stream.Feed(p.Time, p.Payload);
            stream.Finish(s.Time);
            Assert.Equal(lose < 0 ? 1 : 0, whole);
        }
    }

    [Fact]
    public void ForgetsPiecesThatNeverBecomeAMessage()
    {
        foreach (var reliable in new[] { true, false })
        {
            var s = new FakeServer();
            s.Send(new BitWriter().Text(new string('x', 100)), 9, 200, reliable);
            var damaged = 0;
            var stream = new NtePlanner.Core.Decode.Stream(m => { if (m.Damaged) damaged++; });
            foreach (var p in s.Sent.SkipLast(1)) stream.Feed(p.Time, p.Payload);
            stream.Advance(s.Time.AddSeconds(2.9));
            Assert.Equal((reliable, 0), (stream.Pending, damaged));
            stream.Advance(s.Time.AddSeconds(3.1));
            Assert.Equal((false, 1, 1), (stream.Pending, damaged, stream.Stats.LostMessages));
        }
    }

    /// <summary>Broken packets, broken records, pure noise: nothing may throw, hang or invent things.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public void SurvivesNoise(int seed)
    {
        var random = new Random(seed);
        var clock = Stopwatch.StartNew();
        var good = new FakeServer();
        for (var i = 0; i < 20; i++)
        {
            good.Send(Envelope(new BitWriter().U16(1).Character("1901", 1, modules: [("cell2_a", 60, [(1, 1), (1, 2)])]), random.Next(16)), random.Next(2, 6), random.Next(300, 6000));
            good.Send(new BitWriter().U16(2).Gear("cell2_a", 60, wearer: Id(1)).Arc("fork_a", 50));
            good.Send(new BitWriter().Bits(1, random.Next(1, 9)).Team("", ("1901", 1)).Team("x", ("1901", 1)).Bond("1901", 3).Bond("1902", 3), 4);
        }
        for (var round = 0; round < 15; round++)
        {
            var reader = new AccountReader();
            foreach (var p in good.Sent)
            {
                var bytes = p.Payload.ToArray();
                switch (random.Next(5))
                {
                    case 0: for (var i = random.Next(1, 12); i > 0; i--) bytes[random.Next(bytes.Length)] ^= (byte)(1 << random.Next(8)); break;
                    case 1: bytes = bytes[..random.Next(bytes.Length)]; break;
                    case 2: random.NextBytes(bytes); break;
                }
                reader.Feed(p with { Payload = bytes });
            }
            reader.IsComplete(good.Time.AddSeconds(20));
            reader.Finish();
            Assert.True(reader.Build().Characters.Count <= 5);
        }
        var readers = new RecordReader(NoKnownIds.Instance);
        for (var round = 0; round < 1500; round++)
        {
            // Records with flipped bits, handed straight to the readers.
            var w = new BitWriter().Bits(0, random.Next(20)).U16(3).Character("1901", 1).Gear("cell2_a", 60).Arc("fork_a", 50).Team("", ("1901", 1)).Bond("1901", 3).Text("Level").Text("IntProperty").Text("RoleName");
            var data = w.Data;
            for (var i = random.Next(40); i > 0; i--) data[random.Next(data.Length)] ^= (byte)(1 << random.Next(8));
            var block = new Block(data, random.Next(w.Count), random.Next(2) == 0);
            var texts = Search.Texts(block.Data, block.Bits);
            readers.Read(block, texts);
            PlayerState.Teams(block, texts);
            PlayerState.Bonds(block, texts);
            PlayerState.HunterLevel(block, texts);
            Search.Packed(block.Data, block.Bits);
            new Panel().Read(new(default, 5, true, true, false, block.Data, block.Bits), block);
        }
        foreach (var fill in new byte[] { 0, 1, 2, 0x55, 0xFF })
        {
            var data = new byte[200_000];
            Array.Fill(data, fill);
            Search.Texts(data, data.Length * 8);
            Search.Packed(data, data.Length * 8);
        }
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"took {clock.Elapsed}");
    }
}
