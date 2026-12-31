using static Ssp.Core.Tests.Pedals.StarterBench;

namespace Ssp.Core.Tests.Pedals;

/// <summary>The JFET boost and the treble booster give the bias, gain and corners that their netlists calculate by hand.</summary>
public class StarterBoostTests
{
    const string Jfet = "boost-jfet.cir";
    const string Treble = "boost-treble-2n5088.cir";

    [Theory]
    [InlineData(Jfet, "s", 1.36)]
    [InlineData(Jfet, "d", 5.5)]
    [InlineData(Treble, "e", 0.94)]
    [InlineData(Treble, "c", 5.2)]
    public void TheBiasAgreesWithTheHandCalculation(string file, string node, double volts) =>
        Assert.InRange(Volts(Load(file), node), volts * 0.95, volts * 1.05);

    [Theory]
    [InlineData(Jfet, 20)]
    [InlineData(Treble, 22)]
    public void TheGainAgreesWithTheHandCalculation(string file, double db) =>
        Assert.InRange(Gain(Load(file, ("RV1", 1)), 10_000), db - 1, db + 1);

    // The high-pass of the input capacitor and the 68k of the base side is 3 dB down at its corner.
    [Theory]
    [InlineData(1, 1070)]
    [InlineData(2, 235)]
    [InlineData(3, 23)]
    public void TheRangeSwitchMovesTheBassCorner(int position, double hz)
    {
        var circuit = Load(Treble, ("RSW1", position), ("RV1", 1));

        Assert.InRange(Gain(circuit, 10_000) - Gain(circuit, hz), 2, 4.5);
    }

    [Fact]
    public void AnInputOfThreeTenthsOfAVoltIsInsideTheHeadroomOfTheJfet()
    {
        var wave = Sine(Load(Jfet, ("RV1", 1)), 0.3, 1_000);

        Assert.InRange(Peak(wave), 2.7, 3.5);
        // NOTE: The square law bends one side more. A clip would cut one side short by far more than this.
        Assert.InRange(wave.Max() / -wave.Min(), 0.6, 1.0);
    }

    [Theory]
    [InlineData(Jfet)]
    [InlineData(Treble)]
    public void TheVolumeGoesToSilence(string file) => Assert.True(Peak(Sine(Load(file, ("RV1", 0)), 0.1, 1_000)) < 1e-3);
}
