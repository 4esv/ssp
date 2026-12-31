using SpiceSharp.Components;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

// A netlist from another program loads, or the message names the line, the part and the next step.
public class NetlistExportTests
{
    const string Rc = "* t\nV1 in 0 DC 1\nR1 in out 10k\nC1 out 0 10n\n";

    static Diagnostic Single(string lines) => Assert.Single(NetlistLoader.Load($"{Rc}{lines}\n.end\n").Diagnostics);

    [Fact]
    public void AnLtspiceNetlistLoads()
    {
        var run = Runner.Run("""
            * C:\Users\me\fuzz.asc
            V1 in 0 SINE(0 0.1 440) AC 1
            C1 b in 1µ V=16 Irms=1 Rser=0.1
            R1 vcc b 1Meg tol=5
            R2 vcc c 4k7
            Q1 c b 0 0 2N3904
            C2 out c 100n
            R3 out 0 100K
            V2 vcc 0 9
            .model NPN NPN
            .model PNP PNP
            .model 2N3904 NPN(IS=1E-14 VAF=100 Bf=300 CJC=4E-12 Vceo=40 Icrating=200m mfg=ACME)
            .lib C:\lib\standard.bjt
            .tran 0 10m 0 1u
            .options plotwinsize=0
            .backanno
            .end
            """, new RunOptions());

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Severity.Error);
        Assert.NotNull(run.OperatingPoint);
        Assert.InRange(run.OperatingPoint.NodeVoltages["b"], 0.5, 0.8);
    }

    [Fact]
    public void AKiCadNetlistLoads()
    {
        var loaded = NetlistLoader.Load("""
            .title KiCad schematic
            * ssp:output /out
            V1 /in GND DC 0 AC 1
            C1 Net-(C1-Pad1) /in 100n
            R1 Net-(C1-Pad1) /out 10k
            R2 /out GND 10k
            .save all
            .probe alli
            .end
            """);

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(["/in", "/out", "0", "Net-(C1-Pad1)"], loaded.NodeNames);
        Assert.Equal(["Net-(C1-Pad1)", "/out"], ((IComponent)loaded.Circuit["R1"]).Nodes);
    }

    // A setting that changes the signal is not dropped without a message.
    [Theory]
    [InlineData("R2 out 0 1k Rser=5", "R2 on line 5 has Rser=5. ssp does not use that. To use it, add a part.")]
    [InlineData(".model DX D(Ron=1 Vfwd=0.6)", "The model DX on line 5 has settings that ssp does not use: Ron=1, Vfwd=0.6. Check the spelling.")]
    [InlineData(".model QX NPN(BFF=200)", "The model QX on line 5 has settings that ssp does not use: BFF=200. Check the spelling.")]
    public void ASettingThatSspDoesNotUseGivesAWarning(string line, string message)
    {
        var d = Single(line);

        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(5, d.Line);
        Assert.Equal(message, d.Message);
    }

    [Fact]
    public void AControlBlockIsNotRead()
    {
        var loaded = NetlistLoader.Load($"{Rc}.control\nrun\nplot v(out)\n.endc\n.end\n");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(3, loaded.Circuit.Count);
    }

    [Theory]
    [InlineData("R1 out 0 1k", "R1 on line 5 has the same name as R1 on line 3. Give one of them another name.")]
    [InlineData("r1 out 0 1k", "r1 on line 5 has the same name as R1 on line 3. Give one of them another name.")]
    [InlineData("X1 out 0 TL072", "X1 on line 5 uses the subcircuit TL072. The netlist has no .subckt with that name. Add the lines from .subckt to .ends.")]
    [InlineData("U1 in out 0 TL072", "U1 on line 5: ssp has no part with a name that starts with U. An op-amp or another chip is a subcircuit, and its name starts with X.")]
    [InlineData("P1 in out 0 10k", "P1 on line 5: ssp has no part with a name that starts with P. A pot is two resistors, RP1_1 and RP1_2.")]
    [InlineData("D1 out 0", "D1 on line 5 has no model. Add the name of a .model line after its nodes.")]
    [InlineData("RV1 in out 0 100k", "RV1 on line 5 has three nodes. A pot is two resistors: RV1_1 from the top to the wiper, and RV1_2 from the wiper to the bottom.")]
    [InlineData(".modle N1 NPN", "ssp does not know .modle on line 5. Check its spelling, or remove the line.")]
    public void AMistakeNamesTheLineAndTheNextStep(string line, string message)
    {
        var d = Single(line);

        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(5, d.Line);
        Assert.Equal(message, d.Message);
    }

    // The editor draws the parts that are good while the user corrects the other one.
    [Theory]
    [InlineData("X1 out 0 TL072")]
    [InlineData("R1 out 0 1k")]
    [InlineData("U1 in out 0 TL072")]
    [InlineData("R2 out 0")]
    [InlineData("D1 out 0 1N4148")]
    public void AMistakeInOnePartKeepsTheOtherParts(string line)
    {
        var loaded = NetlistLoader.Load($"{Rc}{line}\n.end\n");

        Assert.Single(loaded.Diagnostics);
        Assert.True(loaded.Circuit.Contains("V1") && loaded.Circuit.Contains("R1") && loaded.Circuit.Contains("C1"));
        Assert.Equal(["0", "in", "out"], loaded.NodeNames);
    }

    [Fact]
    public void ASubcircuitWithTheWrongNumberOfNodesNamesItsPins()
    {
        var d = Single(".subckt DIV a b\nRa a b 1k\n.ends\nX1 in out 0 DIV");

        Assert.Equal(8, d.Line);
        Assert.Equal("X1 on line 8 has 3 nodes. The subcircuit DIV has 2: a b.", d.Message);
    }

    [Fact]
    public void AModelOfTheWrongKindNamesTheKind()
    {
        var d = Single(".model DX D(IS=1n)\nQ1 out in 0 DX");

        Assert.Equal(6, d.Line);
        Assert.Equal("Q1 on line 6 uses the model DX, which has the type D. This part needs NPN or PNP.", d.Message);
    }
}
