using NtePlanner.Core.Capture;
using NtePlanner.Core.Decode;
using NtePlanner.Core.Model;
using static NtePlanner.Tests.Decode.Fake;

namespace NtePlanner.Tests.Decode;

public class AccountReaderTests
{
    sealed class Ids : IKnownIds
    {
        public IdKind KindOf(string id) => id.StartsWith("fork_") ? IdKind.Arc : id.StartsWith("cell") ? IdKind.Gear : id.Length == 4 && id[0] == '1' ? IdKind.Character : IdKind.Unknown;
        public string? CharacterForBond(string id) => id == "1905" ? "1902" : null;
    }

    static BitWriter List(int count) => new BitWriter().U16(count);

    /// <summary>A small but complete login.</summary>
    static FakeServer Login(FakeServer s)
    {
        s.Send(new BitWriter().Bits(1, 77));
        s.Send(Envelope(List(2)
            .Character("1901", 1, arc: Id(50), passives: ["GA_Test_Passive_1"], city: [("City_Ability_test_01", 5), ("City_Ability_test_02", 2)], modules: [("cell2_a", 60, [(2, 3), (2, 4)])])
            .Character("1902", 2, level: 40, ascension: 2, awakening: 0)));
        var teams = new BitWriter().Bits(9, 50);
        foreach (var t in new (string, (string, uint)[])[] { ("", [("1901", 1), ("1902", 2)]), ("", []), ("Boss", [("1902", 2)]) }) teams.Team(t.Item1, t.Item2);
        s.Send(teams, 4);
        s.Send(new BitWriter().Bits(1, 9).U16(4).Name("1902").Long(Id(2)).Name("1901").Long(Id(1)).Name(null).Long(0).Name(null).Long(0), 4);
        s.Send(new BitWriter().Bits(1, 3).Bond("1901", 10).Bond("1905", 4), 4);
        s.Send(new BitWriter().Bits(1, 5).Text("TycoonLevel").Int(0).Int(4).Int(45).Text("MaxWorldLevel").Int(0).Int(4).Int(7), 4);
        s.Send(new BitWriter().Bits(1, 2).Text("RoleName").Text("StrProperty").Int(0).Text("Tester").Text("Level").Text("IntProperty").Int(0).Int(4).Bits(0, 8).Int(60), 4);
        var items = List(15);
        for (var i = 0; i < 15; i++) items.Item("Coin", (uint)(100 + i), 10 + i, i + 1);
        s.Send(Envelope(items));
        s.Send(List(2).Gear("cell2_a", 60, wearer: Id(1), locked: true).Gear("Set_orange", 61, level: 0, main: ["CritBase"]));
        s.Send(List(2).Arc("fork_a", 50, 80, 6, 5, Id(1)).Arc("fork_a", 51, 1, 0));
        return s;
    }

    static AccountReader Read(IEnumerable<UdpPacket> packets, IKnownIds? ids = null, bool finish = true)
    {
        var r = new AccountReader(ids);
        foreach (var p in packets) r.Feed(p);
        if (finish) r.Finish();
        return r;
    }

