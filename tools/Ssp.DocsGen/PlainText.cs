using System.Text;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Ssp.DocsGen;

/// <summary>
/// Writes a document as text that reads well as it is. Markdig's own plain text drops the list numbers, the link
/// addresses and the table rows, and the documents need them.
/// </summary>
public static class PlainText
{
    // A source line is about this long. A table that is wider has one line for each cell.
    const int MaxTable = 110;

    /// <summary>The address function gives the address to print after a link, or null for none.</summary>
    public static string Write(MarkdownDocument doc, Func<string, string?> address) =>
        string.Join('\n', Lines(doc, true, address)) + "\n";

    static List<string> Lines(ContainerBlock container, bool loose, Func<string, string?> address)
    {
        var lines = new List<string>();
        // NOTE: Markdig adds a group with an address for each heading to the document. It has no text.
        foreach (var block in container.Where(b => b is not LinkReferenceDefinitionGroup))
        {
            if (loose && lines.Count > 0) lines.Add("");
            lines.AddRange(Lines(block, address));
        }
        return lines;
    }

    static IEnumerable<string> Lines(Block block, Func<string, string?> address)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var title = Text(heading.Inline, address);
                if (heading.Level > 2) return [title];
                return [title, new string(heading.Level == 1 ? '=' : '-', title.Length)];
            case ParagraphBlock paragraph:
                return Text(paragraph.Inline, address).Split('\n');
            case CodeBlock code:
                return code.Lines.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(l => Indent(l, "    "));
            case ListBlock list:
                return ListLines(list, address);
            case Table table:
                return TableLines(table, address);
            default:
                throw new InvalidDataException($"The text copy has no form for a {block.GetType().Name}.");
        }
    }

    static string Indent(string line, string indent) => line.Length == 0 ? line : indent + line;

    static List<string> ListLines(ListBlock list, Func<string, string?> address)
    {
        var lines = new List<string>();
        var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            if (list.IsLoose && lines.Count > 0) lines.Add("");
            var marker = list.IsOrdered ? $"{number}. " : "- ";
            var indent = new string(' ', marker.Length);
            lines.AddRange(Lines(item, list.IsLoose, address).Select((l, i) => i == 0 ? marker + l : Indent(l, indent)));
            number++;
        }
        return lines;
    }

    static List<string> TableLines(Table table, Func<string, string?> address)
    {
        var rows = table.OfType<TableRow>()
            .Select(row => row.OfType<TableCell>().Select(cell => string.Join(' ', Lines(cell, false, address))).ToList())
            .ToList();
        var header = rows[0];
        var widths = header.Select((_, i) => rows.Max(row => i < row.Count ? row[i].Length : 0)).ToList();
        var lines = new List<string>();
        if (widths.Sum() + (2 * (widths.Count - 1)) <= MaxTable)
        {
            rows.Insert(1, header.Select(cell => new string('-', cell.Length)).ToList());
            foreach (var row in rows)
                lines.Add(string.Join("  ", row.Take(widths.Count).Select((cell, i) => cell.PadRight(widths[i]))).TrimEnd());
            return lines;
        }
        foreach (var row in rows.Skip(1))
        {
            if (lines.Count > 0) lines.Add("");
            lines.AddRange(row.Zip(header, (cell, name) => (cell, name)).Where(c => c.cell.Length > 0).Select(c => $"{c.name}: {c.cell}"));
        }
        return lines;
    }

    static string Text(ContainerInline? inlines, Func<string, string?> address)
    {
        if (inlines is null) return "";
        var text = new StringBuilder();
        foreach (var inline in inlines)
        {
            text.Append(inline switch
            {
                LiteralInline literal => literal.Content.ToString(),
                CodeInline code => code.Content,
                LineBreakInline => "\n",
                HtmlEntityInline entity => entity.Transcoded.ToString(),
                AutolinkInline autolink => autolink.Url,
                LinkInline link => LinkText(link, address),
                ContainerInline children => Text(children, address),
                _ => throw new InvalidDataException($"The text copy has no form for a {inline.GetType().Name}."),
            });
        }
        return text.ToString();
    }

    static string LinkText(LinkInline link, Func<string, string?> address)
    {
        var text = Text(link, address);
        var to = string.IsNullOrEmpty(link.Url) ? null : address(link.Url);
        if (to is null || to == text) return text;
        return text.Length == 0 ? to : $"{text} ({to})";
    }
}
