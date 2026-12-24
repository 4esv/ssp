using System.Text.RegularExpressions;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using Ssp.Web.Library;
using Ssp.Web.Schematic;
using LayoutDoc = Ssp.Core.Layout.Layout;
using Point = Ssp.Core.Layout.Point;

namespace Ssp.Web.Tests;

/// <summary>A part can be on more than one netlist line: a pot and a switch are one line for each resistor, and each line can go on after a <c>+</c>.</summary>
public class SchematicMultiLinePartTests
{
    static readonly PartsTable Table = Ssp.Core.Parts.Parts.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml"));

    static PartMap Parts(string netlist) => PartMap.Resolve(NetlistLoader.Load(netlist), Table);

    // The part of a kind with one pin wired to R1. R1 is wired to R2, so the side of the part has fewer pins. The last wire goes to the part.
    static (SchematicChange Change, string Reference) Wired(string kind, int pin)
    {
        var change = new[] { kind, "resistor", "resistor" }.Aggregate(new SchematicChange("* test\n.END\n", new LayoutDoc([], [])), (c, k) => SchematicEdits.Place(c.Netlist, c.Layout, k));
        var placed = change.Layout.Parts[0].Reference;
        var reference = kind == "pot" || SchematicEdits.IsSwitch(kind) ? placed[..^2] : placed;
        var (r1, r2) = (change.Layout.Parts[1].Reference, change.Layout.Parts[2].Reference);
        change = SchematicEdits.Move(change.Netlist, change.Layout, r1, 200, 400);
        change = SchematicEdits.Move(change.Netlist, change.Layout, r2, 200, 400);
        change = SchematicEdits.Wire(change.Netlist, change.Layout, Parts(change.Netlist), new PinRef(r1, 0), new PinRef(r2, 0));
        return (SchematicEdits.Wire(change.Netlist, change.Layout, Parts(change.Netlist), new PinRef(r1, 0), new PinRef(reference, pin)), reference);
    }

    // Drops a stage on the middle of the longest piece of the last wire. The stage has continuation lines if the netlist has.
    static BlockDrop Drop(string netlist, LayoutDoc layout)
    {
        var block = CircuitLibrary.Blocks.Single(b => b.FileName == "clip-shunt-led.cir");
        var stage = SchematicEdits.Block(netlist.Contains("\n+") ? Wrap(block.Netlist) : block.Netlist, LayoutDoc.Parse(block.Layout!));
        var points = layout.Wires[^1].Points;
        var (a, b) = points.Zip(points.Skip(1)).MaxBy(s => Math.Abs(s.First.X - s.Second.X) + Math.Abs(s.First.Y - s.Second.Y));
        return SchematicEdits.Drop(netlist, layout, Parts(netlist), stage, new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), layout.Wires.Count - 1);
    }

    // Puts each word of each part line on its own continuation line, and back.
    static string Wrap(string netlist) => Regex.Replace(netlist, @"(?m)^[A-Z]\w* .*$", m => m.Value.Replace(" ", "\n+ "));
    static string Unwrap(string netlist) => netlist.Replace("\n+ ", " ");

    [Theory]
    [InlineData("pot", 3)]
    [InlineData("switch-1", 2)]
    [InlineData("switch-2", 3)]
    [InlineData("switch-3", 4)]
    public void A_block_dropped_on_a_wire_moves_only_the_pin_at_its_end(string kind, int pins)
    {
        for (var pin = 0; pin < pins; pin++)
        {
            var (start, reference) = Wired(kind, pin);
            // The nodes of the pins, and the lines of the part with each node replaced by its pin.
            (List<string> Nodes, string Lines) Read(string netlist)
            {
                var circuit = NetlistLoader.Load(netlist);
                Assert.DoesNotContain(circuit.Diagnostics, d => d.Severity == Severity.Error);
                var nodes = SchematicRenderer.Elements(circuit, Parts(netlist)).FirstOrDefault(e => e.Reference == reference)?.Nodes.ToList() ?? [];
                var lines = string.Join('\n', netlist.Split('\n').Where(l => l.StartsWith(reference + "_")));
                return (nodes, Regex.Replace(lines, @"\bn\d+\b", m => $"pin{nodes.IndexOf(m.Value)}"));
            }
            var before = Read(start.Netlist);

            var drop = Drop(start.Netlist, start.Layout);

            Assert.Null(drop.Refused);
            var after = Read(drop.Change.Netlist);
            Assert.Equal(before.Lines, after.Lines);
            Assert.Equal([pin], Enumerable.Range(0, pins).Where(i => before.Nodes[i] != after.Nodes[i]));
        }
    }

    [Theory]
    [InlineData("opamp5", 5)]
    [InlineData("transformer", 4)]
    [InlineData("triode", 3)]
    [InlineData("nmos", 3)]
    [InlineData("pot", 3)]
    [InlineData("switch-3", 4)]
    public void An_edit_of_a_part_on_continuation_lines_is_the_edit_of_the_part_on_one_line(string kind, int pins)
    {
        var wrong = new List<string>();
        for (var pin = 0; pin < pins; pin++)
        {
            var (start, reference) = Wired(kind, pin);
            var layout = start.Layout;
            var net = layout.Wires[^1].Net;
            var spot = new PinRef(reference, pin);
            var edits = new Dictionary<string, Func<string, SchematicChange>>
            {
                ["name"] = n => SchematicEdits.NameNet(n, layout, net, "OUT"),
                ["ground"] = n => SchematicEdits.Ground(n, layout, Parts(n), spot),
                ["wire"] = n => SchematicEdits.Wire(n, layout, Parts(n), new PinRef("R2", 1), spot),
                ["delete wire"] = n => SchematicEdits.DeleteWire(n, layout, Parts(n), layout.Wires.Count - 1),
                ["drop"] = n => Drop(n, layout).Change,
                ["duplicate"] = n => SchematicEdits.Duplicate(n, layout, reference),
                ["paste"] = n => SchematicEdits.Paste(n, layout, SchematicEdits.Copy(n, layout, Parts(n), [reference])).Change,
                ["paste alone"] = n => SchematicEdits.Alone(SchematicEdits.Copy(n, layout, Parts(n), [reference])),
                ["cut"] = n => SchematicEdits.Cut(n, layout, Parts(n), [reference]).Change,
                ["delete"] = n => SchematicEdits.Delete(n, layout, reference),
                ["value"] = n => SchematicEdits.SetValue(n, layout, kind == "transformer" ? reference : "R1", "22"),
                ["flip switch"] = n => new(SchematicEdits.Flip(n, reference), layout),
            };
            if (SchematicEdits.ValueOf(start.Netlist, "R1") != SchematicEdits.ValueOf(Wrap(start.Netlist), "R1")) wrong.Add("read value");
            foreach (var (name, edit) in edits)
            {
                var one = edit(start.Netlist);
                SchematicChange more;
                try { more = edit(Wrap(start.Netlist)); }
                catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException) { wrong.Add($"{name} at pin {pin} throws"); continue; }
                if (Unwrap(one.Netlist) != Unwrap(more.Netlist) || LayoutDoc.Format(one.Layout) != LayoutDoc.Format(more.Layout)) wrong.Add($"{name} at pin {pin}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join(", ", wrong));
    }
}
