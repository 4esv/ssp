using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;

namespace Ssp.Core.Tests.Pedals;

/// <summary>
/// #487: the four library circuits that show the MOSFET, the 12AX7 triode and the transformer. Each netlist states the bias and
/// the gain from a hand calculation, and these tests hold the circuits to those numbers.
/// </summary>
public class NewPartPedalsTests
{
    const string Boost = "boost-mosfet-2n7000.cir";
    const string Overdrive = "overdrive-mosfet-2n7000.cir";
    const string Preamp = "preamp-tube-12ax7.cir";
    const string Octave = "octave-up-transformer.cir";

    const int Fs = 44_100;

    /// <summary>A library circuit with each named knob at a position. The other knobs stay where the file puts them.</summary>
    static LoadedCircuit Load(string file, params (string Knob, double Position)[] set)
    {
        var circuit = NetlistLoader.Load(File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "library", file)));
        Assert.Empty(circuit.Diagnostics);
        var positions = set.ToDictionary(s => s.Knob, s => s.Position);
        var knobs = circuit.Directives.Knobs.Select(k => positions.TryGetValue(k.Part, out var p) ? k with { Position = p } : k).ToList();
        circuit = circuit with { Directives = circuit.Directives with { Knobs = knobs } };
        Assert.Empty(Pot.Apply(circuit));
        return circuit;
    }

    static double GainAtOneKilohertz(LoadedCircuit circuit, string node) =>
        Analyses.FrequencyResponse(circuit, new DecadeSweep(1_000, 10_000, 1)).MagnitudeDb[node][0];

    // The last 100 ms of a 200 ms sine, after the coupling capacitors have charged.
    static double[] Sine(LoadedCircuit circuit, double amplitude, double hz)
    {
        var input = Enumerable.Range(0, Fs / 5).Select(i => amplitude * Math.Sin(2 * Math.PI * hz * i / Fs)).ToArray();
        var output = Analyses.Render(circuit, input, Fs, 2);
        Assert.All(output, v => Assert.True(double.IsFinite(v)));
        return output[(output.Length / 2)..];
    }

    [Theory]
    [InlineData(Boost, "d", 5.3, 27.1)]
    [InlineData(Overdrive, "d1", 5.3, 27.2)]
    [InlineData(Preamp, "a1", 195, 35.0)]
    [InlineData(Octave, "c", 4.8, 39.4)]
    public void TheBiasAndTheGainAgreeWithTheHandCalculation(string file, string node, double volts, double db)
    {
        var circuit = Load(file, ("RV1", 1));

        Assert.InRange(Analyses.OperatingPoint(circuit).NodeVoltages[node], volts * 0.95, volts * 1.05);
        Assert.InRange(GainAtOneKilohertz(circuit, node), db - 1, db + 1);
    }

    [Theory]
    [InlineData(Boost)]
    [InlineData(Overdrive)]
    [InlineData(Preamp)]
    [InlineData(Octave)]
    public void EachKnobRendersAtBothEndsAndChangesTheSound(string file)
    {
        foreach (var knob in Load(file).Directives.Knobs.Select(k => k.Part))
        {
            var ends = new[] { 0.0, 1.0 }.Select(p => Sine(Load(file, (knob, p)), 0.1, 1_000)).ToList();

            var change = ends[0].Zip(ends[1], (a, b) => Math.Abs(a - b)).Max();
            Assert.True(change > 0.02, $"{file}: {knob} from 0 to 1 changes the output by only {change:G3} V.");
        }
    }

    // One MOSFET of the pair is a diode-connected channel (2.0 V), and the other conducts through its body diode (0.6 V).
    [Fact]
    public void TheMosfetPairOfTheOverdriveClipsNearTwoAndAHalfVolts()
    {
        var circuit = Load(Overdrive, ("RV1", 1), ("RV2", 1), ("RV3", 1));

        Assert.InRange(Sine(circuit, 0.1, 1_000).Max(Math.Abs), 1.8, 2.8);
        Assert.InRange(Sine(circuit, 0.2, 1_000).Max(Math.Abs), 1.8, 2.8);
    }

    [Fact]
    public void TheOctaveIsAtLeastTenDecibelsAboveTheNoteThatIsPlayed()
    {
        const double Note = 440;
        var output = Sine(Load(Octave, ("RV2", 1)), 0.05, Note);

        // NOTE: 100 ms holds 44 whole periods of the note, so each harmonic is one bin.
        double Level(int harmonic)
        {
            var step = 2 * Math.PI * harmonic * Note / Fs;
            var (re, im) = (0.0, 0.0);
            for (var i = 0; i < output.Length; i++) (re, im) = (re + output[i] * Math.Cos(step * i), im + output[i] * Math.Sin(step * i));
            return 20 * Math.Log10(Math.Sqrt(re * re + im * im));
        }

        Assert.True(Level(2) > Level(1) + 10, $"The octave is {Level(2) - Level(1):F1} dB above the note.");
    }
}
