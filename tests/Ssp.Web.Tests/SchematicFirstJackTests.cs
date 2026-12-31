using Bunit;
using Ssp.Core;
using Ssp.Core.Diagnostics;
using Ssp.Core.Netlist;
using Ssp.Web.Components;
using Ssp.Web.Schematic;

namespace Ssp.Web.Tests;

public class SchematicFirstJackTests : BunitContext
{
    [Theory]
    [InlineData("jack-in", "* ssp:input ")]
    [InlineData("jack-out", "* ssp:output ")]
    public void A_jack_on_an_empty_circuit_places_a_part_and_the_directive(string kind, string directive)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var seen = new List<SchematicChange>();
        var editor = Render<SchematicEditor>(p => p
            .Add(c => c.Netlist, "")
            .Add(c => c.Changed, (SchematicChange c) => seen.Add(c)));
        Assert.Contains("Tap a part in the palette to start", editor.Find("p.schematic-empty").TextContent);

        editor.Find($"button.palette-item[data-kind=\"{kind}\"]").Click();

        var change = Assert.Single(seen);
        Assert.Contains(directive, change.Netlist);
        Assert.Single(change.Layout.Parts);
        Assert.DoesNotContain("Tap a pin first", editor.Markup);
    }

    IRenderedComponent<SchematicEditor> Editor(string netlist, List<SchematicChange> seen)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<SchematicEditor>(p => p.Add(c => c.Netlist, netlist).Add(c => c.Changed, (SchematicChange c) => seen.Add(c)));
    }

    // NOTE: The source of a Jack in has its return on ground, so the one free pin is the signal.
    [Fact]
    public void A_jack_in_has_one_free_pin_and_a_part_can_go_to_its_right()
    {
        var seen = new List<SchematicChange>();
        var editor = Editor("", seen);

        editor.Find("button.palette-item[data-kind=\"jack-in\"]").Click();

        Assert.Contains("V1 n1 0 ", seen[^1].Netlist);
        Assert.Contains("* ssp:input n1", seen[^1].Netlist);
        Assert.Empty(Problems.Find(NetlistLoader.Load(seen[^1].Netlist)));
        Assert.NotEmpty(editor.FindAll("g.pin-add[data-dir=\"right\"]"));
    }

    [Fact]
    public void A_circuit_built_from_the_jack_in_carries_the_signal()
    {
        var seen = new List<SchematicChange>();
        var editor = Editor("", seen);
        editor.Find("button.palette-item[data-kind=\"jack-in\"]").Click();
        void Add(string dir, string kind)
        {
            editor.Find($"g.pin-add[data-dir=\"{dir}\"]").Click();
            editor.Find($".pin-menu button[data-kind=\"{kind}\"]").Click();
        }
        Add("right", "resistor");
        Add("right", "resistor");
        editor.Find("g.pin-add").Click();
        editor.Find(".pin-menu button[data-action=\"ground\"]").Click();

        var middle = seen[^1].Netlist.Split('\n').Single(l => l.StartsWith("R1 ", StringComparison.Ordinal)).Split(' ')[2];
        var result = Runner.Run(seen[^1].Netlist + $"* ssp:output {middle}\n", new RunOptions());

        Assert.True(result.Diagnostics.All(d => d.Severity != Severity.Error), seen[^1].Netlist + string.Join('\n', result.Diagnostics.Select(d => d.Message)));
        // NOTE: Two equal resistors halve the signal: -6 dB.
        Assert.Equal(-6.02, result.FrequencyResponse!.MagnitudeDb[middle][0], 2);
    }

    [Fact]
    public void A_jack_out_with_no_pin_chosen_says_what_to_tap()
    {
        var seen = new List<SchematicChange>();
        var editor = Editor("* t\nV1 in 0 1\nR1 in a 1k\nR2 a 0 1k\n", seen);

        editor.Find("button.palette-item[data-kind=\"jack-out\"]").Click();

        Assert.Empty(seen);
        Assert.Contains("Tap the pin where the sound comes out", editor.Find(".schematic-hint").TextContent);
    }
}
