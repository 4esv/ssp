using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using Ssp.Web.Components;
using Ssp.Web.Schematic;
using SpiceSharp.Components;
using LayoutDoc = Ssp.Core.Layout.Layout;

namespace Ssp.Web.Tests;

/// <summary>An op-amp, a transformer and a triode are one X line each, and the loader flattens that line into the parts inside it. Each edit treats them as one part.</summary>
public class SubcircuitPartEditTests : BunitContext
{
    public static TheoryData<string> Kinds => new() { "opamp5", "transformer", "triode" };

    readonly List<SchematicChange> seen = [];

    static SchematicChange Placed(params string[] kinds) =>
        kinds.Aggregate(new SchematicChange("* test\n.END\n", new LayoutDoc([], [])), (c, kind) => SchematicEdits.Place(c.Netlist, c.Layout, kind));

    static readonly PartsTable Table = Ssp.Core.Parts.Parts.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml"));

    static PartMap Parts(string netlist) => PartMap.Resolve(NetlistLoader.Load(netlist), Table);

    static IReadOnlyList<SubcircuitInstance> Instances(string netlist)
    {
        var circuit = NetlistLoader.Load(netlist);
        Assert.DoesNotContain(circuit.Diagnostics, d => d.Severity == Severity.Error);
        return circuit.Subcircuits;
    }

