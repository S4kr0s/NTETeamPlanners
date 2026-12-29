namespace NtePlanner.Core.Web;

/// <summary>A run of blocks under one announcement. Headings inside it that announce nothing stay in the content (team names, item names).</summary>
public sealed record Section(Topic Topic, string Label, List<Block> Content)
{
    /// <summary>True if the first block stood on the same line as the label ("Best awakenings: A1, A5").</summary>
    public bool Inline { get; init; }
}

public static class Sections
{
    readonly record struct Open(double Level, Topic Topic, bool Heading);

    /// <param name="root">What the page as a whole is about: teams for a team page, else nothing.</param>
    /// <param name="isName">True for texts that are names of the game, even if they look like a label (a skill called "Resonance"). Only asked where a rank or the picture of that name stands in front.</param>
    public static List<Section> Of(IReadOnlyList<Block> blocks, IReadOnlySet<string> own, Topic root = Topic.None, Func<string, bool>? isName = null)
    {
        var sections = new List<Section> { new(root, "", []) };
        var open = new List<Open> { new(0, root, true) };
        Block? before = null;
        foreach (var block in blocks)
        {
            var previous = before;
            before = block;
            if (block.Kind == BlockKind.Heading)
            {
                // The first heading names the page, whatever words it uses.
                var topic = block.Level == 1 ? Topic.None : Lexicon.TopicOf(block.Text, false, own);
                open.RemoveAll(o => o.Level >= block.Level || !o.Heading);
                var parent = open[^1].Topic;
                if (topic == Topic.None || parent == Topic.Ignore) topic = parent;
                else open.Add(new(block.Level, topic, true));
                var content = topic == parent ? block : null;
                sections.Add(new(topic, block.Text, content is null ? [] : [content]));
                continue;
            }
            if (block.Kind != BlockKind.Image && !open.Any(o => o.Heading && o.Topic == Topic.Ignore))
            {
                var colon = block.Text.IndexOfAny([':', '：']);
                var label = colon > 0 && colon < block.Text.Length - 1 ? block.Text[..colon] : block.Text;
                var topic = Lexicon.TopicOf(label, true, own);
                if (topic == Topic.Ignore && isName?.Invoke(label.TrimStart('#', '.', ' ', '1', '2', '3', '4', '5', '6', '7', '8', '9')) == true && (IsRank(label) || IsRank(previous?.Text) || previous is { Kind: BlockKind.Image } && previous.Text.Contains(label))) topic = Topic.None;
                // "Priority nodes: A4" says how to read this section's own topic.
                if (topic == Topic.None && label.Length < block.Text.Length && Lexicon.IsPriority(label)) topic = open[^1].Topic;
                // "Best Team" inside the teams section names a team, it opens nothing new.
                var same = topic == open[^1].Topic && label.Length == block.Text.Length && block.Kind != BlockKind.Term;
                if (!same && (topic != Topic.None || block.Kind == BlockKind.Term))
                {
                    open.RemoveAll(o => !o.Heading);
                    open.Add(new(open[^1].Level + 0.5, topic, false));
                    var rest = label.Length < block.Text.Length ? block.Text[(colon + 1)..].Trim() : "";
                    sections.Add(new(topic, label, rest.Length > 0 ? [block with { Kind = BlockKind.Text, Text = rest }] : []) { Inline = rest.Length > 0 });
                    continue;
                }
            }
            sections[^1].Content.Add(block);
        }
        return sections;
    }

    static bool IsRank(string? text) => text is { Length: > 0 } && (text[0] == '#' || char.IsDigit(text[0]));

    /// <summary>
    /// Splits a page that shows several builds one after the other: neighbouring headings that announce
    /// nothing themselves but have their own arcs, sets or stats below. Each part is a range of blocks.
    /// </summary>
    public static List<(string Name, int From, int To)> Variants(IReadOnlyList<Block> blocks, IReadOnlySet<string> own)
    {
        var heads = blocks.Select((b, i) => (Block: b, At: i)).Where(x => x.Block.Kind == BlockKind.Heading && x.Block.Level > 1).ToList();
        for (var level = 2; level <= 6; level++)
        {
            var parts = new List<(string Name, int From, int To)>();
            for (var h = 0; h < heads.Count; h++)
            {
                if (heads[h].Block.Level != level || Lexicon.TopicOf(heads[h].Block.Text, false, own) != Topic.None) continue;
                var to = heads.Skip(h + 1).Where(n => n.Block.Level <= level).Select(n => n.At).FirstOrDefault(blocks.Count);
                var topics = Of(blocks.Skip(heads[h].At + 1).Take(to - heads[h].At - 1).ToList(), own).Where(s => s.Content.Count > 0).Select(s => s.Topic).ToHashSet();
                // A summary repeats the whole page as terms, it is no second build.
                if (topics.Contains(Topic.Team) || blocks.Skip(heads[h].At).Take(to - heads[h].At).Any(b => b.Kind == BlockKind.Term && Lexicon.TopicOf(b.Text, true, own) == Topic.Role)) continue;
                if ((topics.Contains(Topic.Arc) || topics.Contains(Topic.Set)) && topics.Count(t => t is Topic.Arc or Topic.Set or Topic.MainStat or Topic.SubStat) >= 2)
                    parts.Add((heads[h].Block.Text, heads[h].At, to));
            }
            if (parts.Count > 1) return parts;
        }
        return [];
    }
}
