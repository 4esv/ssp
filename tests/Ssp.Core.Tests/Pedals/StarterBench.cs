using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;

namespace Ssp.Core.Tests.Pedals;

/// <summary>Loads a library circuit with its knobs and switch at given positions, and measures it.</summary>
internal static class StarterBench
{
    public const int Fs = 44_100;

    /// <summary>The knobs and switches that <paramref name="set"/> does not name stay where the file puts them.</summary>
    public static LoadedCircuit Load(string file, params (string Part, double Position)[] set)
    {
        var circuit = NetlistLoader.Load(File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "library", file)));
        Assert.Empty(circuit.Diagnostics);
        var at = set.ToDictionary(s => s.Part, s => s.Position);
        var knobs = circuit.Directives.Knobs.Select(k => at.TryGetValue(k.Part, out var p) ? k with { Position = p } : k).ToList();
        var switches = circuit.Directives.Switches.Select(s => at.TryGetValue(s.Part, out var p) ? s with { Position = (int)p } : s).ToList();
        circuit = circuit with { Directives = circuit.Directives with { Knobs = knobs, Switches = switches } };
        Assert.Empty(Pot.Apply(circuit));
        Assert.Empty(Switch.Apply(circuit));
        return circuit;
    }

    public static double Volts(LoadedCircuit circuit, string node) => Analyses.OperatingPoint(circuit).NodeVoltages[node];

    /// <summary>The gain at the output in dB at one frequency.</summary>
    public static double Gain(LoadedCircuit circuit, double hz) =>
        Analyses.FrequencyResponse(circuit, new DecadeSweep(hz, hz * 10, 1)).MagnitudeDb[circuit.Directives.Output!][0];

    /// <summary>The last half of a sine, after the coupling capacitors have charged.</summary>
    public static double[] Sine(LoadedCircuit circuit, double amplitude, double hz, double seconds = 0.2)
    {
        var input = Enumerable.Range(0, (int)(Fs * seconds)).Select(i => amplitude * Math.Sin(2 * Math.PI * hz * i / Fs)).ToArray();
        var output = Analyses.Render(circuit, input, Fs, 1);
        Assert.All(output, v => Assert.True(double.IsFinite(v)));
        return output[(output.Length / 2)..];
    }

    public static double Peak(double[] wave) => wave.Max(Math.Abs);
}
