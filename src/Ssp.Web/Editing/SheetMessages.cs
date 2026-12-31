using System.Text.RegularExpressions;
using Ssp.Core.Netlist;

namespace Ssp.Web.Editing;

/// <summary>
/// The faults of an unfinished circuit in the words of the sheet: parts, pins and jacks, and what to tap next. The CLI
/// keeps the messages of the core, which name nodes and directives.
/// </summary>
public static partial class SheetMessages
{
    /// <summary>The message for a user of the drawing. A message that has no other words stays as it is.</summary>
    public static string For(Diagnostic diagnostic, LoadedCircuit circuit)
    {
        var message = diagnostic.Message;
        if (message.StartsWith("The netlist is empty", StringComparison.Ordinal)
            || (message.StartsWith("The solver rejects the circuit", StringComparison.Ordinal) && !circuit.Circuit.OfType<SpiceSharp.Components.IComponent>().Any())) return "Nothing to run yet. Tap a part in the palette to start.";
        if (message.StartsWith("No part is connected to ground", StringComparison.Ordinal)) return "No part is connected to ground. Choose Ground, then tap a pin.";
        if (message.StartsWith("The circuit has no input", StringComparison.Ordinal)) return "The circuit has no input. Add a Jack in from the palette.";
        if (message.StartsWith("The circuit has no output", StringComparison.Ordinal)) return "The circuit has no output. Tap the pin where the sound comes out, then tap Jack out.";
        if (LostJack().Match(message) is { Success: true } jack)
        {
            return jack.Groups[1].Value == "input"
                ? "The pin of the Jack in is gone. Tap the pin where the guitar goes in, then tap Jack in."
                : "The pin of the Jack out is gone. Tap the pin where the sound comes out, then tap Jack out.";
        }
        if (NoPath().Match(message) is { Success: true } path && PinOn(circuit, path.Groups[1].Value) is { } pin)
        {
            return $"{pin} has no path to ground for direct current. Connect it to ground with a resistor, for example 1M.";
        }
        return message;
    }

    /// <summary>True for a sheet with nothing on it: each line is blank, a comment or <c>.end</c>.</summary>
    public static bool IsEmpty(string netlist) =>
        netlist.Split('\n').Select(l => l.Trim()).All(l => l.Length == 0 || l[0] == '*' || l.Equals(".end", StringComparison.OrdinalIgnoreCase));

    // The first pin on a node, as the sheet names it. A part inside a subcircuit has a dot in its name and is not on the sheet.
    static string? PinOn(LoadedCircuit circuit, string node) =>
        circuit.Circuit.OfType<SpiceSharp.Components.IComponent>().Where(c => !c.Name.Contains('.'))
            .SelectMany(c => c.Nodes.Select((n, i) => (Node: n, Text: $"{c.Name} pin {i + 1}")))
            .FirstOrDefault(p => string.Equals(p.Node, node, StringComparison.OrdinalIgnoreCase)).Text;

    [GeneratedRegex(@"^The (input|output) node \S+ is not in the circuit\.")]
    private static partial Regex LostJack();

    [GeneratedRegex(@"^Node (\S+) has no DC path to ground\.")]
    private static partial Regex NoPath();
}