    IRenderedComponent<SchematicEditor> Editor(SchematicChange start)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<SchematicEditor>(p => p.Add(c => c.Netlist, start.Netlist).Add(c => c.Layout, start.Layout)
            .Add(c => c.Changed, (SchematicChange c) => seen.Add(c)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_tap_selects_the_part_and_every_action_and_key_works_on_it(string kind)
    {
        var editor = Editor(Placed(kind));
        const string X1 = "rect.part[data-ref=X1]";
        void Key(string key, bool ctrl = false) => editor.Find("figure.schematic").KeyDown(new KeyboardEventArgs { Key = key, CtrlKey = ctrl });
        var start = Assert.Single(Placed(kind).Layout.Parts);

        editor.Find(X1).Click();
        Assert.Equal(["delete", "rotate", "flip", "duplicate"], editor.FindAll(".part-actions button").Select(b => b.GetAttribute("data-action")));
        editor.Find(".part-actions button[data-action=rotate]").Click();
        Assert.Equal(90, Assert.Single(seen[^1].Layout.Parts).Rotation);
        Key("ArrowRight");
        Assert.Equal(start.X + Symbols.Grid, Assert.Single(seen[^1].Layout.Parts).X);

        editor.Find(X1).PointerDown(new PointerEventArgs { ClientX = 100, ClientY = 100, PointerId = 1 });
        editor.Find(X1).PointerMove(new PointerEventArgs { ClientX = 140, ClientY = 180, PointerId = 1 });
        editor.Find(X1).PointerUp(new PointerEventArgs { ClientX = 140, ClientY = 180, PointerId = 1 });
        Assert.NotEqual(start.Y, Assert.Single(seen[^1].Layout.Parts).Y);

        editor.Find(X1).Click();
        editor.Find(".part-actions button[data-action=duplicate]").Click();
        Assert.Contains("selected", editor.Find("rect.part[data-ref=X2]").ClassName);
        Key("c", ctrl: true);
        Key("v", ctrl: true);
        Key("x", ctrl: true);
        Assert.Equal(["X1", "X2"], Instances(seen[^1].Netlist).Select(x => x.Name));

        editor.Find(X1).Click();
        editor.Find(".part-actions button[data-action=delete]").Click();
        Assert.Equal("X2", Assert.Single(Instances(seen[^1].Netlist)).Name);
        Assert.Equal("X2", Assert.Single(seen[^1].Layout.Parts).Reference);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Each_new_part_gets_its_own_nodes_and_a_wire_between_two_pins_stays(string kind)
    {
        // The count of X lines, and that no two pins of the parts share a node.
        static void Apart(string netlist, int parts, int pins)
        {
            var nodes = Instances(netlist).SelectMany(x => x.Pins).Concat(NetlistLoader.Load(netlist).Circuit.OfType<IComponent>().Single(c => c.Name == "R1").Nodes).ToList();
            Assert.Equal(parts * pins + 2, nodes.Count);
            Assert.Equal(nodes.Count, nodes.Distinct().Count());
        }
        var count = Symbols.For(kind).Pins.Count;
        var change = Placed(kind, kind, "resistor");
        Apart(change.Netlist, 2, count);
        change = SchematicEdits.Duplicate(change.Netlist, change.Layout, "X1");
        Apart(change.Netlist, 3, count);
        change = SchematicEdits.Paste(change.Netlist, change.Layout, SchematicEdits.Copy(change.Netlist, change.Layout, Parts(change.Netlist), ["X1"])).Change;
        Apart(change.Netlist, 4, count);

        var last = count - 1;
        change = SchematicEdits.Wire(change.Netlist, change.Layout, Parts(change.Netlist), new PinRef("X1", last), new PinRef("X2", last));
        foreach (var gone in new[] { "R1", "X3" }) change = SchematicEdits.Delete(change.Netlist, change.Layout, gone);
        change = SchematicEdits.Cut(change.Netlist, change.Layout, Parts(change.Netlist), ["X4"]).Change;
        Assert.Single(change.Layout.Wires);
        var both = Instances(change.Netlist);
        Assert.Equal(both[0].Pins[last], both[1].Pins[last]);

        // NOTE: No engine component is on a pin that a subcircuit does not use, here b on n1. A new part keeps off its node.
        const string Unused = "* t\n.subckt PART a b\nR1 a 0 1k\n.ends\nX1 in n1 PART\n.END\n";
        Assert.DoesNotMatch(@"(?m)^\w+ .*\bn1\b.*\n(.*\n)*\w+ .*\bn1\b", SchematicEdits.Place(Unused, new LayoutDoc([], []), kind).Netlist);
    }

    [Fact]
    public void The_value_box_sets_the_turns_ratio_of_a_transformer()
    {
        var editor = Editor(Placed("transformer", "opamp5"));
        editor.Find("rect.part[data-ref=X2]").Click();
        Assert.Empty(editor.FindAll("input.value-edit"));
        Assert.StartsWith("X2 JRC4558, node", editor.Find("rect.part[data-ref=X2] title").TextContent);

        editor.Find("rect.part[data-ref=X1]").Click();
        var box = editor.Find("input.value-edit");
        Assert.Equal(("1", "Turns ratio of X1"), (box.GetAttribute("value"), box.GetAttribute("aria-label")));
        box.Input("0.05");
        editor.Find("input.value-edit").KeyDown("Enter");
        Assert.Matches(@"(?m)^X1 (n\d+ ){4}transformer n=0\.05$", seen[^1].Netlist);
        Assert.Contains(">n=0.05</text>", editor.Markup);
        editor.Find("input.value-edit").KeyDown("ArrowUp");
        Assert.Matches(@"(?m)^X1 (n\d+ ){4}transformer n=0\.056$", seen[^1].Netlist);
        editor.Find("input.value-edit").Input("0");
        editor.Find("input.value-edit").KeyDown("Enter");
        Assert.Contains("above zero", editor.Find(".value-error").TextContent);

        // A line with no ratio has the default of the subcircuit, and a new ratio goes on the line.
        var bare = SchematicEdits.SetValue("* t\nX1 a 0 b 0 transformer\n+ lp=2\n.subckt transformer p1 p2 s1 s2 params: n=0.5 lp=10\n.ends\n.END\n", new LayoutDoc([], []), "X1", "2").Netlist;
        Assert.Contains("\nX1 a 0 b 0 transformer\n+ lp=2 n=2\n", bare);
        Assert.Equal("0.5", SchematicEdits.ValueOf(bare.Replace(" n=2", ""), "X1"));
    }

    // NOTE: The layout places a pot P or a switch S as its first line, P_1 or S_1. The editor selects P or S.
    [Theory]
    [InlineData("pot", "RV1")]
    [InlineData("switch-2", "RSW1")]
    public void A_part_of_several_lines_turns_flips_and_moves_by_its_own_reference(string kind, string reference)
    {
        var placed = Placed(kind);
        var change = SchematicEdits.Move(placed.Netlist, SchematicEdits.Flip(placed.Netlist, SchematicEdits.Rotate(placed.Netlist, placed.Layout, reference).Layout, reference, leftToRight: false).Layout, reference, 10, 20);
        var (from, to) = (Assert.Single(placed.Layout.Parts), Assert.Single(change.Layout.Parts));
        Assert.Equal((from.X + 10, from.Y + 20, 270, true), (to.X, to.Y, to.Rotation, to.Flip));
    }
}
