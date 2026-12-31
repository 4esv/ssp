using System.Text.RegularExpressions;
using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

/// <summary>Removes the settings of a part or a model that only another program uses, so that its netlist loads.</summary>
internal static partial class OtherSettings
{
    // The ratings and the order data of a part. They do not change the signal.
    private static readonly HashSet<string> Ratings = new(StringComparer.OrdinalIgnoreCase)
    {
        "V", "Irms", "Ipk", "tol", "pwr", "mfg", "pn", "type", "Vceo", "Icrating", "Iave", "Vpk",
    };

    // The parasitic parts of a real part. They change the signal, so ssp says that it does not use them.
    private static readonly HashSet<string> Parasitics = new(StringComparer.OrdinalIgnoreCase) { "Rser", "Lser", "Rpar", "Cpar", "RLshunt" };

    public static List<Diagnostic> Remove(IEnumerable<Statement> statements)
    {
        var diagnostics = new List<Diagnostic>();
        foreach (var statement in NetlistChecks.Flatten(statements))
        {
            if (statement is Model { Parameters.Count: > 0 } model)
            {
                Take(model.Parameters[0] is BracketParameter bracket ? bracket.Parameters : model.Parameters, Ratings);
            }
            else if (statement is ParsedComponent part && "RCLVI".Contains(char.ToUpperInvariant(part.Name[0])))
            {
                // NOTE: V= on a source is its value and not a rating.
                if (char.ToUpperInvariant(part.Name[0]) is not ('V' or 'I'))
                {
                    Take(part.PinsAndParameters, Ratings);
                }

                if (Take(part.PinsAndParameters, Parasitics) is { Count: > 0 } removed)
                {
                    var line = part.LineInfo?.LineNumber;
                    diagnostics.Add(new Diagnostic(Severity.Warning, $"{part.Name} on line {line} has {string.Join(" and ", removed)}. ssp does not use that. To use it, add a part.", line));
                }
            }
        }

        return diagnostics;
    }

    /// <summary>
    /// Gives plain words for the errors of the reader. A setting that the model of the engine does not have becomes a warning:
    /// the reader makes the model from the other settings.
    /// </summary>
    public static IEnumerable<Diagnostic> Explain(IEnumerable<Statement> statements, IReadOnlyList<Diagnostic> errors)
    {
        var models = NetlistChecks.Flatten(statements).OfType<Model>().Where(m => m.LineInfo is not null)
            .GroupBy(m => m.LineInfo.LineNumber).ToDictionary(g => g.Key, g => g.First().Name);
        var settings = errors.Where(e => e.Line is { } line && models.ContainsKey(line) && Setting().Match(e.Message) is { Success: true } m
            && Overrides.Read(m.Groups["value"].Value) is not null).ToList();
        foreach (var model in settings.GroupBy(e => e.Line))
        {
            var names = string.Join(", ", model.Select(e => Setting().Match(e.Message)).Select(m => $"{m.Groups["name"].Value}={m.Groups["value"].Value}"));
            yield return new Diagnostic(Severity.Warning, $"The model {models[model.Key!.Value]} on line {model.Key} has settings that ssp does not use: {names}. Check the spelling.", model.Key);
        }

        foreach (var error in errors.Except(settings))
        {
            yield return UnknownControl().Match(error.Message) is { Success: true } control
                ? error with { Message = $"ssp does not know .{control.Groups["name"].Value} on line {error.Line}. Check its spelling, or remove the line." }
                : error;
        }
    }

    private static List<string> Take(ParameterCollection parameters, HashSet<string> names)
    {
        var removed = new List<string>();
        for (var i = parameters.Count - 1; i >= 0; i--)
        {
            if (parameters[i] is AssignmentParameter { HasFunctionSyntax: false } setting && names.Contains(setting.Name))
            {
                removed.Insert(0, $"{setting.Name}={setting.Value}");
                parameters.RemoveAt(i);
            }
        }

        return removed;
    }

    [GeneratedRegex(@"^Problem with setting parameter: (?<name>\w+)=\{(?<value>.*)\}$")]
    private static partial Regex Setting();

    [GeneratedRegex(@"^Unsupported control: (?<name>\S+)$")]
    private static partial Regex UnknownControl();
}
