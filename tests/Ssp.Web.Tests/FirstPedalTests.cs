using System.Text.RegularExpressions;
using Bunit;
using Ssp.Core;
using Ssp.Core.Analysis;
using Ssp.Core.Audio;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using Ssp.Web.Components;
using Ssp.Web.Schematic;

namespace Ssp.Web.Tests;

/// <summary>
/// The steps of "Draw your first pedal" in docs/web.md, done in the editor. The result is the netlist that the document
/// shows, and it runs with no error, no warning and the numbers of the document.
/// </summary>
public sealed partial class FirstPedalTests : BunitContext
{
    [GeneratedRegex("## Draw your first pedal\n(?<steps>.*?)```spice\n(?<netlist>.*?)```", RegexOptions.Singleline)]
    private static partial Regex Walk();

    static Match Doc() => Walk().Match(File.ReadAllText(Path.Combine(RepoPaths.Root, "docs", "web.md")).ReplaceLineEndings("\n"));

    static string[] Lines(string netlist) =>
        [.. netlist.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != ".end")];

    [Fact]
    public void The_steps_of_the_document_draw_its_netlist()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./js/schematic-canvas.js").Setup<double[]>("paneBox", _ => true).SetResult([0, 0, 1000, 700]);
        var netlist = "not empty";
        var editor = Render<SchematicEditor>(p => p
            .Add(c => c.Netlist, "* old\nR1 a 0 1k\n.end\n")
            .Add(c => c.Changed, (SchematicChange c) => netlist = c.Netlist));

        // NOTE: The editor asks the browser for the size of the canvas, so a change can show after the click returns.
        void Tap(string reference, int pin) => editor.WaitForElement($"circle.pin-hit[data-ref=\"{reference}\"][data-pin=\"{pin}\"]").Click();
        void Active(string reference, int pin)
        {
            editor.WaitForAssertion(() =>
            {
                var now = editor.Find("circle.pin.active");
                Assert.Equal((reference, $"{pin}"), (now.GetAttribute("data-ref"), now.GetAttribute("data-pin")));
            });
        }
        // With no way, any "+" that shows will do.
        void Pick(string? way, string choice)
        {
            editor.WaitForElement(way is null ? "g.pin-add" : $"g.pin-add[data-dir=\"{way}\"]").Click();
            editor.WaitForElement(".pin-menu");
            editor.FindAll(".pin-menu button").Single(b => b.TextContent.Trim() == choice).Click();
        }

        editor.Find("button[data-action=new]").Click(); // 1
        editor.WaitForAssertion(() => Assert.Equal("", netlist.Trim()));
        editor.Find("button.palette-group[data-group=Transistors]").Click(); // 2
        editor.FindAll(".palette-item:not([hidden])").First(b => b.QuerySelector(".palette-name")!.TextContent.Equals("npn", StringComparison.OrdinalIgnoreCase)).Click();
        Tap("Q1", 1); // 3
        Pick("left", "Capacitor");
        Active("C1", 1); // 4
        Pick("left", "Source");
        Active("V1", 1); // 5
        Pick(null, "Ground");
        Tap("Q1", 2); // 6
        Pick("down", "Ground");
        Tap("Q1", 0); // 7
        Pick("up", "Resistor");
        Active("R1", 1);
        Pick("up", "Battery");
        Active("V2", 1); // 8
        Pick(null, "Ground");
        Tap("Q1", 0); // 9
        Pick("right", "Capacitor");
        Active("C2", 1);
        Pick("right", "Pot");
        Active("RV1", 2); // 10
        Pick("down", "Ground");
        Tap("RV1", 1); // 11
        Pick(null, "Jack out");
        Tap("V1", 0); // 12
        Pick(null, "Jack in");
        Tap("C1", 0); // 13
        Pick("up", "Resistor");
        Active("R2", 1);
        Pick("up", "Connect to a pin");
        Tap("Q1", 0);
        editor.Find("rect.part[data-ref=\"R2\"]").Click(); // 14
        editor.WaitForElement("input.value-edit").Input("470k");
        editor.Find("input.value-edit").KeyDown("Enter");

        editor.WaitForAssertion(() => Assert.Equal(Lines(Doc().Groups["netlist"].Value), Lines(Knobs.Turn(netlist, "RV1", 0.2)))); // 16
    }

    [Fact]
    public void The_netlist_of_the_document_runs_clean_and_has_its_numbers()
    {
        var netlist = Doc().Groups["netlist"].Value;
        var result = Runner.Run(netlist, new RunOptions());

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity != Severity.Info);
        var collector = netlist.Split('\n').Single(l => l.StartsWith("Q1 ", StringComparison.Ordinal)).Split(' ')[1];
        Assert.Contains($"at {Eng.NodeVolts(result.OperatingPoint!.NodeVoltages[collector])}.", Doc().Groups["steps"].Value);
    }

    // The document says that the pedal is too loud at 50% and that 20% is a good level.
    [Theory]
    [InlineData(0.5, false)]
    [InlineData(0.2, true)]
    public void The_volume_of_the_document_keeps_the_sound_under_full_scale(double position, bool under)
    {
        var circuit = NetlistLoader.Load(Knobs.Turn(Doc().Groups["netlist"].Value, "RV1", position));
        Assert.Empty(Pot.Apply(circuit));
        var (clip, rate) = new SampleChoice().Samples();
        var ir = Wav.Read(File.OpenRead(Path.Combine(RepoPaths.Root, "models", "ir", "cab-1x12.wav"))).Channels[0];
        var peak = Convolution.Convolve(Analyses.Render(circuit, clip, rate, 1), ir).Max(Math.Abs);

        Assert.InRange(peak, under ? 0.2 : 1, under ? 1 : 10);
    }
}
