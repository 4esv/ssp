using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;
using Ssp.Web.Sharing;

namespace Ssp.Web.Tests;

public class EditorPageTests : BunitContext
{
    // NOTE: The editor redraws the schematic 100 ms after the last key in the netlist box, so a test that types moves the clock.
    readonly ManualTimeProvider time = new();

    public EditorPageTests() => Services.AddSingleton<TimeProvider>(time);

    static string Fixture(string name) => File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "fixtures", name));

    IRenderedComponent<Editor> Run(string netlist)
    {
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        var page = Render<Editor>();
        page.Find("textarea").Input(netlist);
        time.Advance(TimeSpan.FromMilliseconds(100));
        page.Find("button.run").Click();
        return page;
    }

    [Fact]
    public void VoltageTableShowsEachNode()
    {
        var page = Run(Fixture("divider-basic.cir"));

        var rows = page.FindAll("table.voltages tbody tr")
            .Select(r => r.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToArray())
            .ToList();
        // NOTE: Vout = 1 V * 2k / (1k + 2k). Node 0 is ground and is not in the table. The output node is first (#341).
        Assert.Equal(
            [["out", "667 mV"], ["in", "1 V"]],
            rows);
    }

    // NOTE: The TL072 model is a subcircuit. Its nodes (X1.lo, X1.o, X1.x) are internal.
    static string Tl072Buffer() =>
        File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "opamp-tl072.cir")) + "\n" + Fixture("opamp-buffer.cir").Replace("OPAMP", "TL072");

    [Fact]
    public void ResultsShowTopLevelNodesWithTheOutputFirstUntilTheToggleIsOn()
    {
        var page = Run(Tl072Buffer());

        List<string> Nodes() => page.FindAll("table.voltages tbody tr").Select(r => r.GetAttribute("data-node")!).ToList();
        Assert.Equal(["out", "in", "vcc", "vee"], Nodes());
        Assert.Contains("output", page.Find("table.voltages tbody tr").ClassList);

        page.Find("input.show-internal").Change(true);

        Assert.Equal(["out", "X1.lo", "X1.o", "X1.x", "in", "vcc", "vee"], Nodes());
    }

    [Fact]
    public void PlotsShowTheOutputThenEachNodeAndEachLegendColourIsUnique()
    {
        var page = Run(Tl072Buffer());

        List<string> Legend() => page.Find("section.bode svg.line-chart").QuerySelectorAll(".legend text").Select(t => t.TextContent).ToList();
        List<string> Curves() => page.Find("section.bode svg.line-chart").QuerySelectorAll("path.series title").Select(t => t.TextContent).ToList();
        Assert.Equal(["out"], Curves());

        page.Find("input.show-nodes").Change(true);

        Assert.Equal(["out", "in", "vcc", "vee"], Legend());

        page.Find("input.show-internal").Change(true);

        var texts = page.Find("section.bode svg.line-chart").QuerySelectorAll(".legend text").ToList();
        Assert.Contains("X1.o", texts.Select(t => t.TextContent));
        var colours = texts.Select(t => t.GetAttribute("class")).ToList();
        Assert.Equal(colours.Count, colours.Distinct().Count());
    }

    [Fact]
    public void DiagnosticsShowWithSeverity()
    {
        var page = Run(Fixture("diag-dangling-pin.cir"));

        var item = Assert.Single(page.FindAll("ul.diagnostics li"));
        Assert.Contains("warning", item.ClassList);
        Assert.StartsWith("Warning", item.TextContent.Trim());
        Assert.Contains("R3", item.TextContent);
        Assert.NotEmpty(page.FindAll("table.voltages tbody tr"));
    }

    IRenderedComponent<Editor> Open(string hash)
    {
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo("editor#" + hash);
        return Render<Editor>();
    }

    [Fact]
    public void HashLoadsNetlistIntoEditor()
    {
        var netlist = Fixture("divider-basic.cir");

        var page = Open(ShareCodec.Encode(netlist));

        // NOTE: A textarea value has LF line endings. A Windows checkout gives CRLF fixtures.
        Assert.Equal(netlist.Replace("\r\n", "\n"), page.Find("textarea").GetAttribute("value"));
        Assert.Empty(page.FindAll("ul.diagnostics li"));
    }

    [Fact]
    public void BadHashShowsDiagnosticAndEmptyEditor()
    {
        var page = Open("not-a-netlist");

        Assert.Equal("", page.Find("textarea").GetAttribute("value"));
        var item = Assert.Single(page.FindAll("ul.diagnostics li"));
        Assert.Contains("error", item.ClassList);
        Assert.Contains("share link", item.TextContent);
    }

    [Fact]
    public void ShareLinkCarriesNetlist()
    {
        var netlist = Fixture("divider-basic.cir");
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        var page = Render<Editor>();

        page.Find("textarea").Input(netlist);

        time.Advance(TimeSpan.FromMilliseconds(100));

        JSInterop.Mode = JSRuntimeMode.Loose;
        page.Find("button.share").Click();

        var href = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri;
        Assert.Equal(netlist, ShareCodec.Decode(href[(href.IndexOf('#') + 1)..]));
    }

    [Fact]
    public void BodePlotShowsDbAndPhase()
    {
        var page = Run(Fixture("rc-lowpass.cir"));

        var labels = page.FindAll(".bode svg.line-chart text.axis-label.y").Select(t => t.TextContent).ToList();
        Assert.Equal(["Magnitude (dB)", "Phase (°)"], labels);
        Assert.NotEmpty(page.FindAll(".bode svg.line-chart path.series"));
    }

    [Fact]
    public void ImpedancePlotShowsInputAndOutput()
    {
        var page = Run(Fixture("rc-lowpass.cir"));

        var chart = page.Find(".impedance svg.line-chart");
        Assert.Equal("Impedance (Ω)", chart.QuerySelector("text.axis-label.y")!.TextContent);
        Assert.Equal(["input", "output"], chart.QuerySelectorAll("path.series title").Select(t => t.TextContent));
    }

    [Fact]
    public void NoisePlotAxesHaveUnits()
    {
        var page = Run(Fixture("pot-lowpass.cir"));

        var chart = page.Find(".noise svg.line-chart");
        Assert.Equal("Frequency (Hz)", chart.QuerySelector("text.axis-label.x")!.TextContent);
        Assert.Equal("Noise density (V/√Hz)", chart.QuerySelector("text.axis-label.y")!.TextContent);
        Assert.NotEmpty(chart.QuerySelectorAll("path.series"));
    }

    [Fact]
    public void NoInputDirectiveShowsNoNoisePlot()
    {
        var page = Run(Fixture("rc-lowpass.cir"));

        Assert.Empty(page.FindAll(".noise svg.line-chart"));
    }

    [Fact]
    public void ErrorShowsNoTable()
    {
        var page = Run(Fixture("diag-no-ground.cir"));

        var item = Assert.Single(page.FindAll("ul.diagnostics li"));
        Assert.Contains("error", item.ClassList);
        Assert.StartsWith("Error", item.TextContent.Trim());
        Assert.Empty(page.FindAll("table.voltages"));
        Assert.Empty(page.FindAll("svg.line-chart"));
    }

    [Fact]
    public void SchematicShowsNextToEditor()
    {
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        var page = Render<Editor>();

        page.Find("textarea").Input(Fixture("divider-basic.cir"));

        time.Advance(TimeSpan.FromMilliseconds(100));

        // NOTE: In the default layout, the schematic is at the left and the netlist is in the strip at the right of it.
        var text = page.Find(".dock-panel[data-panel=text]");
        Assert.NotNull(text.QuerySelector("textarea"));
        Assert.StartsWith("left: 70%;", text.GetAttribute("style"));
        var schematic = page.Find(".dock-panel[data-panel=schematic]");
        Assert.StartsWith("left: 0%;", schematic.GetAttribute("style"));
        var svg = schematic.QuerySelector(".schematic svg");
        Assert.NotNull(svg);
        Assert.Equal(["R1", "R2", "V1"], svg!.QuerySelectorAll("g[data-ref]").Select(g => g.GetAttribute("data-ref")));
    }

    [Fact]
    public void SchematicUsesTheShippedPartsTable()
    {
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        var page = Render<Editor>();

        page.Find("textarea").Input("* ssp:part D1 1N4148\nV1 a 0 5\nD1 a b DGEN\nR1 b 0 1k\n.MODEL DGEN D\n.END\n");

        time.Advance(TimeSpan.FromMilliseconds(100));

        // NOTE: The diode symbol path. A reference with no part is a box.
        Assert.Contains("M20 -10V10L40 0Z", page.Find(".schematic g[data-ref=\"D1\"]").InnerHtml);
    }

    [Fact]
    public void BadNetlistShowsNoSchematic()
    {
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        var page = Render<Editor>();

        page.Find("textarea").Input("R1 a\n.END\n");

        time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.Empty(page.FindAll(".schematic svg"));
    }

    [Fact]
    public void ErrorAfterEndGivesAButtonThatOpensTheNetlistPanel()
    {
        var page = Typed("* t\nV1 in 0 1\nR1 in out 1k\n.END\nstray text\n");

        var item = Assert.Single(page.FindAll("ul.netlist-errors li"));
        Assert.Contains("The netlist has an error on line 5. Fix it in the Netlist panel. The text after .END is not read. Remove it.", item.TextContent);
        Assert.DoesNotContain("token", item.TextContent);

        // NOTE: Move to another tab first, so the button has a visible effect.
        page.Find(".dock-tab[data-panel=knobs]").Click();
        Assert.Equal("false", page.Find(".dock-tab[data-panel=text]").GetAttribute("aria-selected"));

        page.Find("button.open-netlist").Click();

        Assert.Equal("true", page.Find(".dock-tab[data-panel=text]").GetAttribute("aria-selected"));
        // NOTE: On a phone the bottom sheet shows the panel, so the button opens that sheet too.
        Assert.Equal("text", page.Find(".editor").GetAttribute("data-sheet"));
    }

    IRenderedComponent<Editor> Typed(string netlist)
    {
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        var page = Render<Editor>();
        page.Find("textarea").Input(netlist);
        time.Advance(TimeSpan.FromMilliseconds(100));
        return page;
    }

    static string Text(IRenderedComponent<Editor> page) => page.Find("textarea").GetAttribute("value")!;

    [Fact]
    public void UndoAndRedoAPlacedPart()
    {
        var netlist = Fixture("divider-basic.cir").Replace("\r\n", "\n");
        var page = Typed(netlist);
        Assert.True(page.Find("button.undo").HasAttribute("disabled"));

        page.Find("button.place[data-kind=resistor]").Click();
        var after = Text(page);
        Assert.NotEqual(netlist, after);
        page.Find("button.undo").Click();

        Assert.Equal(netlist, Text(page));
        Assert.True(page.Find("button.undo").HasAttribute("disabled"));
        page.Find("button.redo").Click();
        Assert.Equal(after, Text(page));
        Assert.True(page.Find("button.redo").HasAttribute("disabled"));
    }

    [Fact]
    public void UndoRestoresThePriorSchematic()
    {
        var page = Typed(Fixture("divider-basic.cir"));
        // NOTE: The drawing and the part outlines. The selection and the event handler IDs are not part of the layout.
        string Drawing() => page.Find("figure.schematic > svg:not(.schematic-pins)").OuterHtml + string.Join(";",
            page.FindAll(".schematic rect.part").Select(r => $"{r.GetAttribute("data-ref")} {r.GetAttribute("x")} {r.GetAttribute("y")}"));
        var before = Drawing();

        page.Find(".schematic rect.part[data-ref=R1]").Click();
        page.Find("figure.schematic").KeyDown("ArrowRight");
        Assert.NotEqual(before, Drawing());
        page.Find("button.undo").Click();

        Assert.Equal(before, Drawing());
    }

    [Fact]
    public void UndoRevertsTheWriteBack()
    {
        var netlist = Fixture("divider-basic.cir").Replace("\r\n", "\n");
        var page = Typed(netlist);
        // NOTE: The calculator panel has no undo of its own. The editor history covers the write-back.
        page.Find(".dock-panels").Click();
        page.Find(".dock-open[data-panel=calculators]").Click();
        page.Find("button.write").Click();
        Assert.NotEqual(netlist, Text(page));
        Assert.Empty(page.FindAll(".calculator-panel button.undo"));
        page.Find("button.undo").Click();

        Assert.Equal(netlist, Text(page));
    }

    [Fact]
    public void TextEditClearsTheHistory()
    {
        var page = Typed(Fixture("divider-basic.cir"));
        page.Find("button.place[data-kind=resistor]").Click();

        page.Find("textarea").Input(Text(page) + "* note\n");

        time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.True(page.Find("button.undo").HasAttribute("disabled"));
        Assert.True(page.Find("button.redo").HasAttribute("disabled"));
    }
}
