using System.Text;
using System.Text.RegularExpressions;

namespace Ssp.Core.Netlist;

/// <summary>Writes the signs of a pasted netlist as the plain signs that the parser knows. The line count does not change.</summary>
public static partial class NetlistText
{
    /// <summary>Gives each line end as a line feed.</summary>
    public static string LineFeeds(string netlist) => netlist.Contains('\r') ? netlist.Replace("\r\n", "\n").Replace('\r', '\n') : netlist;

    /// <summary>
    /// Applies <see cref="PlainSigns"/> to each line that is not a comment, and removes three limits of the parser: the last line needs a
    /// line end, a comment needs a space before its semicolon, and no comment can follow .END. A line for another program becomes a comment.
    /// </summary>
    public static string Normalize(string netlist)
    {
        if (string.IsNullOrWhiteSpace(netlist))
        {
            return netlist;
        }

        var lines = LineFeeds(netlist).Split('\n');
        var end = Array.FindIndex(lines, l => l.Trim().Equals(".END", StringComparison.OrdinalIgnoreCase));
        if (end >= 0 && lines.Skip(end + 1).All(l => string.IsNullOrWhiteSpace(l) || IsComment(l)))
        {
            lines = lines[..(end + 1)];
        }

        var control = false;
        for (var i = 0; i < lines.Length; i++)
        {
            // NOTE: line 1 is the title. It can have any text.
            if (IsComment(lines[i]) || i == 0)
            {
                continue;
            }

            var line = PlainSigns(lines[i]).Replace(";", " ;");
            control |= ControlStart().IsMatch(line);
            lines[i] = control || OtherProgram().IsMatch(line) || StandardLibrary().IsMatch(line) ? "*" : QuoteNodes(line);
            control &= !ControlEnd().IsMatch(line);
        }

        return string.Join('\n', lines) + "\n";
    }

    /// <summary>The name of the model file on a .lib line that LTspice adds to each netlist, or null. No user has this file with the netlist.</summary>
    public static string? StandardFile(string line) =>
        StandardLibrary().Match(line) is { Success: true } m ? m.Groups["file"].Value : null;

    // NOTE: the parser takes a node name with a slash, such as /out, only in quotes. A B line has expressions with a slash.
    private static string QuoteNodes(string line)
    {
        if (!line.Contains(" /", StringComparison.Ordinal) && !line.Contains("\t/", StringComparison.Ordinal))
        {
            return line;
        }

        var words = 0;
        return line.TrimStart() is ['.' or '+' or 'B' or 'b', ..] ? line
            : Word().Replace(line, m => ++words is > 1 and < 6 && SlashNode().IsMatch(m.Value) ? $"\"{m.Value}\"" : m.Value);
    }

    [GeneratedRegex(@"\S+")]
    private static partial Regex Word();

    [GeneratedRegex(@"^/[A-Za-z0-9_][^\s""{}=;]*$")]
    private static partial Regex SlashNode();

    [GeneratedRegex(@"^\s*\.control\b", RegexOptions.IgnoreCase)]
    private static partial Regex ControlStart();

    [GeneratedRegex(@"^\s*\.endc\b", RegexOptions.IgnoreCase)]
    private static partial Regex ControlEnd();

    // The lines that tell another program what to show. They do not change the circuit.
    [GeneratedRegex(@"^\s*\.(backanno|save|probe|title|options?\s+(plotwinsize|numdgt)\s*=\s*\S+\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex OtherProgram();

    [GeneratedRegex(@"^\s*\.lib\s+(\S.*[\\/])?(?<file>standard\.(bjt|dio|jft|mos|res|cap|ind|bead))""?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex StandardLibrary();

    private static bool IsComment(string line) => line.TrimStart().StartsWith('*');

    /// <summary>Writes the micro sign as u, the ohm sign as ohm, a wide or fixed space as a space, and a long minus as a minus.</summary>
    public static string PlainSigns(string text)
    {
        if (text.All(char.IsAscii))
        {
            return text;
        }

        var plain = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '\u00b5' or '\u03bc': plain.Append('u'); break;
                case '\u03a9' or '\u2126': plain.Append("ohm"); break;
                case '\u2212' or '\u2010' or '\u2011' or '\u2013': plain.Append('-'); break;
                case '\u200b' or '\u200e' or '\u200f' or '\ufeff': break;
                case > '\u007f' when char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.SpaceSeparator: plain.Append(' '); break;
                default: plain.Append(c); break;
            }
        }

        return plain.ToString();
    }
}
