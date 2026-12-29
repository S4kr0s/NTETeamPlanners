using NtePlanner.Core.Capture;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Decode;

/// <summary>What has been found so far.</summary>
public sealed record Progress(int Characters, int Arcs, int Gear, int Items, DateTime? LastNew);

/// <summary>Listens to a login and turns it into an <see cref="Account"/>. Feed packets in, ask for the result at any time.</summary>
public sealed class AccountReader
{
    /// <summary>The server sends the inventory in one go with pauses well under a second.</summary>
    static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3);
    /// <summary>
    /// A new player owns few things and maybe no arc or no module. Then only a long silence says that no more will come.
    /// Between the first characters and the inventory the game loads the map, which took 5 s in a recording.
    /// </summary>
    static readonly TimeSpan LongQuiet = TimeSpan.FromSeconds(12);

    /// <summary>One connection's view of the account. Another connection is another login or another map server.</summary>
    internal sealed class Store(Connections.Connection connection)
    {
        public readonly Connections.Connection Connection = connection;
        public readonly Dictionary<ulong, ItemRecord> Records = [];
        public readonly Dictionary<string, int> Bonds = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<int, Panel> Panels = [];
        public List<(string Name, List<Member> Members)> Teams = [];
        public List<Member> Active = [];
        public int? HunterLevel, TycoonLevel, WorldLevel;
        public DateTime? LastNew;
        /// <summary>Length of the longest and of the last list with something new in it.</summary>
        public int LongestList, LastList;
        /// <summary>Lists go out in blocks of a fixed length (15 today). A shorter one ends a kind of things, a full one means more is coming.</summary>
        public bool Ended => LastList < LongestList;
        public int Missing, Incomplete;
        /// <summary>Channels that brought things owned, and channels where something got lost on the way.</summary>
        public readonly HashSet<int> Owning = [], Damaged = [];
        /// <summary>Channels whose beginning was seen.</summary>
        public readonly HashSet<int> Opened = [];
        public int Count<T>() where T : ItemRecord => Records.Values.Count(r => r is T);
        public int Plain => Records.Values.Count(r => r.GetType() == typeof(ItemRecord));
        /// <summary>More than a change while playing brings.</summary>
        public bool Large => Records.Count > 15;
        /// <summary>
        /// A login and not only changes. The inventory comes after the characters, so plain items say that it has begun.
        /// Few records are only a login if the channel that brings them was opened before our eyes.
        /// </summary>
        public bool Full => Count<CharacterRecord>() > 0 && Plain > 0 && (Large || Owning.Overlaps(Opened));
        public bool Shares(Store other) => Records.Values.Any(r => r is CharacterRecord && other.Records.ContainsKey(r.Instance));
    }

    readonly IKnownIds ids;
    readonly Connections connections = new();
    readonly RecordReader records;
    /// <summary>By the number of the connection, so in the order in which they began.</summary>
    readonly SortedDictionary<int, Store> stores = [];

    public AccountReader(IKnownIds? ids = null)
    {
        this.ids = ids ?? NoKnownIds.Instance;
        records = new(this.ids);
        connections.Received += Take;
        connections.Closed += Forget;
    }

    public IReadOnlyList<Connections.Connection> Connections => connections.All;
    internal IReadOnlyCollection<Store> Stores => stores.Values;
    internal event Action<Connections.Connection, Message, Block, Batch>? BatchRead;

    public void Feed(UdpPacket packet) => connections.Feed(packet);

    /// <summary>The end of a recording: whatever still waits for missing packets is taken as it is.</summary>
    public void Finish() => connections.Finish();

    /// <summary>A connection that is over is only kept if <see cref="Build"/> can still need it.</summary>
    void Forget(Connections.Connection connection)
    {
        if (stores.TryGetValue(connection.Number, out var s) && (s.Records.Count + s.Incomplete + s.Missing == 0 || Best() is { } best && best.Connection.Number > connection.Number))
            stores.Remove(connection.Number);
    }

    void Take(Connections.Connection connection, Message message)
    {
        TakeBlock(connection, message, new(message.Data, message.Bits, false));
        foreach (var packed in Search.Packed(message.Data, message.Bits)) TakeBlock(connection, message, packed);
    }

    void TakeBlock(Connections.Connection connection, Message message, Block block)
    {
        var texts = Search.Texts(block.Data, block.Bits);
        if (!stores.TryGetValue(connection.Number, out var store)) stores[connection.Number] = store = new(connection);
        if (message.Damaged) store.Damaged.Add(message.Channel);
        if (message.Opens) { store.Opened.Add(message.Channel); store.Panels.Remove(message.Channel); }
        ReadPanel(store, message, block);
        if (texts.Count == 0) return;

        var batch = records.Read(block, texts);
        if (batch.Records.Count > 0 || batch.Incomplete > 0 || batch.Announced > 0)
        {
            BatchRead?.Invoke(connection, message, block, batch);
            store.Owning.Add(message.Channel);
            var known = store.Records.Count;
            foreach (var r in batch.Records) store.Records[r.Instance] = r;
            if (store.Records.Count > known)
            {
                store.LastNew = message.Time;
                store.LastList = batch.Announced;
                store.LongestList = Math.Max(store.LongestList, batch.Announced);
            }
            store.Incomplete += batch.Incomplete;
            store.Missing += Math.Max(0, batch.Announced - batch.Records.Count - batch.Incomplete);
            return;
        }
        if (block.Unpacked) return;

        var teams = PlayerState.Teams(block, texts);
        if (teams.SelectMany(t => t.Members).Any(m => ids.KindOf(m.Id) is not (IdKind.Character or IdKind.Unknown))) teams = [];
        // The active team comes alone and again with every change, the presets come all together.
        if (teams.Count == 1) store.Active = teams[0].Members;
        else if (teams.Count > 1 && teams.Count >= store.Teams.Count) store.Teams = teams;

        // One hit can be chance, a table of them is not.
        var bonds = PlayerState.Bonds(block, texts);
        if (bonds.Count > 1 || bonds.Count == 1 && store.Bonds.ContainsKey(bonds[0].Id))
            foreach (var (id, level) in bonds) store.Bonds[id] = level;

        store.TycoonLevel = PlayerState.Number(block, texts, "TycoonLevel") ?? store.TycoonLevel;
        store.WorldLevel = PlayerState.Number(block, texts, "MaxWorldLevel") ?? store.WorldLevel;
        store.HunterLevel = PlayerState.HunterLevel(block, texts) ?? store.HunterLevel;
    }

    static void ReadPanel(Store store, Message message, Block block)
    {
        if (block.Unpacked) return;
        if (!store.Panels.TryGetValue(message.Channel, out var panel))
        {
            // Values belong to the channel that opened with a character. Everything else is not worth remembering.
            if (!message.Opens) return;
            panel = new();
            if (panel.Read(message, block)) store.Panels[message.Channel] = panel;
        }
        else panel.Read(message, block);
    }

    /// <summary>The login to go by: the last one, else the connection with the most in it.</summary>
    Store? Best()
    {
        Store? best = null;
        foreach (var s in stores.Values.Where(s => s.Full))
            // Few records after a login are what another map server sends: a lent character, or changes to known ones.
            if (best is null || s.Large || !best.Large && (s.Records.Count >= best.Records.Count || !s.Shares(best))) best = s;
        return best ?? Fullest();
    }

    Store? Fullest() => stores.Values.OrderBy(s => s.Records.Count).LastOrDefault(s => s.Records.Count + s.Incomplete + s.Missing > 0);

    public Progress Progress
    {
        get
        {
            var s = Best();
            return s is null ? new(0, 0, 0, 0, null) : new(s.Count<CharacterRecord>(), s.Count<ArcRecord>(), s.Count<GearRecord>(), s.Plain, s.LastNew);
        }
    }

    /// <summary>
    /// The server never says "that was all". But it sends characters, items, gear, arcs and more items one after another,
    /// in lists of a fixed length without a real pause. So a login is complete when all four kinds are there, the last list
    /// was a short one, no started message waits for a missing piece, and nothing new has come for 3 s. Where one of these
    /// signs is missing (no arcs yet, a full last list, few things at all, another connection that has just begun), 12 s of
    /// silence decide.
    /// Whatever arrives later still counts: keep feeding and call <see cref="Build"/> again.
    /// </summary>
    public bool IsComplete(DateTime now)
    {
        connections.Idle(now);
        var best = Best();
        if (best is not { Full: true, LastNew: { } last }) return false;
        if (best.Connection.Pending) return false;
        // A connection that began later may be the next login, even if it has brought nothing yet.
        foreach (var c in connections.All.Where(c => c.Number > best.Connection.Number && c.Readable))
            if (now - c.Started < LongQuiet || stores.GetValueOrDefault(c.Number)?.LastNew is { } latest && now - latest < LongQuiet) return false;
        var usual = best.Large && best.Ended && best.Count<GearRecord>() > 0 && best.Count<ArcRecord>() > 0;
        return now - last >= (usual ? Quiet : LongQuiet);
    }

    public Account Build()
    {
        var account = new Account { ScannedAt = DateTime.UtcNow };
        if (Best() is not { } best) return account with { Gaps = [new("no account data in the traffic", "keine Accountdaten im Netzwerkverkehr")] };
        var all = Merge(best);
        // A character lent for a trial comes with its own gear and carries today's date.
        var lent = all.Values.OfType<CharacterRecord>().Where(c => c.Count > 0).GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.OrderBy(c => c.Acquired).Skip(1)).ToDictionary(c => c.Instance);
        foreach (var r in all.Values.ToList())
            if (lent.ContainsKey(r.Instance) || r is GearRecord g && lent.ContainsKey(g.Wearer) || lent.Values.Any(c => c.Arc == r.Instance)) all.Remove(r.Instance);
        var characters = all.Values.OfType<CharacterRecord>().Where(c => c.Count > 0).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        var arcs = all.Values.OfType<ArcRecord>().Where(a => a.Count > 0).ToList();
        var gear = all.Values.OfType<GearRecord>().Where(g => g.Count > 0).ToList();
        // The lock has not been seen set yet. While no piece has it, "not locked" would only be a guess.
        var locks = gear.Any(g => g.Locked);
        var names = characters.ToDictionary(c => c.Instance, c => c.Id);
        string? Name(ulong instance) => names.GetValueOrDefault(instance);
        var bonds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, level) in best.Bonds) bonds[characters.Any(c => c.Id.Equals(key, StringComparison.OrdinalIgnoreCase)) ? key : ids.CharacterForBond(key) ?? key] = level;
        var panels = Panels(best, characters, gear);
        var cells = characters.SelectMany(c => c.Cells.Select(x => (Wearer: c.Instance, x.Gear, x.Cell))).ToLookup(x => (x.Wearer, x.Gear), x => x.Cell);
        // Both sides name each other. If two characters name the same arc, the arc's own word decides.
        var arcOwners = characters.Where(c => c.Arc != 0).ToLookup(c => c.Arc);
        string? ArcOwner(ArcRecord a) => (arcOwners[a.Instance].FirstOrDefault(c => c.Instance == a.Wearer) ?? arcOwners[a.Instance].FirstOrDefault())?.Id ?? Name(a.Wearer);

        var ownedCharacters = characters.Select(c => new OwnedCharacter
        {
            Id = c.Id, Level = c.Level, Ascension = c.Ascension, Awakening = c.Awakening,
            Bond = bonds.TryGetValue(c.Id, out var bond) ? bond : null,
            Skills = c.Skills, LearnedSkills = c.Learned, Stats = panels[c.Instance],
        }).ToList();
        var ownedArcs = arcs.OrderByDescending(a => a.Level).ThenBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(a => new OwnedArc
        {
            InstanceId = InstanceText(a.Instance), Id = a.Id, Level = a.Level, Ascension = a.Ascension, Refinement = a.Refinement,
            CharacterId = ArcOwner(a),
        }).ToList();
        var ownedGear = gear.OrderByDescending(g => g.Level).ThenBy(g => g.Id, StringComparer.OrdinalIgnoreCase).Select(g => new OwnedGear
        {
            InstanceId = InstanceText(g.Instance), Id = g.Id, Level = g.Level, MainStats = g.MainStats, SubStats = g.SubStats, Locked = locks ? g.Locked : null,
            CharacterId = Name(g.Wearer), Cells = [.. cells[(g.Wearer, g.Instance)].Distinct().OrderBy(c => c.Row).ThenBy(c => c.Column)],
        }).ToList();
        var items = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in all.Values.Where(r => r.GetType() == typeof(ItemRecord) && r.Count > 0)) items[i.Id] = items.GetValueOrDefault(i.Id) + i.Count;

        return account with
        {
            Characters = ownedCharacters, Arcs = ownedArcs, Gear = ownedGear, Items = items,
            HunterLevel = best.HunterLevel, TycoonLevel = best.TycoonLevel, WorldLevel = best.WorldLevel,
            ActiveTeam = [.. best.Active.Where(m => names.GetValueOrDefault(m.Instance) == m.Id).Select(m => m.Id)],
            Teams = Teams(best, names), Gaps = Gaps(best, characters, arcs, gear, ownedCharacters, cells.Select(c => c.Key).ToHashSet(), names),
        };
    }

    /// <summary>
    /// Another map means another connection, which may only send what changes. So later connections are laid over the last
    /// complete login. A second instance of an owned character is one lent for a trial and stays out.
    /// </summary>
    Dictionary<ulong, ItemRecord> Merge(Store best)
    {
        var all = new Dictionary<ulong, ItemRecord>(best.Records);
        var owned = best.Records.Values.OfType<CharacterRecord>().Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var later = false;
        foreach (var s in stores.Values)
        {
            if (s == best) { later = true; continue; }
            // Without a common character it is somebody else's account.
            if (!later || !s.Shares(best)) continue;
            foreach (var (key, r) in s.Records)
                if (r is not CharacterRecord c || all.ContainsKey(key) || !owned.Contains(c.Id)) all[key] = r;
        }
        return all;
    }

    static List<OwnedTeam> Teams(Store s, Dictionary<ulong, string> names)
    {
        var teams = new List<OwnedTeam>();
        for (var i = 0; i < s.Teams.Count; i++)
        {
            var (name, members) = s.Teams[i];
            if (members.Count == 0 || members.Any(m => names.GetValueOrDefault(m.Instance) != m.Id)) continue;
            teams.Add(new(name.Length > 0 ? name : $"Team {i + 1}", [.. members.Select(m => m.Id)]));
        }
        if (teams.Count == 0 && s.Active.Count > 0 && s.Active.All(m => names.GetValueOrDefault(m.Instance) == m.Id))
            teams.Add(new("Team 1", [.. s.Active.Select(m => m.Id)]));
        return teams;
    }

    /// <summary>
    /// Final values. HP is part of every character. The rest is only sent for the characters on the field, and only used if
    /// it shows the same HP: values from before the equipment was applied do not.
    /// </summary>
    static Dictionary<ulong, Dictionary<string, double>> Panels(Store s, List<CharacterRecord> characters, List<GearRecord> gear)
    {
        // The game names its flat stats "HP" and "ATK", so the totals go under those ids.
        var result = characters.ToDictionary(c => c.Instance, c =>
        {
            var stats = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (c.Hp > 0) stats["HPMaxAdd"] = Math.Round(c.Hp);
            return stats;
        });
        foreach (var panel in s.Panels.Values)
        {
            if (panel.Owner(characters) is not { } c) continue;
            double Worn(string stat) => gear.Where(g => g.Wearer == c.Instance).SelectMany(g => g.SubStats).Where(x => x.StatId.Equals(stat, StringComparison.OrdinalIgnoreCase)).Sum(x => x.Value);
            if (panel.Values(Worn("CritBase"), Worn("CritDamageBase")) is not { } v || Math.Abs(v.Hp - c.Hp) > c.Hp * 0.01) continue;
            var stats = result[c.Instance];
            stats["AtkAdd"] = Math.Round(v.Attack);
            if (v.CritRate is { } rate) stats["CritBase"] = Math.Round(rate, 4);
            if (v.CritDamage is { } damage) stats["CritDamageBase"] = Math.Round(damage, 4);
        }
        return result;
    }

    static List<Text> Gaps(Store s, List<CharacterRecord> characters, List<ArcRecord> arcs, List<GearRecord> gear, List<OwnedCharacter> owned,
        HashSet<(ulong, ulong)> placed, Dictionary<ulong, string> names)
    {
        var gaps = new List<Text>();
        void Add(bool missing, string en, string de) { if (missing) gaps.Add(new(en, de)); }
        void Count(int count, string one, string many, string eins, string mehrere)
        {
            if (count > 0) gaps.Add(count == 1 ? new($"1 {one}", $"1 {eins}") : new($"{count} {many}", $"{count} {mehrere}"));
        }
        Add(!s.Full, "the inventory (it is only sent when logging in)", "das Inventar (es wird nur beim Einloggen geschickt)");
        Add(s.Full && arcs.Count == 0, "arcs", "Arkus");
        Add(s.Full && gear.Count == 0, "gear", "Ausrüstung");
        // A small account may be a single list, which says nothing about its end.
        Add(s.Full && s.Large && !s.Ended, "possibly the rest of the inventory (it stopped in the middle)", "vielleicht der Rest des Inventars (es brach mittendrin ab)");
        Add(s.Owning.Overlaps(s.Damaged), "possibly single things (packets were lost)", "vielleicht einzelne Dinge (Pakete gingen verloren)");
        Count(s.Missing, "record that did not arrive", "records that did not arrive", "Eintrag, der nicht ankam", "Einträge, die nicht ankamen");
        Count(s.Incomplete, "record in an unknown form", "records in an unknown form", "Eintrag in unbekannter Form", "Einträge in unbekannter Form");
        Count(characters.Count(c => !c.SkillsRead), "character's skills", "characters' skills", "Charakter ohne lesbare Fähigkeiten", "Charaktere ohne lesbare Fähigkeiten");
        // The main character has no bond at all, so one missing value is no gap.
        Add(owned.All(c => c.Bond is null), "bond levels", "Bindungslevel");
        // Cartridges have no place in the grid, so a wearer only counts if none of several pieces has one.
        var worn = gear.Where(g => names.ContainsKey(g.Wearer)).ToList();
        Count(worn.GroupBy(g => g.Wearer).Count(g => !g.Any(x => placed.Contains((g.Key, x.Instance))) && g.Count() > 1),
            "character's module layout", "characters' module layout", "Charakter ohne lesbare Modul-Anordnung", "Charaktere ohne lesbare Modul-Anordnung");
        Count(gear.Count(g => g.Wearer != 0 && !names.ContainsKey(g.Wearer)),
            "piece of gear with an unknown wearer", "pieces of gear with an unknown wearer", "Ausrüstungsteil mit unbekanntem Träger", "Ausrüstungsteile mit unbekanntem Träger");
        Add(s.Teams.Count == 0, "saved teams", "gespeicherte Teams");
        return gaps;
    }

    static string InstanceText(ulong instance) => $"{(uint)instance}-{instance >> 32}";
}
