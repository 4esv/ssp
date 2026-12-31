using Ssp.Core.Analysis;
using Ssp.Core.Diagnostics;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;

namespace Ssp.Core.Tests.Pedals;

/// <summary>Rules for each circuit of the library: a user can turn each knob to its end and still get a result.</summary>
public class LibraryKnobTests
{
    static readonly string Library = Path.Combine(RepoPaths.Root, "circuits", "library");

    public static TheoryData<string> Files() => new(Directory.GetFiles(Library, "*.cir").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));

    static LoadedCircuit Load(string file) => NetlistLoader.Load(File.ReadAllText(Path.Combine(Library, file)));

    [Theory]
    [MemberData(nameof(Files))]
    public void TheCircuitSolvesWithTheKnobsAtEachEnd(string file)
    {
        var count = Load(file).Directives.Knobs.Count;
        for (var ends = 0; ends < 1 << count; ends++)
        {
            Solve(file, i => (ends >> i) & 1);
        }

        for (var knob = 0; knob < count; knob++)
        {
            foreach (var end in new[] { 0.0, 1.0 }) Solve(file, i => i == knob ? end : null);
        }
    }

    // A knob with no position here stays where the file puts it.
    static void Solve(string file, Func<int, double?> position)
    {
        var circuit = Load(file);
        var knobs = circuit.Directives.Knobs.Select((k, i) => position(i) is { } at ? k with { Position = at } : k).ToList();
        circuit = circuit with { Directives = circuit.Directives with { Knobs = knobs } };
        Assert.Empty(Pot.Apply(circuit));

        var op = SolverFailure.OperatingPoint(circuit);

        Assert.True(op.Diagnostic is null, $"{file} with {string.Join(", ", knobs.Select(k => $"{k.Part} at {k.Position}"))}: {op.Diagnostic?.Message}");
        Assert.All(op.Value!.NodeVoltages.Values, v => Assert.True(double.IsFinite(v)));
    }
}
