using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace NtePlanner.Core.Web;

public enum BlockKind { Heading, Text, Term, Image }

/// <summary>
/// One piece of a page in reading order. <see cref="Level"/> is 1 to 6 for headings, else 0.
/// <see cref="Link"/> is the address the piece leads to.
/// </summary>
public sealed record Block(BlockKind Kind, string Text, int Level = 0, string? Link = null);

/// <summary>What a table head says about its column.</summary>
public enum HeadKind { Other, Field, Role }

/// <summary>
/// A page as an ordered list of headings, texts and picture names. No class names and no positions in
/// the page tree survive, so a redesign that keeps the wording keeps the result.
/// </summary>
public sealed record Outline(Uri Url, string Title, List<Block> Blocks, DateTime? Updated)
{
    static readonly HashSet<string> Skipped = new(["script", "style", "svg", "noscript", "template", "nav", "footer", "select", "input", "textarea", "iframe", "video", "audio", "head", "form"], StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Inline = new(["a", "span", "b", "strong", "em", "i", "u", "small", "sup", "sub", "mark", "code", "font", "abbr", "label", "time", "img", "picture", "wbr", "cite", "q", "s", "button"], StringComparer.OrdinalIgnoreCase);

    public static Outline Parse(string html, Uri url, Func<string, HeadKind>? headKind = null)
    {
        using var document = new HtmlParser().ParseDocument(html);
        var main = document.QuerySelectorAll("main").FirstOrDefault(m => m.QuerySelector("h1,h2") is not null);
        var reader = new Reader(url, headKind ?? (_ => HeadKind.Other));
        reader.Walk((INode?)main ?? document.Body ?? (INode)document, null);
        var title = document.QuerySelector("title")?.TextContent.Trim() ?? "";
        return new(url, title, reader.Blocks, Dates.Updated(document, reader.Blocks));
    }

    sealed class Reader(Uri page, Func<string, HeadKind> headKind)
    {
        public readonly List<Block> Blocks = [];

        public void Walk(INode node, string? link)
        {
            if (node is IElement e)
            {
                if (IsSkipped(e)) return;
                link = LinkOf(e) ?? link;
                var name = e.LocalName;
                if (name.Length == 2 && name[0] == 'h' && name[1] is >= '1' and <= '6')
                {
                    Images(e, link);
                    Add(new(BlockKind.Heading, TextOf(e), name[1] - '0', link ?? e.QuerySelectorAll("a").Select(LinkOf).FirstOrDefault(l => l is not null)));
                    return;
                }
                if (name is "dt" or "th")
                {
                    Images(e, link);
                    Add(new(BlockKind.Term, TextOf(e), 0, link));
                    return;
                }
                if (name == "table" && Table(e, link)) return;
                if (name == "img")
                {
                    Add(new(BlockKind.Image, e.GetAttribute("alt") ?? "", 0, link));
                    return;
                }
            }
            if (node is IElement places && Places(places, link)) return;
            Inside(node, link);
        }

        /// <summary>Three or four places with nothing but linked pictures, some with more than one: the others in a place can stand in for the first.</summary>
        bool Places(IElement e, string? link)
        {
            var places = e.Children.Where(c => !IsSkipped(c)).ToList();
            if (places.Count is < 3 or > 4 || TextOf(e).Length > 0) return false;
            var links = places.Select(p => p.QuerySelectorAll("a").Where(a => LinkOf(a) is not null && a.QuerySelector("img") is not null).ToList()).ToList();
            if (links.Any(l => l.Count is 0 or > 3) || links.All(l => l.Count == 1) || links.Sum(l => l.Count) != e.QuerySelectorAll("a").Length) return false;
            foreach (var place in links)
                for (var i = 0; i < place.Count; i++)
                {
                    if (i > 0) Add(new(BlockKind.Text, "or"));
                    Walk(place[i], link);
                }
            return true;
        }

        void Inside(INode node, string? link)
        {
            var run = new List<INode>();
            foreach (var child in node.ChildNodes)
            {
                if (child is IText || child is IElement c && IsInline(c)) run.Add(child);
                else if (child is IElement)
                {
                    Run(run, link);
                    Walk(child, link);
                }
            }
            Run(run, link);
        }

        // Neighbours in one line: a sentence with marked words stays one text, a row of separate labels
        // ("01", "CRIT Rate", "Best") becomes one text each.
        void Run(List<INode> run, string? link)
        {
            if (run.Count == 0) return;
            if (run.OfType<IText>().Any(t => t.Data.Any(char.IsLetterOrDigit) || t.Data.AsSpan().IndexOfAny(">=/,+&→≥") >= 0))
            {
                foreach (var e in run.OfType<IElement>()) Images(e, link);
                var links = run.OfType<IElement>().SelectMany(e => e.QuerySelectorAll("a").Prepend(e)).Select(LinkOf).Where(l => l is not null).Distinct().ToList();
                Add(new(BlockKind.Text, Clean(string.Concat(run.Select(RawText))), 0, link ?? (links.Count == 1 ? links[0] : null)));
            }
            else foreach (var e in run.OfType<IElement>()) Walk(e, link);
            run.Clear();
        }

        bool Table(IElement table, string? link)
        {
            var rows = table.QuerySelectorAll("tr").Where(r => r.Closest("table") == table).Select(r => r.Children.Where(c => c.LocalName is "td" or "th").ToList()).Where(r => r.Count > 0).ToList();
            if (rows.Count < 2 || rows[0].Count < 2) return false;
            var heads = rows[0].Select(TextOf).ToList();
            var kinds = heads.Select(headKind).ToList();
            var fields = kinds.Count(k => k == HeadKind.Field);
            var roles = kinds.Count(k => k == HeadKind.Role);
            if (fields == 0 && roles < 2) return false;
            // A tier per row, a role per column: the tier, then the names under each role.
            if (fields == 0 && rows.Skip(1).All(r => TierReader.LabelOf(new(BlockKind.Text, TextOf(r[0]))) is not null))
            {
                foreach (var row in rows.Skip(1))
                {
                    Add(new(BlockKind.Text, TextOf(row[0])));
                    foreach (var (cell, i) in row.Select((c, i) => (c, i)).Skip(1).Where(x => TextOf(x.c).Length > 0 || x.c.QuerySelector("img") is not null))
                    {
                        if (i < heads.Count) Add(new(BlockKind.Term, heads[i]));
                        Inside(cell, link);
                    }
                }
                return true;
            }
            // A column per field: read the columns one after the other. A column per role: a team per row.
            if (fields > 0)
                for (var column = 0; column < heads.Count; column++)
                {
                    Add(new(BlockKind.Term, heads[column]));
                    foreach (var row in rows.Skip(1).Where(r => r.Count == heads.Count)) Inside(row[column], link);
                }
            else
                foreach (var row in rows.Skip(1))
                    Add(new(BlockKind.Text, string.Join(", ", row.Select((cell, i) => i < kinds.Count && kinds[i] == HeadKind.Role ? $"{NameIn(cell)} ({heads[i]})" : NameIn(cell)).Where(t => t.Length > 0)), 0, link));
            return true;
        }

        static string NameIn(IElement cell) => TextOf(cell) is { Length: > 0 } text ? text : string.Join(" / ", cell.QuerySelectorAll("img").Select(i => i.GetAttribute("alt")).Where(a => !string.IsNullOrWhiteSpace(a)));

        void Images(IElement e, string? link)
        {
            if (e.LocalName == "img") Add(new(BlockKind.Image, e.GetAttribute("alt") ?? "", 0, link));
            else foreach (var img in e.QuerySelectorAll("img")) Add(new(BlockKind.Image, img.GetAttribute("alt") ?? "", 0, LinkOf(img.Closest("a")) ?? link));
        }

        void Add(Block block)
        {
            if (block.Text.Any(c => char.IsLetterOrDigit(c)) || block.Text is ">" or "=" or "/" or "≥" or "→" or "+") Blocks.Add(block);
        }

        string? LinkOf(IElement? e) => e?.LocalName == "a" && e.GetAttribute("href") is { Length: > 0 } href && href[0] != '#' && Uri.TryCreate(page, href, out var url) && url.Scheme.StartsWith("http") ? url.ToString() : null;

        static bool IsSkipped(IElement e) => Skipped.Contains(e.LocalName) || e.GetAttribute("role") == "navigation";

        static bool IsInline(IElement e) => !IsSkipped(e) && Inline.Contains(e.LocalName) && e.Children.All(c => IsInline(c) || IsSkipped(c));

        static string TextOf(IElement e) => Clean(RawText(e));

        static string RawText(INode node) => node switch
        {
            IText t => t.Data,
            IElement e when IsSkipped(e) => "",
            IElement e => string.Join(e.Children.Length > 1 ? " " : "", e.ChildNodes.Select(RawText)),
            _ => "",
        };

        static string Clean(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
