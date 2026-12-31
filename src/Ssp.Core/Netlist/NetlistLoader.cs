using System.Text.RegularExpressions;
using SpiceSharp;
using SpiceSharp.Components;
using SpiceSharpParser;
using SpiceSharpParser.Models.Netlist.Spice.Objects;
using SpiceSharpParser.Models.Netlist.Spice.Objects.Parameters;
using ParsedComponent = SpiceSharpParser.Models.Netlist.Spice.Objects.Component;

namespace Ssp.Core.Netlist;

public static partial class NetlistLoader
{
    /// <summary>
    /// Loads a netlist. A relative <c>.include</c> path resolves against <paramref name="baseDirectory"/>, the directory of the netlist file.
    /// Without a base directory it resolves against the working directory. An include path may be quoted or not.
    /// </summary>
    public static LoadedCircuit Load(string netlist, string? baseDirectory = null)
    {
        netlist = NetlistText.LineFeeds(netlist);
        var diagnostics = new List<Diagnostic>();
        var circuit = new Circuit();
        var subcircuits = new List<SubcircuitInstance>();
        var subcircuitPins = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, string> nodeNames = new Dictionary<string, string>();
        var relativeIncludeLines = RelativeIncludeLines(netlist);
        try
        {
            var parsed = new SpiceNetlistParser().ParseNetlist(QuoteIncludes(NetlistText.Normalize(netlist), baseDirectory));
            // NOTE: #408: a .subckt with no .ends makes the parser report a syntax error at .END. Name the .subckt instead.
            if (OpenSubcircuit(netlist) is { } open)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, $".subckt {open.Name} has no .ends. Add .ends after its last line.", open.Line));
            }
            else foreach (var error in parsed.ValidationResult.Errors)
            {
                var message = ParseError(netlist, error.Message, error.LineInfo?.LineNumber);
                if (error.LineInfo?.LineNumber is { } line
                    && relativeIncludeLines.Contains(line)
                    && message.StartsWith("Netlist include at ", StringComparison.Ordinal))
                {
                    message += ". A relative path is relative to the directory of the netlist file.";
                }

                diagnostics.Add(new Diagnostic(Severity.Error, message, error.LineInfo?.LineNumber));
            }

            // NOTE: These checks come first, so the message names the line and the part. They replace the engine message for the same mistake.
            var parses = diagnostics.Count == 0;
            if (parses)
            {
                diagnostics.AddRange(OtherSettings.Remove(parsed.FinalModel.Statements));
                NetlistValues.Rewrite(parsed.FinalModel.Statements);
                nodeNames = NetlistNodes.Rewrite(parsed.FinalModel.Statements);
                diagnostics.AddRange(LineChecks.Run(netlist, parsed.FinalModel.Statements));
                diagnostics.AddRange(NetlistChecks.Run(parsed.FinalModel.Statements));
            }

            // NOTE: a mistake in one part keeps the other parts, so the editor can draw them. The engine messages are then for the same mistake.
            var mistake = diagnostics.Any(d => d.Severity == Severity.Error);
            if (parses)
            {
                try
                {
                    var model = new SpiceSharpReader().Read(parsed.FinalModel);
                    circuit = model.Circuit;
                    BindModels(parsed.FinalModel.Statements, circuit, subcircuitPins);
                    // NOTE: #482: the engine derives some operators and functions wrongly.
                    BehavioralMath.Correct(circuit);
                    // NOTE: #521: the engine leaves the conductance of RD and RS of a JFET model at 0 until this call, so the channel is open.
                    foreach (var jfet in circuit.OfType<JFETModel>())
                    {
                        jfet.Parameters.CalculateDefaults();
                    }
                    subcircuits.AddRange(Subcircuits(parsed.FinalModel.Statements.OfType<ParsedComponent>()));
                    if (!mistake)
                    {
                        diagnostics.AddRange(OtherSettings.Explain(parsed.FinalModel.Statements,
                            model.ValidationResult.Errors.Select(e => new Diagnostic(Severity.Error, e.Message, e.LineInfo?.LineNumber)).ToList()));
                        diagnostics.AddRange(ValueChecks.ZeroResistors(parsed.FinalModel.Statements, circuit));
                    }
                }
                catch (Exception) when (mistake)
                {
                    // The diagnostics have the mistake that stops the reader.
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ex.Message, null));
        }

        var nodes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entity in circuit)
        {
            if (entity is IComponent component)
            {
                nodes.UnionWith(component.Nodes);
            }
        }

        var directives = DirectiveParser.Parse(netlist);
        diagnostics.AddRange(directives.Diagnostics);

        return new LoadedCircuit(circuit, nodes, diagnostics, WithNodeNames(directives.Directives, nodeNames), subcircuits, subcircuitPins);
    }

    // The directives name a node in any case. The analyses use the node out when no directive names the output, so give them OUT also.
    private static Directives WithNodeNames(Directives directives, IReadOnlyDictionary<string, string> nodeNames)
    {
        var output = directives.Output ?? (nodeNames.TryGetValue("out", out var name) && name != "out" ? name : null);
        return directives with
        {
            Input = directives.Input is { } input ? nodeNames.GetValueOrDefault(input, input) : null,
            Output = output is null ? null : nodeNames.GetValueOrDefault(output, output),
        };
    }

    // NOTE: #365: the line numbers of the .include lines whose path is relative, so a not-found message can name the rule.
    private static HashSet<int> RelativeIncludeLines(string netlist)
    {
        var lines = new HashSet<int>();
        foreach (Match m in IncludeLine().Matches(netlist))
        {
            if (!Path.IsPathRooted(m.Groups["path"].Value.Trim().Trim('"', '\'')))
            {
                lines.Add(LineNumber(netlist, m.Index));
            }
        }

        return lines;
    }

    private static int LineNumber(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    // NOTE: #384: the parser gives token words and a column suffix. Give plain words that name the line instead.
    private static string ParseError(string netlist, string message, int? line)
    {
        if (line is { } n && EndLine(netlist) is { } endLine && n > endLine)
        {
            return "The text after .END is not read. Remove it.";
        }

        if (LocationSuffix().IsMatch(message))
        {
            return "The netlist has a syntax error.";
        }

        return message;
    }

    private static int? EndLine(string netlist)
    {
        var lines = netlist.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim().Equals(".END", StringComparison.OrdinalIgnoreCase))
            {
                return i + 1;
            }
        }

        return null;
    }

    // NOTE: #408: the first .subckt that no .ends closes. The parser reports its end as a syntax error at .END.
    private static (int Line, string Name)? OpenSubcircuit(string netlist)
    {
        var lines = netlist.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (SubcircuitLine().Match(lines[i]) is not { Success: true } m) continue;
            var end = Array.FindIndex(lines, i + 1, l => l.TrimStart().StartsWith(".ends", StringComparison.OrdinalIgnoreCase));
            if (end < 0) return (i + 1, m.Groups[1].Value);
            i = end;
        }

        return null;
    }

    [GeneratedRegex(@"\s*\(at line \d+, start column = \d+, end column = \d+\)$")]
    private static partial Regex LocationSuffix();

    // NOTE: #336: the parser accepts only a quoted include path and resolves it against the working directory. Rewrite each
    // .include line to a quoted path, made absolute against the netlist directory. The line count does not change.
    private static string QuoteIncludes(string netlist, string? baseDirectory) =>
        IncludeLine().Replace(netlist, m =>
        {
            var path = m.Groups["path"].Value.Trim().Trim('"', '\'');
            if (baseDirectory is not null && !Path.IsPathRooted(path))
            {
                path = Path.GetFullPath(Path.Combine(baseDirectory, path));
            }

            return $"{m.Groups["lead"].Value}\"{path}\"";
        });

    [GeneratedRegex("^(?<lead>[ \\t]*\\.inc(?:lude)?[ \\t]+)(?<path>[^\\r\\n]+?)[ \\t]*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex IncludeLine();

    [GeneratedRegex(@"^\s*\.subckt\s+(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex SubcircuitLine();

    // NOTE: the reader flattens each X line into the parts of its subcircuit. Keep the X line, so a rule can find the pins of the instance.
    private static IEnumerable<SubcircuitInstance> Subcircuits(IEnumerable<ParsedComponent> components)
    {
        foreach (var x in components.Where(IsInstance))
        {
            var words = Words(x);
            if (words.Count >= 2)
            {
                yield return new SubcircuitInstance(x.Name, words[^1], words[..^1]);
            }
        }
    }

    private static bool IsInstance(ParsedComponent c) => c.Name.StartsWith('X') || c.Name.StartsWith('x');

    private static List<string> Words(ParsedComponent x) =>
        x.PinsAndParameters.OfType<SingleParameter>().Select(p => p.Value)
            .TakeWhile(v => !v.Equals("params:", StringComparison.OrdinalIgnoreCase)).ToList();

    // NOTE: the parser leaves BipolarJunctionTransistor.Model, Diode.Model, JFET.Model and Mosfet1/2/3.Model unset, so a simulation throws. Bind them from the netlist.
    // A part inside a subcircuit is flattened to X1.D1, and a .model inside the subcircuit to X1.NAME, so walk the X lines to find both.
    private static void BindModels(IEnumerable<Statement> statements, Circuit circuit, Dictionary<string, IReadOnlyList<string>> subcircuitPins)
    {
        var parts = new Dictionary<string, (ParsedComponent Statement, string Scope)>(StringComparer.OrdinalIgnoreCase);
        Collect(statements.ToList(), "", [], new HashSet<SubCircuit>(), parts, subcircuitPins);
        foreach (var bjt in circuit.OfType<BipolarJunctionTransistor>())
        {
            if (string.IsNullOrEmpty(bjt.Model) && parts.TryGetValue(bjt.Name, out var part))
            {
                bjt.Model = ModelName(part.Statement, part.Scope, circuit);
            }
        }
        foreach (var diode in circuit.OfType<Diode>())
        {
            if (string.IsNullOrEmpty(diode.Model) && parts.TryGetValue(diode.Name, out var part))
            {
                diode.Model = ModelName(part.Statement, part.Scope, circuit);
            }
        }
        foreach (var jfet in circuit.OfType<JFET>())
        {
            if (string.IsNullOrEmpty(jfet.Model) && parts.TryGetValue(jfet.Name, out var part))
            {
                jfet.Model = ModelName(part.Statement, part.Scope, circuit);
            }
        }
        foreach (var mosfet in circuit.OfType<IComponent>().Where(c => c is Mosfet1 or Mosfet2 or Mosfet3))
        {
            if (string.IsNullOrEmpty(mosfet.Model) && parts.TryGetValue(mosfet.Name, out var part))
            {
                mosfet.Model = MosfetModelName(part.Statement, part.Scope, circuit);
            }
        }
        // NOTE: #458: the reader flattens K1 and L1 of X1 to X1.K1 and X1.L1, but the K line keeps the plain names L1 and L2.
        foreach (var coupling in circuit.OfType<MutualInductance>().Where(k => k.Name.Contains('.')))
        {
            var scope = coupling.Name[..(coupling.Name.LastIndexOf('.') + 1)];
            if (circuit.Contains(scope + coupling.InductorName1)) coupling.InductorName1 = scope + coupling.InductorName1;
            if (circuit.Contains(scope + coupling.InductorName2)) coupling.InductorName2 = scope + coupling.InductorName2;
        }
    }

    private static void Collect(
        IReadOnlyList<Statement> statements,
        string scope,
        IReadOnlyList<IReadOnlyDictionary<string, SubCircuit>> outer,
        IReadOnlySet<SubCircuit> active,
        Dictionary<string, (ParsedComponent Statement, string Scope)> parts,
        Dictionary<string, IReadOnlyList<string>> subcircuitPins)
    {
        var local = statements.OfType<SubCircuit>().GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        // NOTE: The parser keeps the names a .subckt declares on its Pins. The last definition of a name wins, as for parts.
        foreach (var definition in local.Values)
        {
            subcircuitPins[definition.Name] = definition.Pins.OfType<SingleParameter>().Select(p => p.Value).ToList();
        }

        IReadOnlyList<IReadOnlyDictionary<string, SubCircuit>> scopes = [local, .. outer];
        foreach (var component in statements.OfType<ParsedComponent>())
        {
            parts[scope + component.Name] = (component, scope);
            if (!IsInstance(component) || Words(component) is not [.., var name])
            {
                continue;
            }

            var definition = scopes.Select(d => d.GetValueOrDefault(name)).FirstOrDefault(d => d is not null);
            if (definition is not null && !active.Contains(definition))
            {
                Collect(definition.Statements.ToList(), scope + component.Name + ".", scopes, new HashSet<SubCircuit>(active) { definition }, parts, subcircuitPins);
            }
        }
    }

    // NOTE: the innermost .model wins. X1.X2.NAME, then X1.NAME, then NAME.
    private static string ModelName(ParsedComponent statement, string scope, Circuit circuit) =>
        ResolveModel(statement.PinsAndParameters[^1].Value, scope, circuit);

    // NOTE: on an M line the model is the fifth token (M1 d g s b MODEL …), not the last one, which is W, L or its value.
    private static string MosfetModelName(ParsedComponent statement, string scope, Circuit circuit) =>
        ResolveModel(statement.PinsAndParameters[4].Value, scope, circuit);

    private static string ResolveModel(string model, string scope, Circuit circuit)
    {
        while (scope.Length > 0)
        {
            if (circuit.Contains(scope + model))
            {
                return scope + model;
            }

            var dot = scope.LastIndexOf('.', scope.Length - 2);
            scope = dot < 0 ? "" : scope[..(dot + 1)];
        }

        return model;
    }
}
