using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;

namespace Ssp.Core.Tests.Pedals;

public class ToneBaxandallActiveTests
{
    // The gain in dB from 10 Hz to 1 MHz, with the two knobs set. Ten points for each decade.
    static IReadOnlyList<double> Gain(string folder, double bass, double treble)
    {
        var circuit = NetlistLoader.Load(File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", folder, "tone-baxandall-active-tl072.cir")));
        Assert.Empty(circuit.Diagnostics);
        var knobs = circuit.Directives.Knobs.Select(k => k with { Position = k.Part == "RV1" ? bass : treble }).ToList();
        circuit = circuit with { Directives = circuit.Directives with { Knobs = knobs } };
        Assert.Empty(Pot.Apply(circuit));
        return Analyses.FrequencyResponse(circuit, new DecadeSweep(10, 1_000_000, 10)).MagnitudeDb["out"];
    }

    // Without a resistor in series with each treble capacitor the gain rises to 38 dB at 100 kHz, where the op-amp has
    // almost no feedback left.
    [Theory]
    [InlineData("library")]
    [InlineData("blocks")]
    public void TheTrebleBoostStopsAtAShelf(string folder)
    {
        var gain = Gain(folder, 0.5, 1);

        Assert.InRange(gain[30], 9, 12);
        Assert.InRange(gain.Max(), 18, 22);
    }

    [Theory]
    [InlineData("library")]
    [InlineData("blocks")]
    public void BothKnobsAtTheMiddleGiveAFlatResponse(string folder) =>
        Assert.All(Gain(folder, 0.5, 0.5).Skip(3).Take(34), db => Assert.InRange(db, -0.5, 0.5));
}
