using System.Text.RegularExpressions;
using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

/// <summary>Finds the lines that the parser drops with no error: a part on the title line, and a source with no gain.</summary>
internal static partial class LineChecks
{
    private static readonly string[] SourceWords = ["AC", "DC", "SIN", "SINE", "PULSE", "PWL", "EXP"];

    public static IEnumerable<Diagnostic> Run(string netlist, IEnumerable<Statement> statements)
    {
        var all = NetlistChecks.Flatten(statements).ToList();
        var title = netlist.Split('\n')[0];
        if (PartName(title, all) is { } name)
        {
            yield return new Diagnostic(Severity.Warning, $"Line 1 is the title of the netlist, so ssp does not read {name}. Add a title line above it.", 1);
        }

        var lines = netlist.Split('\n');
        for (var i = 1; i < lines.Length; i++)
        {
            if (NetlistText.StandardFile(lines[i]) is { } file)
            {
                yield return new Diagnostic(Severity.Info, $"ssp does not have the file {file} on line {i + 1}. It uses the .model lines of the netlist.", i + 1);
            }
        }

        foreach (var part in all.OfType<ParsedComponent>())
        {
            var kind = char.ToUpperInvariant(part.Name[0]);
            var words = part.PinsAndParameters;
            var (needed, needs) = kind switch
            {
                'E' or 'G' => (5, "four nodes and a gain"),
                'F' or 'H' => (4, "two nodes, a voltage source and a gain"),
                _ => (0, ""),
            };
            // NOTE: E1 out 0 VALUE={...} and E1 out 0 POLY(1) ... have fewer plain words.
            if (words.Count >= needed || words.Any(w => w is not SingleParameter or ExpressionParameter))
            {
                continue;
            }

            var line = part.LineInfo?.LineNumber;
            var text = part.Name.Any(char.IsAsciiDigit) ? "" : " If the line is text, put * before it.";
            yield return new Diagnostic(Severity.Error, $"{part.Name} on line {line} is not complete. A part with a name that starts with {kind} needs {needs}.{text}", line);
        }
    }

    // The part or the command that a line has in place of a title. Null for a title.
    private static string? PartName(string line, List<Statement> statements)
    {
        var words = NetlistText.PlainSigns(line).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
        {
            return null;
        }

        if (Command().IsMatch(words[0]))
        {
            return words[0];
        }

        if (words.Length < 4)
        {
            return null;
        }

        var last = words[3];
        var isPart = char.ToUpperInvariant(words[0][0]) switch
        {
            'R' or 'C' or 'L' => IsNumber(last) || last.StartsWith('{'),
            'V' or 'I' => IsNumber(last) || SourceWords.Any(w => last.StartsWith(w, StringComparison.OrdinalIgnoreCase)),
            'D' or 'Q' or 'J' or 'M' => statements.OfType<Model>().Any(m => words.Skip(3).Contains(m.Name, StringComparer.OrdinalIgnoreCase)),
            'X' => statements.OfType<SubCircuit>().Any(s => words.Skip(2).Contains(s.Name, StringComparer.OrdinalIgnoreCase)),
            _ => false,
        };
        // NOTE: "RC lowpass filter 10k" has the form of a part. The name of a part has a digit, or one of its nodes is ground.
        return isPart && (words[0].Any(char.IsAsciiDigit) || words[1..3].Any(w => w is "0" || w.Equals("gnd", StringComparison.OrdinalIgnoreCase))) ? words[0] : null;
    }

    private static bool IsNumber(string word) => Overrides.Read(Overrides.Positional(word) ?? word) is { Stray.Length: 0 };

    [GeneratedRegex(@"^\.(model|param|params|subckt|inc|include|lib|func)$", RegexOptions.IgnoreCase)]
    private static partial Regex Command();
}
