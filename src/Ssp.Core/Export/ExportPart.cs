using System.Globalization;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using SpiceSharp.Components;

namespace Ssp.Core.Export;

/// <summary>One pin: the pad number of the part, the name of the pin, and the net on it.</summary>
sealed record ExportPin(string Number, string Name, string Net);

/// <summary>
/// One part as a builder sees it. A pot is one part and not two resistors, a switch is one part, and a subcircuit instance
/// is one part and not the parts of its model. <paramref name="Members"/> has the netlist names in a pot or a switch.
/// </summary>
sealed record ExportPart(string Reference, string Symbol, IReadOnlyList<ExportPin> Pins, string Value, PartRow? Row, bool OnBoard, IReadOnlyList<string> Members)
{
    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    /// <summary>The parts of the circuit, in reference order.</summary>
    public static IReadOnlyList<ExportPart> From(LoadedCircuit circuit, PartMap parts)
    {
        var components = circuit.Circuit.OfType<IComponent>().ToDictionary(c => c.Name, Names);
        var instances = circuit.Subcircuits.Select(x => x.Name).ToHashSet(Names);
        var done = components.Keys.Where(n => instances.Contains(n.Split('.')[0])).ToHashSet(Names);
        var all = new List<ExportPart>();

        // NOTE: A part inside an instance belongs to the model of the instance. An instance in an instance does too.
        foreach (var x in circuit.Subcircuits.Where(x => !x.Name.Contains('.')))
        {
            var names = circuit.SubcircuitPins.FirstOrDefault(p => Names.Equals(p.Key, x.Model)).Value;
            var pins = x.Pins.Select((net, i) => new ExportPin(Number(i), names is not null && i < names.Count ? names[i] : "~", net)).ToList();
            all.Add(new ExportPart(x.Name, x.Model, pins, x.Model, parts.Parts.GetValueOrDefault(x.Name), true, []));
        }

        foreach (var s in circuit.Directives.Switches.DistinctBy(s => s.Part, Names))
        {
            var throws = Enumerable.Range(1, Switch.MaxThrows).Select(n => components.GetValueOrDefault($"{s.Part}_{n}") as Resistor)
                .TakeWhile(r => r is not null && !done.Contains(r.Name)).Select(r => r!).ToList();
            if (throws.Count == 0 || throws.Any(r => !Names.Equals(r.Nodes[0], throws[0].Nodes[0]))) continue;
            done.UnionWith(throws.Select(r => r.Name));
            // NOTE: The common of a changeover switch is its middle pin.
            string[] numbers = throws.Count == 2 ? ["2", "1", "3"] : [.. Enumerable.Range(0, throws.Count + 1).Select(Number)];
            List<ExportPin> pins = [new(numbers[0], "common", throws[0].Nodes[0]), .. throws.Select((r, i) => new ExportPin(numbers[i + 1], $"throw {i + 1}", r.Nodes[1]))];
            all.Add(new ExportPart(s.Part, $"Switch{throws.Count}", pins, throws.Count switch { 1 => "SPST", 2 => "SPDT", var n => $"SP{n}T" }, null, true, throws.Select(r => r.Name).ToList()));
        }

        foreach (var upper in components.Values.OfType<Resistor>().Where(r => r.Name.EndsWith("_1", StringComparison.Ordinal)))
        {
            var name = upper.Name[..^2];
            if (done.Contains(upper.Name) || instances.Contains(name)) continue;
            if (components.GetValueOrDefault(name + "_2") is not Resistor lower || !Names.Equals(upper.Nodes[1], lower.Nodes[0])) continue;
            done.UnionWith([upper.Name, lower.Name]);
            all.Add(new ExportPart(name, "Pot", [new("1", "top", upper.Nodes[0]), new("2", "wiper", upper.Nodes[1]), new("3", "bottom", lower.Nodes[1])],
                Plain(upper.Parameters.Resistance.Value + lower.Parameters.Resistance.Value), null, true, [upper.Name, lower.Name]));
        }

        foreach (var c in components.Values.Where(c => !done.Contains(c.Name))) all.Add(Single(c, parts.Parts.GetValueOrDefault(c.Name)));
        return all.OrderBy(p => p.Reference, Names).ThenBy(p => p.Reference, StringComparer.Ordinal).ToList();
    }

    // NOTE: Transistors in one case shape have their leads in different orders. The pad of a transistor is thus the letter of
    // its lead, and the builder gives it a number from the datasheet. Pad 1 of a diode is its cathode.
    static ExportPart Single(IComponent c, PartRow? row)
    {
        ExportPin Pin(int i, string number, string name) => new(number, name, c.Nodes[i]);
        ExportPart Part(string symbol, IReadOnlyList<ExportPin> pins, string? value, bool onBoard = true) =>
            new(c.Name, symbol, pins, row?.Id ?? (string.IsNullOrEmpty(value) ? c.Name : value), row, onBoard, []);
        IReadOnlyList<ExportPin> plain = c.Nodes.Select((_, i) => Pin(i, Number(i), "~")).ToList();

        return c switch
        {
            Resistor r => Part($"Part{plain.Count}", plain, Plain(r.Parameters.Resistance.Value)),
            Capacitor k => Part($"Part{plain.Count}", plain, Plain(k.Parameters.Capacitance.Value)),
            Inductor l => Part($"Part{plain.Count}", plain, Plain(l.Parameters.Inductance)),
            Diode d => Part("Diode", [Pin(0, "2", "A"), Pin(1, "1", "K")], d.Model),
            // NOTE: The fourth node is the substrate. A transistor with three leads does not have it.
            BipolarJunctionTransistor q => Part("Bipolar", [Pin(0, "C", "C"), Pin(1, "B", "B"), Pin(2, "E", "E")], q.Model),
            JFET j => Part("Jfet", [Pin(0, "D", "D"), Pin(1, "G", "G"), Pin(2, "S", "S")], j.Model),
            _ when c is Mosfet1 or Mosfet2 or Mosfet3 && c.Nodes.Count == 4 && Names.Equals(c.Nodes[2], c.Nodes[3]) =>
                Part("Mosfet", [Pin(0, "D", "D"), Pin(1, "G", "G"), Pin(2, "S", "S")], c.Model),
            _ when c is Mosfet1 or Mosfet2 or Mosfet3 && c.Nodes.Count == 4 =>
                Part("Mosfet4", [Pin(0, "D", "D"), Pin(1, "G", "G"), Pin(2, "S", "S"), Pin(3, "B", "B")], c.Model),
            VoltageSource v => Part($"Part{plain.Count}", plain, Plain(v.Parameters.DcValue.Value) + "V", false),
            _ => Part($"Part{plain.Count}", plain, null, false),
        };
    }

    static string Number(int index) => (index + 1).ToString(CultureInfo.InvariantCulture);

    // A value as a parts shop writes it: 4.7k, 100n, 1M. Three significant digits at most.
    static string Plain(double value)
    {
        if (value == 0 || !double.IsFinite(value)) return value.ToString(CultureInfo.InvariantCulture);
        const string Prefixes = "pnum kMGT";
        var e = Math.Clamp((int)Math.Floor(Math.Log10(Math.Abs(value)) / 3 + 1e-9), -4, 4);
        var m = double.Parse((value / Math.Pow(1000, e)).ToString("G3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (Math.Abs(m) >= 1000 && e < 4) (m, e) = (m / 1000, e + 1);
        return m.ToString("0.####", CultureInfo.InvariantCulture) + (e == 0 ? "" : Prefixes[e + 4]);
    }
}
