using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// The 12AX7 in models/triode-12ax7.cir against the GE datasheet ET-T509B: the class A characteristics and the
/// resistance-coupled amplifier table.
/// </summary>
public class TriodeModelTests
{
    static readonly string Model = File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "triode-12ax7.cir"));

    static LoadedCircuit Load(FormattableString body)
    {
        var loaded = NetlistLoader.Load("* triode test\n" + Model + "\n" + body.ToString(CultureInfo.InvariantCulture) + "\n.END\n");
        Assert.True(loaded.Diagnostics.Count == 0, string.Join("\n", loaded.Diagnostics.Select(d => d.Message)));
        return loaded;
    }

    // A stage as in the resistance-coupled table: a bypassed cathode resistor and a coupling capacitor into the next grid resistor.
    static LoadedCircuit Stage(double supply, double plate, double load, double cathode) => Load(
        $"* ssp:input in\n* ssp:output out\nVin in 0 DC 0 AC 1 SINE(0 1 1k)\nRg in 0 100k\nVbb bb 0 DC {supply}\nRp bb p {plate}\nX1 p in kk T12AX7\nRk kk 0 {cathode}\nCk kk 0 100u\nCc p out 1u\nRl out 0 {load}");

    // NOTE: The gains of these rows. The fit uses the whole table, so this checks the engine and the fit, and it is no independent proof of the model.
    [Theory]
    [InlineData(180, 100e3, 240e3, 1100, 46)]
    [InlineData(300, 100e3, 240e3, 900, 50)]
    [InlineData(180, 240e3, 240e3, 2000, 54)]
    [InlineData(300, 240e3, 510e3, 1800, 64)]
    public void ACommonCathodeStageHasThePublishedGain(double supply, double plate, double load, double cathode, double published)
    {
        var ac = Analyses.FrequencyResponse(Stage(supply, plate, load, cathode), new DecadeSweep(1000, 10_000, 1));

        var gain = Math.Pow(10, ac.MagnitudeDb["out"][0] / 20);
        Assert.InRange(gain, 0.92 * published, 1.08 * published);
    }

    // The sheet: 250 V and -2 V give 1.2 mA, 100 V and -1 V give 0.5 mA.
    [Theory]
    [InlineData(250, -2, 1.2e-3)]
    [InlineData(100, -1, 0.5e-3)]
    public void ThePlateCurrentIsNearTheClassAValueOfTheSheet(double plate, double grid, double published)
    {
        var op = Analyses.OperatingPoint(Load($"Vp p 0 DC {plate}\nVg g 0 DC {grid}\nX1 p g 0 T12AX7"));

        Assert.InRange(-op.SourceCurrents["Vp"], 0.84 * published, 1.16 * published);
    }

    // NOTE: 20 V peak drives the grid far above the cathode and the tube far below cutoff. The solver must not stop.
    [Fact]
    public void AnOverdrivenStageRendersAndClips()
    {
        const int Rate = 48_000;
        var input = Enumerable.Range(0, Rate / 20).Select(i => 20 * Math.Sin(2 * Math.PI * 200 * i / Rate)).ToArray();

        var output = Analyses.Render(Stage(300, 100e3, 240e3, 900), input, Rate, 1);

        Assert.Equal(input.Length, output.Length);
        Assert.All(output, v => Assert.InRange(v, -300, 300));
        Assert.True(output.Max() - output.Min() > 100, $"The output swings {output.Max() - output.Min()} V.");
    }
}
