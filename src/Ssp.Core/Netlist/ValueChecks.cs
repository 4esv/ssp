using System.Globalization;
using System.Text.RegularExpressions;
using SpiceSharp;
using SpiceSharp.Components;
using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

/// <summary>Finds the faults in the value of a resistor, a capacitor or an inductor, and says what to write in its place.</summary>
internal static partial class ValueChecks
{
    // The engine raises a resistance of 0 to this value, in ohm.
    private const double NoResistance = 1e-12;

    private static readonly HashSet<string> Constants = new(StringComparer.OrdinalIgnoreCase)
    {
        "pi", "e", "i", "j", "true", "false", "temp", "temper", "time", "freq", "omega", "boltz", "echarge", "kelvin", "planck", "c",
    };

    /// <summary>The names that the .param, .step and .subckt lines set.</summary>
    public static HashSet<string> Parameters(IReadOnlyCollection<Statement> statements) =>
        statements.OfType<Control>().SelectMany(c => c.Parameters.OfType<Parameter>())
            .Concat(statements.OfType<SubCircuit>().SelectMany(s => s.DefaultParameters))
            .Select(p => p is AssignmentParameter a ? a.Name : p.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static Diagnostic? Check(ParsedComponent part, HashSet<string> models, HashSet<string> parameters)
    {
        var line = part.LineInfo?.LineNumber;
        var where = $"{part.Name} on line {line}";
        if (part.PinsAndParameters.Count < 3)
        {
            return Error($"{where} has no value.");
        }

        var parameter = part.PinsAndParameters[2];
        var word = parameter.Value;
        if (parameter is not SingleParameter)
        {
            return DecimalComma().IsMatch(word) ? Error($"{where} has the value {word}. Use a point and not a comma: {word.Replace(',', '.')}.") : null;
        }

        if (parameter is ExpressionParameter)
        {
            var unknown = word.Contains('(') ? null
                : Names().Matches(word).Select(m => m.Value).FirstOrDefault(n => !parameters.Contains(n) && !Constants.Contains(n));
            return unknown is null ? null : Error($"{where} uses {{{word}}}. The netlist has no .param line that sets {unknown}.");
        }

        if (models.Contains(word))
        {
            return null;
        }

        // NOTE: RV1 top wiper bottom 100k is the usual first try at a pot.
        if (part.PinsAndParameters.Count > 3 && part.Name[0] is 'R' or 'r' && (word == "0" || char.IsAsciiLetter(word[0]))
            && part.PinsAndParameters[3] is SingleParameter { Value: var fourth } && Overrides.Read(fourth) is not null)
        {
            return Error($"{where} has three nodes. A pot is two resistors: {part.Name}_1 from the top to the wiper, and {part.Name}_2 from the wiper to the bottom.");
        }

        var kind = char.ToUpperInvariant(part.Name[0]);
        if (Overrides.Read(word) is not { } read)
        {
            var example = kind switch { 'R' => "10k", 'C' => "100n", _ => "10m" };
            return part.PinsAndParameters.Count == 3 ? Error($"{where} has the value {word}, which is not a number. Write a value such as {example}.") : null;
        }

        return kind switch
        {
            'R' when read.Value <= 0 => Error($"{where} has a value of {word}. A resistor needs a value above 0."),
            'C' when read.Value < 0 => Error($"{where} has a value of {word}. A capacitor needs a value of 0 or more."),
            'L' when read.Value < 0 => Error($"{where} has a value of {word}. An inductor needs a value above 0."),
            _ when Unit(part, word, models) is { } unit => Error($"{where} has a space in its value. Write {word}{unit}."),
            _ when CapitalScale(kind, part.Name, word, read.Value) is { } capital => new Diagnostic(Severity.Warning, $"{where} has the value {word}. {capital}", line),
            // NOTE: #364: the reader ignores letters after the number. A letter that is not a unit is a likely typo.
            _ when read.Stray.Length > 0 => new Diagnostic(Severity.Warning, $"{part.Name} has the value {word}. ssp reads it as {Text(read.Value)}. The letters '{read.Stray}' are not a unit.", line),
            _ => null,
        };

        Diagnostic Error(string message) => new(Severity.Error, message, line);
    }

    /// <summary>Finds the resistors that have a value of 0 or less from an expression. The reader gives them a value near 0 with no error.</summary>
    public static IEnumerable<Diagnostic> ZeroResistors(IEnumerable<Statement> statements, Circuit circuit)
    {
        var zero = circuit.OfType<Resistor>().Where(r => r.Parameters.Resistance <= NoResistance)
            .Select(r => r.Name[(r.Name.LastIndexOf('.') + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var part in NetlistChecks.Flatten(statements).OfType<ParsedComponent>().Where(p => zero.Contains(p.Name)))
        {
            if (part.PinsAndParameters.Count > 2 && part.PinsAndParameters[2] is ExpressionParameter or AssignmentParameter)
            {
                var line = part.LineInfo?.LineNumber;
                yield return new Diagnostic(Severity.Error, $"{part.Name} on line {line} has a value of 0. A resistor needs a value above 0.", line);
            }
        }
    }

    // The word after a number, when the two together are one value: 10 k.
    private static string? Unit(ParsedComponent part, string word, HashSet<string> models) =>
        part.PinsAndParameters.Count > 3
            && part.PinsAndParameters[3] is SingleParameter and not PercentParameter and { Value: var next }
            && !models.Contains(next) && next.All(char.IsAsciiLetter) && Overrides.Read(word + next) is { Stray.Length: 0 }
            ? next : null;

    // NOTE: a netlist has M as milli and F as femto, as in SPICE. On a schematic, 1M is a megohm and 1F is a farad.
    private static string? CapitalScale(char kind, string name, string word, double value)
    {
        if (CapitalValue().Match(word) is not { Success: true } m)
        {
            return null;
        }

        var number = m.Groups["number"].Value;
        return (kind, m.Groups["milli"].Success) switch
        {
            ('R', true) => $"A netlist reads M as milli, so {name} is {Text(value)} ohm. For megohms, write {number}meg.",
            ('C', true) => $"A netlist reads M as milli, so {name} is {Text(value)} farad. For microfarads, write {number}u.",
            ('C', false) => $"A netlist reads F as femto, so {name} is {Text(value)} farad. For microfarads, write {number}u. For {number} farad, write {number}.",
            _ => null,
        };
    }

    private static string Text(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^[+-]?\d+,\d+[a-zA-Z]*$")]
    private static partial Regex DecimalComma();

    [GeneratedRegex(@"(?<![\w.])[A-Za-z_]\w*")]
    private static partial Regex Names();

    [GeneratedRegex(@"^(?<number>[\d.]+)(?:(?<milli>M)(?:[oO]hms?|OHMS?|R|F)?|F)$")]
    private static partial Regex CapitalValue();
}
