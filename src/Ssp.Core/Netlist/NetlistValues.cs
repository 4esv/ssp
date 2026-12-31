using System.Text.RegularExpressions;
using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

/// <summary>
/// Writes the values of the parsed netlist in the form that the engine reads. The engine drops the digits after a scale letter,
/// so it reads 4k7 as 4000. Here 4k7 becomes 4.7k.
/// </summary>
internal static partial class NetlistValues
{
    [GeneratedRegex(@"(?<![\w.])\d+(meg|mil|[tgkmunpfrv])\d+(?![\w.])", RegexOptions.IgnoreCase)]
    private static partial Regex PositionalValue();

    public static void Rewrite(IEnumerable<Statement> statements)
    {
        foreach (var statement in NetlistChecks.Flatten(statements))
        {
            switch (statement)
            {
                case ParsedComponent part:
                    ValueOfKind(part);
                    ModelWords(part);
                    Rewrite(part.PinsAndParameters, FirstValue(part.Name[0]));
                    break;
                case SubCircuit sub:
                    foreach (var parameter in sub.DefaultParameters)
                    {
                        Rewrite(parameter);
                    }
                    break;
                case Control control:
                    Rewrite(control.Parameters, int.MaxValue);
                    break;
                case Model model:
                    Rewrite(model.Parameters, int.MaxValue);
                    break;
            }
        }
    }

    // The position of the first word that is a value. The words before it are nodes or a control part. A model name can look like 1N4148,
    // so the plain words of a part with a model do not change.
    private static int FirstValue(char kind) => char.ToUpperInvariant(kind) switch
    {
        'R' or 'C' or 'L' or 'V' or 'I' => 2,
        'F' or 'H' => 3,
        'E' or 'G' => 4,
        _ => int.MaxValue,
    };

    // NOTE: the reader takes R=10k, but not C=10n and L=10m.
    private static void ValueOfKind(ParsedComponent part)
    {
        var kind = part.Name[..1];
        if (kind is "R" or "r" or "C" or "c" or "L" or "l"
            && part.PinsAndParameters.Count > 2
            && part.PinsAndParameters[2] is AssignmentParameter { HasFunctionSyntax: false } value
            && value.Name.Equals(kind, StringComparison.OrdinalIgnoreCase)
            && Overrides.Read(value.Value) is not null)
        {
            Replace(part.PinsAndParameters, 2, value.Value);
        }
    }

    // NOTE: the reader finds the model of a transistor only in a plain word, and the parser does not make 2N3904 a plain word.
    private static void ModelWords(ParsedComponent part)
    {
        for (var i = 3; part.Name[0] is 'Q' or 'q' && i < part.PinsAndParameters.Count; i++)
        {
            if (part.PinsAndParameters[i] is IdentifierParameter name)
            {
                part.PinsAndParameters.RemoveAt(i);
                part.PinsAndParameters.Insert(i, new WordParameter(name.Value, name.LineInfo));
            }
        }
    }

    private static void Rewrite(ParameterCollection parameters, int firstValue)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            switch (parameters[i])
            {
                case BracketParameter bracket:
                    Rewrite(bracket.Parameters, firstValue == int.MaxValue ? firstValue : 0);
                    break;
                case ExpressionParameter expression:
                    expression.Value = Decimal(expression.Value);
                    break;
                case AssignmentParameter assignment:
                    Rewrite(assignment);
                    break;
                case SingleParameter single when i >= firstValue && single is not StringParameter && Overrides.Positional(single.Value) is { } text:
                    Replace(parameters, i, text);
                    break;
            }
        }
    }

    private static void Rewrite(AssignmentParameter assignment) =>
        assignment.Values = assignment.Values.Select(Decimal).ToList();

    private static string Decimal(string expression) =>
        PositionalValue().Replace(expression, m => Overrides.Positional(m.Value) ?? m.Value);

    private static void Replace(ParameterCollection parameters, int index, string value)
    {
        var line = parameters[index].LineInfo;
        parameters.RemoveAt(index);
        parameters.Insert(index, new ValueParameter(value, line));
    }
}
