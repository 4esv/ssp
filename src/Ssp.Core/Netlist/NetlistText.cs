using System.Text;

namespace Ssp.Core.Netlist;

/// <summary>Writes the signs of a pasted netlist as the plain signs that the parser knows. The line count does not change.</summary>
public static class NetlistText
{
    /// <summary>Applies <see cref="PlainSigns"/> to each line that is not a comment.</summary>
    public static string Normalize(string netlist)
    {
        if (netlist.All(char.IsAscii))
        {
            return netlist;
        }

        return string.Join('\n', netlist.Split('\n').Select(line => line.TrimStart().StartsWith('*') ? line : PlainSigns(line)));
    }

    /// <summary>Writes the micro sign as u, the ohm sign as ohm, a wide or fixed space as a space, and a long minus as a minus.</summary>
    public static string PlainSigns(string text)
    {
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
