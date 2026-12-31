using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// The analyses drive the source on the ssp:input node (#523). The base is at 0.62 V, so Ic = IS exp(Vbe/Vt), the gain is gm RC with
/// gm = Ic/Vt, and the input impedance is beta/gm.
/// </summary>
public class InputSourceTests
{
    const double Vt = 1.380649e-23 * 300.15 / 1.602176634e-19;
    const double Vbe = 0.62;
    static readonly double Ic = 1e-14 * (Math.Exp(Vbe / Vt) - 1);
    static readonly double Gain = 20 * Math.Log10(Ic / Vt * 10e3);
    static readonly DecadeSweep At1k = new(1_000, 10_000, 1);

    static LoadedCircuit Stage(string sources, string directive = "* ssp:input in")
    {
        var loaded = NetlistLoader.Load($"""
            * One transistor
            {directive}
            * ssp:output out
            {sources}
            Q1 out in 0 QX
            RC vcc out 10k
            .model QX NPN(IS=1e-14 BF=200)
            .END
            """);
        Assert.True(loaded.Diagnostics.Count == 0, string.Join("\n", loaded.Diagnostics.Select(d => d.Message)));
        return loaded;
    }

    [Theory]
    [InlineData("VCC vcc 0 9\nV1 in 0 DC 0.62")]
    [InlineData("V1 in 0 DC 0.62\nVCC vcc 0 9")]
    [InlineData("VCC vcc 0 9\nV1 0 in DC -0.62")]
    [InlineData("VCC vcc 0 9\nV1 in 0 DC 0.62 AC 1")]
    public void TheResponseIsFromTheInputNotFromTheSupply(string sources)
    {
        var circuit = Stage(sources);

        Assert.Equal(Gain, Analyses.FrequencyResponse(circuit, At1k).MagnitudeDb["out"][0], 2e-2);
    }

    [Fact]
    public void WithNoInputDirectiveTheFirstSourceIsTheInput()
    {
        var ac = Analyses.FrequencyResponse(Stage("VCC vcc 0 9\nV1 in 0 DC 0.62", "* no directive"), At1k);

        Assert.Equal(0, ac.MagnitudeDb["vcc"][0], 1e-9);
    }

    [Fact]
    public void TheResponseDoesNotKeepTheAcValue()
    {
        var circuit = Stage("VCC vcc 0 9\nV1 in 0 DC 0.62");

        Analyses.FrequencyResponse(circuit, At1k);

        Assert.All(circuit.Circuit.OfType<SpiceSharp.Components.VoltageSource>(), v => Assert.Equal(0, v.Parameters.AcMagnitude));
    }

    [Fact]
    public void AnAcCurrentSourceIsTheOnlyDrive()
    {
        var ac = Analyses.FrequencyResponse(Stage("VCC vcc 0 9\nI1 0 in DC 1u AC 1"), At1k);

        Assert.Equal(double.NegativeInfinity, ac.MagnitudeDb["vcc"][0]);
    }

    [Theory]
    [InlineData("VCC vcc 0 9\nV1 in 0 DC 0.62 AC 1")]
    [InlineData("VCC vcc 0 9\nV1 0 in DC -0.62 AC 1")]
    public void TheInputImpedanceIsAtTheInputNodeForEachSourceDirection(string sources)
    {
        var expected = 200 * Vt / Ic;

        Assert.InRange(Analyses.Impedance(Stage(sources), At1k).Input[0].Magnitude, 0.998 * expected, 1.002 * expected);
    }
}
