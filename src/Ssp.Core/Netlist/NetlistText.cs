using System.Text;

namespace Ssp.Core.Netlist;

/// <summary>Writes the signs of a pasted netlist as the plain signs that the parser knows. The line count does not change.</summary>
public static class NetlistText
{
    /// <summary>Gives each line end as a line feed.</summary>
    public static string LineFeeds(string netlist) => netlist.Contains('\r') ? netlist.Replace("\r\n", "\n").Replace('\r', '\n') : netlist;

    /// <summary>
    /// Applies <see cref="PlainSigns"/> to each line that is not a comment, and removes three limits of the parser: the last line needs a
    /// line end, a comment needs a space before its semicolon, and no comment can follow .END.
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

        return string.Join('\n', lines.Select(l => IsComment(l) ? l : PlainSigns(l).Replace(";", " ;"))) + "\n";
    }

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
