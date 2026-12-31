using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

// ssp reads each line of a netlist, or says that it does not.
public class NetlistLostLineTests
{
    const string Rc = "V1 in 0 DC 1\nR1 in out 10k\nC1 out 0 10n\n";

    static Diagnostic Single(string netlist)
    {
        var d = Assert.Single(NetlistLoader.Load(netlist).Diagnostics);
        return d;
    }

    [Theory]
    [InlineData(Rc, "V1")]
    [InlineData("R1 in out 4k7\nV1 in 0 1\nC1 out 0 1n\n", "R1")]
    [InlineData("D1 out 0 1N4148\nV1 in 0 1\nR1 in out 1k\n.model 1N4148 D\n", "D1")]
    [InlineData(".model 1N4148 D(N=2)\nV1 in 0 1\nR1 in out 1k\n", ".model")]
    public void APartOnTheTitleLineGivesAWarning(string netlist, string name)
    {
        var d = Single(netlist + ".end\n");

        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(1, d.Line);
        Assert.Equal($"Line 1 is the title of the netlist, so ssp does not read {name}. Add a title line above it.", d.Message);
    }

    [Theory]
    [InlineData("My first fuzz")]
    [InlineData("RC lowpass filter 10k")]
    [InlineData("Distortion pedal v2")]
    [InlineData("Clean boost 9V")]
    [InlineData(".title KiCad schematic")]
    [InlineData("")]
    public void ATitleGivesNoWarning(string title)
    {
        var loaded = NetlistLoader.Load($"{title}\n{Rc}.end\n");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(3, loaded.Circuit.Count);
    }

    [Theory]
    [InlineData("* t\nV1 in 0 DC 1\nR1 in out 10k\nC1 out 0 10n")]
    [InlineData("* t\nV1 in 0 DC 1\nR1 in out 10k;tone\nC1 out 0 10n;cap\n.end")]
    [InlineData("* t\nV1 in 0 DC 1\nR1 in out 10k\nC1 out 0 10n\n.end\n\n\n* a note\n")]
    [InlineData("* t\rV1 in 0 DC 1\rR1 in out 10k\rC1 out 0 10n\r.end\r")]
    public void TheEndOfALineOrOfTheTextDoesNotStopTheNetlist(string netlist)
    {
        var loaded = NetlistLoader.Load(netlist);

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(3, loaded.Circuit.Count);
    }

    [Theory]
    [InlineData("*ssp:input in\n*ssp:output out\n")]
    [InlineData("* SSP:Input in\n* ssp:OUTPUT out\n")]
    [InlineData("* ssp: input in\n* ssp:output: out\n")]
    [InlineData("* ssp:input in\r* ssp:output out\r")]
    public void ADirectiveIsReadInEachSpelling(string directives)
    {
        var loaded = NetlistLoader.Load($"{directives}{Rc}.end\n");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal("in", loaded.Directives.Input);
        Assert.Equal("out", loaded.Directives.Output);
    }

    [Theory]
    [InlineData("G1 out 0 in 0", "G1 on line 5 is not complete. A part with a name that starts with G needs four nodes and a gain.")]
    [InlineData("E1 out 0 in 0", "E1 on line 5 is not complete. A part with a name that starts with E needs four nodes and a gain.")]
    [InlineData("F1 out 0 V1", "F1 on line 5 is not complete. A part with a name that starts with F needs two nodes, a voltage source and a gain.")]
    [InlineData("Guitar pedal by me", "Guitar on line 5 is not complete. A part with a name that starts with G needs four nodes and a gain. If the line is text, put * before it.")]
    public void APartThatIsNotCompleteIsAnError(string line, string message)
    {
        var d = Single($"* t\n{Rc}{line}\n.end\n");

        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(5, d.Line);
        Assert.Equal(message, d.Message);
    }

    // A name such as 2N3904 starts as a number does.
    [Theory]
    [InlineData("Q1 out in 0 2N3904", "2N3904 NPN(IS=1e-14 BF=200)")]
    [InlineData("Q1 out in 0 0 2N5088", "2N5088 NPN(IS=1e-14 BF=200)")]
    [InlineData("D1 out 0 1N4148", "1N4148 D(IS=2n)")]
    [InlineData("J1 out in 0 2N5458", "2N5458 NJF(VTO=-2)")]
    [InlineData("M1 out in 0 0 2N7000", "2N7000 NMOS(VTO=2)")]
    public void AModelNameThatStartsWithADigitIsFound(string part, string model)
    {
        var run = Runner.Run($"* t\n* ssp:output out\n.model {model}\n{Rc}{part}\n.end\n", new RunOptions());

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Severity.Error);
        Assert.NotNull(run.OperatingPoint);
    }

    [Theory]
    [InlineData("Q1 out in 0 2N3904", "2N3904")]
    [InlineData("D1 out 0 1N4148", "1N4148")]
    [InlineData("J1 out in 0 2N5458", "2N5458")]
    [InlineData("M1 out in 0 0 2N7000", "2N7000")]
    public void AnUnknownModelNameThatStartsWithADigitIsAnError(string part, string model)
    {
        var d = Single($"* t\n{Rc}{part}\n.end\n");

        Assert.Equal(5, d.Line);
        Assert.Equal($"{part[..2]} on line 5 uses the model {model}. The netlist has no .model line with that name.", d.Message);
    }
}
