using System.Globalization;
using System.Text.RegularExpressions;

namespace Ssp.Core.Netlist;

/// <summary>
/// Reads the <c>* ssp:</c> comment lines of a netlist. Other SPICE tools read these lines as comments.
/// </summary>
public static partial class DirectiveParser
{
    // The usual form is "* ssp:input in". The space, the case and a colon after the name do not change the meaning.
    [GeneratedRegex(@"^\*\s*ssp:\s*(?<name>[^\s:]*):?(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex DirectiveLine();

    public static DirectiveResult Parse(string netlist)
    {
        string? title = null, input = null, output = null;
        var knobs = new List<KnobDirective>();
        var parts = new List<PartDirective>();
        var switches = new List<SwitchDirective>();
        var diagnostics = new List<Diagnostic>();

        var lines = NetlistText.LineFeeds(netlist).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (DirectiveLine().Match(lines[i].Trim()) is not { Success: true } match)
            {
                continue;
            }

            var number = i + 1;
            var name = match.Groups["name"].Value.ToLowerInvariant();
            var rest = match.Groups["rest"].Value.Trim();
            var args = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            switch (name)
            {
                case "title":
                    if (rest.Length == 0) Warn("ssp:title needs a text.");
                    else title = rest;
                    break;
                case "input":
                    if (args.Length == 1) input = args[0];
                    else Warn("ssp:input needs one node.");
                    break;
                case "output":
                    if (args.Length == 1) output = args[0];
                    else Warn("ssp:output needs one node.");
                    break;
                case "knob":
                    if (args.Length == 3 && double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var pos))
                        knobs.Add(new KnobDirective(args[0], args[1], pos));
                    else Warn("ssp:knob needs <part> <taper> <pos>, where pos is a number from 0 to 1.");
                    break;
                case "switch":
                    if (args.Length == 2 && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var at))
                        switches.Add(new SwitchDirective(args[0], at));
                    else Warn("ssp:switch needs <part> <pos>, where pos is a whole number.");
                    break;
                case "part":
                    if (args.Length == 2) parts.Add(new PartDirective(args[0], args[1]));
                    else Warn("ssp:part needs <ref> <part-id>.");
                    break;
                default:
                    Warn($"Unknown directive 'ssp:{name}'.");
                    break;
            }

            void Warn(string message) => diagnostics.Add(new Diagnostic(Severity.Warning, message, number));
        }

        return new DirectiveResult(new Directives(title, input, output, knobs, parts, switches), diagnostics);
    }
}