    static void CheckLogin(Account a)
    {
        Assert.Equal(["1901", "1902"], a.Characters.Select(c => c.Id));
        var c = a.Characters[0];
        Assert.Equal((80, 6, 2), (c.Level, c.Ascension, c.Awakening));
        Assert.Equal(new Dictionary<string, int> { ["GA_Test_Melee"] = 10, ["GA_Test_Skill"] = 7, ["GA_Test_Passive_1"] = 1, ["City_Ability_test_01"] = 5, ["City_Ability_test_02"] = 2 }, c.Skills);
        Assert.Equal(10, c.Bond);
        Assert.Equal(20001, c.Stats["HPMaxAdd"]);
        Assert.Equal((40, 2, 0), (a.Characters[1].Level, a.Characters[1].Ascension, a.Characters[1].Awakening));
        Assert.Equal(("fork_a", 80, 6, 5, "1901"), (a.Arcs[0].Id, a.Arcs[0].Level, a.Arcs[0].Ascension, a.Arcs[0].Refinement, a.Arcs[0].CharacterId));
        Assert.Null(a.Arcs[1].CharacterId);
        var g = a.Gear.Single(g => g.Id == "cell2_a");
        Assert.Equal((20, "1901", true), (g.Level, g.CharacterId, g.Locked));
        Assert.Equal(["AtkAdd", "HPMaxAdd"], g.MainStats);
        Assert.Equal([new("CritBase", 0.05), new("AtkUp", 0.025)], g.SubStats);
        Assert.Equal([new(2, 3), new(2, 4)], g.Cells);
        Assert.Empty(a.Gear.Single(g => g.Id == "Set_orange").Cells);
        Assert.Equal(15, a.Items.Count);
        Assert.Equal(24, a.Items["Coin_14"]);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void ReadsLoginInBothPacketLayouts(bool longInfo)
    {
        var a = Read(Login(new(longInfo: longInfo)).Sent, new Ids()).Build();
        CheckLogin(a);
        Assert.Equal(4, a.Characters[1].Bond);
        Assert.Empty(a.Gaps);
        Assert.Equal((60, 45, 7), (a.HunterLevel, a.TycoonLevel, a.WorldLevel));
        Assert.Equal(["1902", "1901"], a.ActiveTeam);
        // An empty preset is left out but keeps its number.
        Assert.Equal(["Team 1", "Boss"], a.Teams.Select(t => t.Name));
        Assert.Equal(["1901", "1902"], a.Teams[0].CharacterIds);
    }

    [Fact]
    public void NeedsNoKnownIds() => CheckLogin(Read(Login(new()).Sent).Build());

    [Fact]
    public void SortsRepeatedAndMixedUpPackets()
    {
        var sent = Login(new()).Sent;
        var random = new Random(5);
        for (var round = 0; round < 20; round++)
        {
            var mixed = sent.Concat(sent.Where(_ => random.Next(3) == 0)).Select((p, i) => (p, At: sent.IndexOf(p) + random.NextDouble() * 6)).OrderBy(x => x.At).Select(x => x.p).ToList();
            // The very first packet tells where counting starts.
            mixed.Remove(sent[0]);
            mixed.Insert(0, sent[0]);
            CheckLogin(Read(mixed, new Ids()).Build());
        }
    }

    [Fact]
    public void LosingAnyPacketNeverBreaksTheRestAndIsReported()
    {
        var sent = Login(new()).Sent;
        for (var i = 1; i < sent.Count; i++)
        {
            var a = Read(sent.Where((_, n) => n != i), new Ids()).Build();
            var whole = a.Characters.Count == 2 && a.Arcs.Count == 2 && a.Gear.Count == 2 && a.Items.Count == 15;
            Assert.True(whole || a.Gaps.Count > 0, $"packet {i} lost without a word");
            Assert.True(a.Characters.Count + a.Arcs.Count + a.Gear.Count + a.Items.Count >= 6);
        }
    }

    [Fact]
    public void KeepsConnectionsApartAndTakesTheLastCompleteLogin()
    {
        var old = new FakeServer(1000);
        // A login that stops in the middle, on a map with a lent character.
        old.Send(Envelope(List(1).Character("1901", 900, level: 90, acquired: Day + TimeSpan.TicksPerDay)));
        old.Send(Envelope(List(1).Character("1901", 1, level: 79)));
        var full = Login(new(2000));
        var a = Read(old.Sent.Concat(full.Sent).OrderBy(p => p.Time), new Ids()).Build();
        CheckLogin(a);
        var alone = Read(old.Sent, new Ids()).Build();
        Assert.Equal(79, Assert.Single(alone.Characters).Level);
        Assert.NotEmpty(alone.Gaps);
    }

    [Fact]
    public void LaterMessagesReplaceAndRemove()
    {
        var s = Login(new());
        s.Send(List(1).Item("Coin", 100, 5000, 1));
        s.Send(List(1).Gear("Set_orange", 61, level: 12, main: ["CritBase"]));
        s.Send(List(1).Item("fork_a", 51, 0));
        var next = new FakeServer(3000) { Time = s.Time.AddSeconds(1) };
        next.Send(Envelope(List(1).Character("1902", 2, level: 50, ascension: 3)));
        var a = Read(s.Sent.Concat(next.Sent), new Ids()).Build();
        Assert.Equal(5000, a.Items["Coin_0"]);
        Assert.Equal(12, a.Gear.Single(g => g.Id == "Set_orange").Level);
        Assert.Single(a.Arcs);
        Assert.Equal(50, a.Characters.Single(c => c.Id == "1902").Level);
    }

    [Theory, InlineData(16), InlineData(32), InlineData(64)]
    public void FollowsRecordsThatMovedInANewVersion(int shift)
    {
        var s = new FakeServer();
        s.Send(List(1).Character("1901", 1, shift: shift)).Send(List(1).Arc("fork_a", 50, shift: shift)).Send(List(1).Gear("cell2_a", 60, shift: shift, extra: 32));
        // Unknown ids are read with the place learned from known ones.
        s.Send(List(1).Gear("brand_new", 70, level: 3, shift: shift));
        var a = Read(s.Sent, new Ids()).Build();
        Assert.Equal(80, Assert.Single(a.Characters).Level);
        Assert.Equal(80, Assert.Single(a.Arcs).Level);
        Assert.Equal(3, a.Gear.Single(g => g.Id == "brand_new").Level);
    }

    [Fact]
    public void SaysWhenRecordsAreCutOffOrUnreadable()
    {
        var list = List(3).Arc("fork_a", 1).Arc("fork_b", 2);
        var a = Read(new FakeServer().Send(Envelope(list)).Sent).Build();
        Assert.Equal(2, a.Arcs.Count);
        Assert.Contains("1 record that did not arrive", a.Gaps.Select(g => g.En));
        var odd = Read(new FakeServer().Send(List(1).Head("fork_a", Id(1)).Bits(ulong.MaxValue, 64).Bits(ulong.MaxValue, 64).Bits(ulong.MaxValue, 64)).Sent, new Ids()).Build();
        Assert.Empty(odd.Arcs);
        Assert.Contains("1 record in an unknown form", odd.Gaps.Select(g => g.En));
        Assert.Contains("1 Eintrag in unbekannter Form", odd.Gaps.Select(g => g.In("de")));
        Assert.All([.. a.Gaps, .. odd.Gaps, .. Read([]).Build().Gaps], g => Assert.False(string.IsNullOrWhiteSpace(g.De) || g.De == g.En));
    }

    [Fact]
    public void CompleteAfterThreeQuietSeconds()
    {
        var s = Login(new());
        var r = new AccountReader(new Ids());
        foreach (var p in s.Sent) { r.Feed(p); Assert.False(r.IsComplete(p.Time)); }
        Assert.Equal(new Progress(2, 2, 2, 15, s.Sent[^1].Time), r.Progress);
        Assert.False(r.IsComplete(s.Time.AddSeconds(2.9)));
        Assert.True(r.IsComplete(s.Time.AddSeconds(3.1)));
    }

    [Fact]
    public void WaitsLongerWhenSomethingIsMissing()
    {
        var s = new FakeServer();
        s.Send(Envelope(List(1).Character("1901", 1)));
        var items = List(16);
        for (var i = 0; i < 16; i++) items.Item("Coin", (uint)(100 + i), 1, i + 1);
        s.Send(items);
        var r = Read(s.Sent, new Ids(), finish: false);
        Assert.False(r.IsComplete(s.Time.AddSeconds(5)));
        Assert.True(r.IsComplete(s.Time.AddSeconds(12.1)));

        // A login that begins on another connection holds back the old one.
        s = Login(new());
        var next = new FakeServer(3000) { Time = s.Time.AddSeconds(1) };
        next.Send(Envelope(List(1).Character("1901", 1)));
        r = Read(s.Sent.Concat(next.Sent), new Ids(), finish: false);
        Assert.False(r.IsComplete(next.Time.AddSeconds(4)));
        Assert.True(r.IsComplete(next.Time.AddSeconds(12.1)));
    }

    [Fact]
    public void NothingIsAnAnswerToo()
    {
        var r = new AccountReader();
        Assert.False(r.IsComplete(DateTime.UtcNow));
        Assert.NotEmpty(r.Build().Gaps);
        Assert.Equal(new Progress(0, 0, 0, 0, null), r.Progress);
    }

    /// <summary>Somebody's login with one character and as many items as wished.</summary>
    static FakeServer Other(FakeServer s, string character = "1903", uint n = 200, int items = 15)
    {
        s.Send(List(1).Character(character, n));
        var list = List(items);
        for (var i = 0; i < items; i++) list.Item("Ore", (uint)(n + 20 + i), 7, i + 1);
        return s.Send(list).Send(List(1).Gear("cell9", n + 1)).Send(List(1).Arc("fork_z", n + 2));
    }

    [Theory]
    [InlineData(9000, 0b01010, false)] // only the counter jumps
    [InlineData(16200, 0b01010, true)] // the counter starts close by, but after a new handshake
    [InlineData(500, 0b01011, false)] // the counter starts close by, but the connection has another number
    public void AnotherLoginOnTheSamePortsIsAnotherAccount(int packet, int identity, bool handshake)
    {
        var first = Login(new());
        var second = new FakeServer(packet: packet, bunch: 1000, identity: identity) { Time = first.Time.AddSeconds(1) };
        if (handshake) second.Handshake();
        Other(second);
        var r = Read(first.Sent.Concat(second.Sent), new Ids());
        var a = r.Build();
        // Not even the first packets of the new connection may be lost: they hold the character.
        Assert.Equal("1903", Assert.Single(a.Characters).Id);
        Assert.Equal((1, 1, 15), (a.Arcs.Count, a.Gear.Count, a.Items.Count));
        Assert.Equal(2, r.Connections.Count);
    }

    [Fact]
    public void LostLastPieceDoesNotHoldTheScanForever()
    {
        var s = Login(new());
        var list = List(15);
        for (var i = 0; i < 15; i++) list.Item("Late", (uint)(300 + i), 1, i + 1);
        s.Send(list, piece: 3000);
        s.Sent.RemoveAt(s.Sent.Count - 1);
        var r = Read(s.Sent, new Ids(), finish: false);
        Assert.False(r.IsComplete(s.Time.AddSeconds(2)));
        // The piece runs out of time, what did arrive counts as new, and then comes the usual silence.
        r.IsComplete(s.Time.AddSeconds(3.1));
        Assert.True(r.IsComplete(s.Time.AddSeconds(16)));
        var a = r.Build();
        CheckLogin(a with { Items = a.Items.Where(i => !i.Key.StartsWith("Late")).ToDictionary() });
        Assert.InRange(a.Items.Count, 15, 29);
        Assert.Contains("possibly single things (packets were lost)", a.Gaps.Select(g => g.En));
    }

    [Fact]
    public void WaitsForAConnectionThatHasOnlyJustBegun()
    {
        var s = Login(new());
        var next = new FakeServer(3000) { Time = s.Time.AddSeconds(2) };
        next.Handshake().Send(new BitWriter().Bits(1, 77), 0);
        var r = Read(s.Sent.Concat(next.Sent), new Ids(), finish: false);
        Assert.False(r.IsComplete(s.Time.AddSeconds(3.1)));
        Assert.False(r.IsComplete(next.Time.AddSeconds(11)));
        Assert.True(r.IsComplete(next.Time.AddSeconds(12.1)));
    }

    [Fact]
    public void ForgetsConnectionsThatAreNoGame()
    {
        var random = new Random(3);
        var r = new AccountReader(new Ids());
        var login = Login(new());
        foreach (var p in login.Sent) r.Feed(p);
        UdpPacket Noise(int n, double seconds)
        {
            var bytes = new byte[300];
            random.NextBytes(bytes);
            return new(login.Time.AddSeconds(seconds), 0x08080000 + (uint)n, 0xC0A80002, 443, (ushort)(1024 + n), bytes);
        }
        for (var i = 0; i < 5000; i++) r.Feed(Noise(i, 0.001 * i));
        Assert.InRange(r.Connections.Count, 1, 300);
        r.Feed(Noise(6000, 100));
        Assert.InRange(r.Connections.Count, 1, 3);
        r.Finish();
        CheckLogin(r.Build());
    }

    [Fact]
    public void TwoCharactersNamingOneArcAreNoReasonToStop()
    {
        var s = new FakeServer();
        s.Send(List(2).Character("1901", 1, arc: Id(50)).Character("1902", 2, arc: Id(50))).Send(List(1).Arc("fork_a", 50, wearer: Id(2)));
        // The arc's own word decides.
        Assert.Equal("1902", Assert.Single(Read(s.Sent, new Ids()).Build().Arcs).CharacterId);
    }

    /// <summary>Records in the right form with contents that contradict each other in every way.</summary>
    [Fact]
    public void NoContentBreaksTheResult()
    {
        var random = new Random(8);
        string Name() => new[] { "1901", "1902", "FORK_A", "fork_a", "cell2_a", "x_1", "X", "None" }[random.Next(8)];
        uint N() => (uint)random.Next(1, 7);
        for (var round = 0; round < 400; round++)
        {
            var r = new AccountReader(random.Next(2) == 0 ? new Ids() : null);
            var servers = Enumerable.Range(0, 3).Select(i => new FakeServer((ushort)(1000 + i % 2), random.Next(16384), random.Next(1024), identity: random.Next(32))).ToList();
            for (var i = 0; i < 25; i++)
            {
                var s = servers[random.Next(3)];
                s.Time = servers.Max(x => x.Time).AddSeconds(random.Next(4) == 0 ? random.Next(20) : 0);
                var w = List(3);
                switch (random.Next(5))
                {
                    case 0: for (var k = 0; k < 3; k++) w.Character(Name(), N(), random.Next(1, 201), random.Next(20), random.Next(20), random.Next(2) == 0 ? 0 : Id(N()), modules: [(Name(), N(), [(1, 1), (1, 1)]), (Name(), N(), [(1, 1)])], acquired: Day + random.Next(3)); break;
                    case 1: for (var k = 0; k < 3; k++) w.Gear(Name(), N(), random.Next(200), random.Next(2) == 0 ? 0 : Id(N()), random.Next(2) == 0, ["AtkAdd", "AtkAdd"], [("X", 1e6f), ("x", 0)]); break;
                    case 2: for (var k = 0; k < 3; k++) w.Arc(Name(), N(), random.Next(1, 200), wearer: random.Next(2) == 0 ? 0 : Id(N())); break;
                    case 3: for (var k = 0; k < 3; k++) w.Item(Name(), N(), random.Next(3) == 0 ? 0 : int.MaxValue); break;
                    default: w = new BitWriter().Bits(1, 9).Team(Name(), (Name(), N()), (Name(), N())).Team("", (Name(), N())).Bond("1901", 3).Bond("1901", 5).Bond("1905", 1).Bond("1902", 2); break;
                }
                s.Send(w, random.Next(1, 4), random.Next(500, 6000));
                r.IsComplete(s.Time);
            }
            foreach (var p in servers.SelectMany(s => s.Sent).Where(_ => random.Next(30) > 0).OrderBy(p => p.Time))
            {
                r.Feed(p);
                r.IsComplete(p.Time);
                _ = r.Progress;
                if (random.Next(20) == 0) r.Build();
            }
            r.Finish();
            r.Build();
        }
    }

    [Fact]
    public void ANewPlayersSmallAccountIsCompleteAfterALongSilence()
    {
        var s = Other(new(), items: 3);
        var r = Read(s.Sent, new Ids(), finish: false);
        Assert.False(r.IsComplete(s.Time.AddSeconds(5)));
        Assert.True(r.IsComplete(s.Time.AddSeconds(12.1)));
        Assert.Equal(3, r.Build().Items.Count);
        // While playing the same few records are only a change. The login was not seen, so there is nothing to complete.
        var playing = new FakeServer(2000);
        playing.Send(new BitWriter().Bits(1, 9));
        playing.Sent.Clear();
        Other(playing, items: 3);
        Assert.False(Read(playing.Sent, new Ids(), finish: false).IsComplete(playing.Time.AddSeconds(60)));
        // And such a change after a login does not replace it.
        var big = Login(new());
        var map = new FakeServer(3000) { Time = big.Time.AddSeconds(1) };
        map.Send(List(1).Character("1904", 400)).Send(List(1).Item("Coin", 401, 1, 90));
        CheckLogin(Read(big.Sent.Concat(map.Sent), new Ids()).Build());
    }

    [Theory, InlineData("Alpha", "Bravo"), InlineData("Größe 1", "队伍二")]
    public void ReadsTheNameOfTheFirstTeamToo(string one, string two)
    {
        foreach (var empty in new[] { false, true })
        {
            var s = Login(new());
            // Another text further ahead is not the team's name.
            var teams = new BitWriter().Bits(9, 50).Text("PresetTeams").Bits(0, 32);
            if (empty) teams.Team("");
            teams.Team(one, ("1901", 1)).Team(two, ("1902", 2)).Team("", ("1902", 2)).Team("");
            s.Send(teams, 4);
            Assert.Equal([one, two, empty ? "Team 4" : "Team 3"], Read(s.Sent, new Ids()).Build().Teams.Select(t => t.Name));
        }
    }
}
