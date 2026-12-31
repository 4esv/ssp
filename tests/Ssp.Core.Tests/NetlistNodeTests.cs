using SpiceSharp.Components;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

// SPICE has no upper case or lower case in a node name, and gnd is node 0.
public class NetlistNodeTests
{
    static string[] Nodes(LoadedCircuit loaded, string part) => ((IComponent)loaded.Circuit[part]).Nodes.ToArray();

    [Theory]
    [InlineData("gnd")]
    [InlineData("GND")]
    [InlineData("Gnd")]
    public void GndIsNodeZero(string ground)
    {
        var loaded = NetlistLoader.Load($"* t\nV1 in {ground} DC 9\nR1 in out 1k\nR2 out {ground} 1k\nB1 b 0 V=V(out,{ground})\nR3 b 0 1k\n.end\n");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(["0", "b", "in", "out"], loaded.NodeNames);
        Assert.Equal(["out", "0"], Nodes(loaded, "R2"));
        Assert.Equal(4.5, Runner.Run($"* t\nV1 in {ground} DC 9\nR1 in out 1k\nR2 out 0 1k\n.end\n", new RunOptions()).OperatingPoint!.NodeVoltages["out"], 6);
    }

    [Fact]
    public void NodeNamesThatDifferOnlyInCaseAreOneNode()
    {
        const string Netlist = "* t\n* ssp:input IN\n* ssp:output OUT\nV1 in 0 DC 9 AC 1\nR1 IN Out 1k\nR2 out 0 1k\nB1 b 0 V=2*V(OUT)\nR3 b 0 1k\n.end\n";
        var loaded = NetlistLoader.Load(Netlist);

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(["0", "Out", "b", "in"], loaded.NodeNames);
        Assert.Equal("in", loaded.Directives.Input);
        Assert.Equal("Out", loaded.Directives.Output);
        var op = Runner.Run(Netlist, new RunOptions()).OperatingPoint!;
        Assert.Equal(4.5, op.NodeVoltages["Out"], 6);
        Assert.Equal(9, op.NodeVoltages["b"], 6);
    }

    // The analyses use the node out when no directive names the output.
    [Fact]
    public void OutInUpperCaseIsTheOutput()
    {
        var run = Runner.Run("* t\n* ssp:input IN\nV1 IN 0 AC 1\nR1 IN OUT 1k\nR2 OUT 0 1k\n.end\n", new RunOptions());

        Assert.Empty(run.Diagnostics);
        Assert.Equal("OUT", run.OutputNode);
        Assert.NotNull(run.Impedance);
    }

    [Fact]
    public void ASubcircuitKeepsItsOwnNodes()
    {
        var loaded = NetlistLoader.Load("""
            * t
            .subckt HALF Inp OUTP gnd
            R1 inp outp 1k
            R2 outp GND 1k
            .ends
            .subckt LOAD a
            R1 A gnd 1k
            .ends
            V1 in 0 DC 9
            X1 IN x low HALF
            X2 X LOAD
            R3 low 0 1k
            .end
            """);

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(["x", "low"], Nodes(loaded, "X1.R2"));
        Assert.Equal(["x", "0"], Nodes(loaded, "X2.R1"));
        Assert.Equal(["in", "x", "low"], loaded.Subcircuits[0].Pins);
    }

    [Fact]
    public void ATransistorKeepsItsModelName()
    {
        var loaded = NetlistLoader.Load("* t\n.model n1 NPN\nV1 N1 0 DC 9\nR1 n1 c 1k\nQ1 C n1 GND n1\n.end\n");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(["c", "N1", "0", "0"], Nodes(loaded, "Q1"));
    }
}
