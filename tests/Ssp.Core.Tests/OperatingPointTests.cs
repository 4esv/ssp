using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

public class OperatingPointTests
{
    [Fact]
    public void DividerOutputIsTwoThirdsVolt()
    {
        var loaded = NetlistLoader.Load(Fixtures.Read("divider-basic.cir"));

        var result = Analyses.OperatingPoint(loaded);

        Assert.Equal(2.0 / 3.0, result.NodeVoltages["out"], 6);
        Assert.Equal(1.0, result.NodeVoltages["in"], 6);
    }

    [Fact]
    public void DividerHasOneEntryForEachNodeSourceAndDevice()
    {
        var loaded = NetlistLoader.Load(Fixtures.Read("divider-basic.cir"));

        var result = Analyses.OperatingPoint(loaded);

        Assert.Equal(new[] { "0", "in", "out" }, result.NodeVoltages.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "V1" }, result.SourceCurrents.Keys);
        Assert.Equal(new[] { "R1", "R2", "V1" }, result.DevicePowers.Keys.OrderBy(k => k, StringComparer.Ordinal));
        // Source V1 delivers 1 V / 3k = 333.33 uA. SPICE sign: current into the positive pin is negative.
        Assert.Equal(-1.0 / 3000.0, result.SourceCurrents["V1"], 9);
        Assert.Equal(1.0 / 3000.0 * 2.0 / 3.0, result.DevicePowers["R2"], 9);
    }

    [Fact]
    public void BjtVceIsWithinFivePercentOfHandCalculation()
    {
        const double handVce = 3.454; // from the header of bjt-ce-bias.cir
        var loaded = NetlistLoader.Load(Fixtures.Read("bjt-ce-bias.cir"));

        var result = Analyses.OperatingPoint(loaded);

        var vce = result.NodeVoltages["c"] - result.NodeVoltages["e"];
        Assert.InRange(vce, handVce * 0.95, handVce * 1.05);
        Assert.Contains("Q1", result.DevicePowers.Keys);
    }

    // NOTE: #522: a part that delivers power has a negative value, so the powers of all parts add to 0.
    [Theory]
    [InlineData("NPN stage", "V1 in 0 0.68\nVCC vcc 0 9\nQ1 c in 0 QX\nRC vcc c 1k\n.model QX NPN(IS=1e-14 BF=200 RB=100 RE=5 RC=10)")]
    [InlineData("PNP stage", "V1 in 0 -0.68\nVCC vcc 0 -9\nQ1 c in 0 QX\nRC vcc c 1k\n.model QX PNP(IS=1e-14 BF=200 RB=100 RE=5 RC=10)")]
    [InlineData("current source and diode", "I1 0 a 10m\nR1 a b 100\nD1 b 0 DX\n.model DX D(IS=1e-14 RS=10)")]
    [InlineData("voltage-controlled sources", "V1 in 0 1\nR0 in 0 1k\nE1 a 0 in 0 2\nR1 a 0 1k\nG1 0 b in 0 1m\nR2 b 0 1k")]
    [InlineData("current-controlled sources", "V1 in 0 1\nR0 in s 1k\nVS s 0 0\nF1 0 a VS 2\nR1 a 0 1k\nH1 b 0 VS 1k\nR2 b 0 1k")]
    [InlineData("behavioral sources", "V1 in 0 1\nR0 in 0 1k\nB1 a 0 V={2*V(in)}\nR1 a 0 1k\nB2 0 b I={0.001*V(in)}\nR2 b 0 1k")]
    public void ThePowersOfAllPartsAddToZero(string name, string body)
    {
        var loaded = NetlistLoader.Load($"* {name}\n{body}\n.END\n");
        Assert.Empty(loaded.Diagnostics);

        var powers = Analyses.OperatingPoint(loaded).DevicePowers;

        // The solver stops when the voltages change by a small part, so the sum is not exactly 0.
        var delivered = -powers.Values.Where(p => p < 0).Sum();
        Assert.True(Math.Abs(powers.Values.Sum()) < 1e-4 * delivered, $"{name}: sum {powers.Values.Sum():G3} W, {string.Join(", ", powers.Select(p => $"{p.Key} {p.Value:G4} W"))}");
        Assert.All(powers.Where(p => p.Key[0] is 'Q' or 'R' or 'D'), p => Assert.True(p.Value >= 0, p.Key));
    }
}
