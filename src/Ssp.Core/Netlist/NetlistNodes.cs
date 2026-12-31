using System.Text.RegularExpressions;
using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

/// <summary>
/// Gives each node of the parsed netlist one name. SPICE has no upper case or lower case in a name and has gnd as node 0, but the
/// engine takes in, IN and gnd as three different nodes. The first spelling in the netlist is the name of the node.
/// </summary>
internal static partial class NetlistNodes
{
    private const string Ground = "0";

    /// <summary>Renames the nodes and returns the name of each node of the top level.</summary>
    public static IReadOnlyDictionary<string, string> Rewrite(IEnumerable<Statement> statements) => Rewrite(statements, []);

    private static Dictionary<string, string> Rewrite(IEnumerable<Statement> statements, IEnumerable<Parameter> pins)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // NOTE: a subcircuit can declare a pin with the name gnd. In that subcircuit, gnd is the pin.
        foreach (var pin in pins.OfType<SingleParameter>())
        {
            pin.Value = Name(pin.Value);
        }

        names.TryAdd("gnd", Ground);
        var all = statements.ToList();
        foreach (var part in all.OfType<ParsedComponent>())
        {
            var count = Math.Min(NodeCount(part), part.PinsAndParameters.Count);
            for (var i = 0; i < part.PinsAndParameters.Count; i++)
            {
                switch (part.PinsAndParameters[i])
                {
                    case ExpressionParameter expression: expression.Value = Expression(expression.Value); break;
                    case AssignmentParameter assignment: assignment.Values = assignment.Values.Select(Expression).ToList(); break;
                    case SingleParameter node when i < count: node.Value = Name(node.Value); break;
                }
            }
        }

        foreach (var sub in all.OfType<SubCircuit>())
        {
            Rewrite(sub.Statements, sub.Pins);
        }

        return names;

        string Name(string node) => names.TryGetValue(node, out var name) ? name : names[node] = node;

        string Expression(string text) => NodeVoltage().Replace(text, m =>
        {
            var second = m.Groups["second"].Success ? $",{Name(m.Groups["second"].Value)}" : "";
            return $"{m.Groups["v"].Value}({Name(m.Groups["first"].Value)}{second})";
        });
    }

    // The number of words after the reference that are nodes.
    private static int NodeCount(ParsedComponent part)
    {
        var words = part.PinsAndParameters;
        switch (char.ToUpperInvariant(part.Name[0]))
        {
            case 'R' or 'C' or 'L' or 'V' or 'I' or 'D' or 'B' or 'F' or 'H' or 'W':
                return 2;
            case 'J' or 'Z':
                return 3;
            case 'M' or 'E' or 'G' or 'S' or 'T':
                return 4;
            case 'Q':
                // NOTE: Q1 c b e MODEL or Q1 c b e substrate MODEL. An area can follow the model.
                return words.Count > 4 && words[4] is SingleParameter and not ExpressionParameter && Overrides.Read(words[4].Value) is null ? 4 : 3;
            case 'X':
                var plain = 0;
                while (plain < words.Count && words[plain] is SingleParameter { Value: var word } && !word.Equals("params:", StringComparison.OrdinalIgnoreCase))
                {
                    plain++;
                }

                return plain - 1;
            default:
                return 0;
        }
    }

    [GeneratedRegex(@"\b(?<v>[vV])\(\s*(?<first>[^\s,()]+)\s*(?:,\s*(?<second>[^\s,()]+)\s*)?\)")]
    private static partial Regex NodeVoltage();
}
