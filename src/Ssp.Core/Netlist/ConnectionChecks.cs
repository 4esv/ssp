using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

/// <summary>Finds the parts that the reader cannot make: a name in use, an unknown kind, no model, a model of the wrong type, or a subcircuit that does not match.</summary>
internal static class ConnectionChecks
{
    public static IEnumerable<Diagnostic> Run(IEnumerable<Statement> statements)
    {
        var all = NetlistChecks.Flatten(statements).ToList();
        var models = new Dictionary<string, Model>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in all.OfType<Model>())
        {
            models.TryAdd(model.Name, model);
        }

        var subcircuits = new Dictionary<string, SubCircuit>(StringComparer.OrdinalIgnoreCase);
        foreach (var sub in all.OfType<SubCircuit>())
        {
            subcircuits[sub.Name] = sub;
        }

        return SameNames(statements)
            .Concat(all.OfType<SubCircuit>().SelectMany(s => SameNames(s.Statements)))
            .Concat(all.OfType<ParsedComponent>().Select(p => Check(p, models, subcircuits)).OfType<Diagnostic>());
    }

    private static IEnumerable<Diagnostic> SameNames(IEnumerable<Statement> statements)
    {
        var used = new Dictionary<string, (string Name, int? Line)>(StringComparer.OrdinalIgnoreCase);
        var scope = statements.ToList();
        foreach (var model in scope.OfType<Model>())
        {
            used.TryAdd(model.Name, ($"the model {model.Name}", model.LineInfo?.LineNumber));
        }

        foreach (var part in scope.OfType<ParsedComponent>())
        {
            var line = part.LineInfo?.LineNumber;
            if (!used.TryAdd(part.Name, (part.Name, line)))
            {
                var first = used[part.Name];
                yield return new Diagnostic(Severity.Error, $"{part.Name} on line {line} has the same name as {first.Name} on line {first.Line}. Give one of them another name.", line);
            }
        }
    }

    private static Diagnostic? Check(ParsedComponent part, Dictionary<string, Model> models, Dictionary<string, SubCircuit> subcircuits)
    {
        var line = part.LineInfo?.LineNumber;
        var where = $"{part.Name} on line {line}";
        var words = part.PinsAndParameters.OfType<SingleParameter>().Select(p => p.Value)
            .TakeWhile(w => !w.Equals("params:", StringComparison.OrdinalIgnoreCase)).ToList();
        var kind = char.ToUpperInvariant(part.Name[0]);
        var text = part.Name.Any(char.IsAsciiDigit) ? "" : " If the line is text, put * before it.";
        return kind switch
        {
            'P' => Error($"{where}: ssp has no part with a name that starts with P. A pot is two resistors, R{part.Name}_1 and R{part.Name}_2.{text}"),
            'A' or 'N' or 'O' or 'U' or 'Y' => Error($"{where}: ssp has no part with a name that starts with {kind}. An op-amp or another chip is a subcircuit, and its name starts with X.{text}"),
            'D' => Model(2, "D"),
            'Q' => Model(3, "NPN", "PNP"),
            'J' => Model(3, "NJF", "PJF"),
            'M' => Model(4, "NMOS", "PMOS"),
            'X' when words.Count >= 2 => Subcircuit(),
            _ => null,
        };

        Diagnostic Error(string message) => new(Severity.Error, message, line);

        Diagnostic? Model(int nodes, params string[] types)
        {
            if (words.Count <= nodes)
            {
                return Error($"{where} has no model. Add the name of a .model line after its nodes.");
            }

            var type = words.Skip(nodes).Where(models.ContainsKey).Select(w => Type(models[w])).FirstOrDefault();
            return type is null || types.Contains(type, StringComparer.OrdinalIgnoreCase) ? null
                : Error($"{where} uses the model {words.Skip(nodes).First(models.ContainsKey)}, which has the type {type}. This part needs {string.Join(" or ", types)}.");
        }

        Diagnostic? Subcircuit()
        {
            if (!subcircuits.TryGetValue(words[^1], out var sub))
            {
                return Error($"{where} uses the subcircuit {words[^1]}. The netlist has no .subckt with that name. Add the lines from .subckt to .ends.");
            }

            var pins = sub.Pins.OfType<SingleParameter>().Select(p => p.Value).ToList();
            return pins.Count == words.Count - 1 ? null
                : Error($"{where} has {words.Count - 1} nodes. The subcircuit {sub.Name} has {pins.Count}: {string.Join(' ', pins)}.");
        }
    }

    private static string? Type(Model model) => model.Parameters.Count == 0 ? null
        : model.Parameters[0] is BracketParameter bracket ? bracket.Name : model.Parameters[0].Value;
}
