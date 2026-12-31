using SpiceSharp.Components;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

// A value that people write on a schematic is read as they mean it, or ssp says what it reads.
public class NetlistValueTests
{
    static LoadedCircuit Load(string parts) => NetlistLoader.Load($"* t\nV1 in 0 DC 1\n{parts}\n.end\n");

    static double Value(LoadedCircuit loaded, string part)
    {
        Assert.DoesNotContain(loaded.Diagnostics, d => d.Severity == Severity.Error);
        return loaded.Circuit[part] switch
        {
            Resistor r => r.Parameters.Resistance,
            Capacitor c => c.Parameters.Capacitance,
            Inductor l => l.Parameters.Inductance,
            VoltageSource v => v.Parameters.DcValue,
            var e => throw new InvalidOperationException(e.GetType().Name),
        };
    }

    [Theory]
    [InlineData("R1 in 0 4k7", 4700)]
    [InlineData("R1 in 0 2M2", 2.2e6)]
    [InlineData("R1 in 0 2meg2", 2.2e6)]
    [InlineData("R1 in 0 4R7", 4.7)]
    [InlineData("R1 in 0 R=4k7", 4700)]
    [InlineData("C1 in 0 4n7", 4.7e-9)]
    [InlineData("C1 in 0 2u2", 2.2e-6)]
    [InlineData("L1 in 0 2m2", 2.2e-3)]
    [InlineData("V2 a 0 4V5", 4.5)]
    public void ALetterInPlaceOfTheDecimalPointIsRead(string part, double expected)
    {
        var loaded = Load(part);

        Assert.Equal(expected, Value(loaded, part.Split(' ')[0]), expected * 1e-9);
        Assert.Empty(loaded.Diagnostics);
    }

    [Theory]
    [InlineData(".param rt=4k7\nR1 in 0 {rt}", 4700)]
    [InlineData(".param rt=4k7\nR1 in 0 {2*rt}", 9400)]
    [InlineData("R1 in 0 {2*4k7}", 9400)]
    [InlineData(".subckt A a b params: r=1k\nR1 a b {r}\n.ends\nX1 in 0 A params: r=4k7", 4700)]
    public void ALetterInPlaceOfTheDecimalPointIsReadInAParameter(string parts, double expected)
    {
        var loaded = Load(parts);

        Assert.Equal(expected, Value(loaded, parts.StartsWith(".subckt", StringComparison.Ordinal) ? "X1.R1" : "R1"), expected * 1e-9);
    }

    [Theory]
    [InlineData("C1 in 0 1µ", 1e-6)]
    [InlineData("C1 in 0 1\u03bcF", 1e-6)]
    [InlineData("C1 in 0 4µ7", 4.7e-6)]
    [InlineData("R1 in 0 10kΩ", 10e3)]
    [InlineData("R1 in 0 470\u2126", 470)]
    [InlineData("R1 in 0\u00a010k", 10e3)]
    [InlineData("R1 in 0 100R", 100)]
    [InlineData("R1 in 0 10kOhms", 10e3)]
    [InlineData("C1 in 0 10nfarad", 10e-9)]
    public void SignsAndUnitsFromASchematicAreRead(string part, double expected)
    {
        var loaded = Load(part);

        Assert.Equal(expected, Value(loaded, part[..2]), expected * 1e-9);
        Assert.Empty(loaded.Diagnostics);
    }

    [Theory]
    [InlineData("R1 in 0 1M", "R1 on line 3 has the value 1M. A netlist reads M as milli, so R1 is 0.001 ohm. For megohms, write 1meg.")]
    [InlineData("R1 in 0 1.5Mohm", "R1 on line 3 has the value 1.5Mohm. A netlist reads M as milli, so R1 is 0.0015 ohm. For megohms, write 1.5meg.")]
    [InlineData("C1 in 0 10MF", "C1 on line 3 has the value 10MF. A netlist reads M as milli, so C1 is 0.01 farad. For microfarads, write 10u.")]
    [InlineData("C1 in 0 1F", "C1 on line 3 has the value 1F. A netlist reads F as femto, so C1 is 1E-15 farad. For microfarads, write 1u. For 1 farad, write 1.")]
    public void ACapitalLetterThatSpiceReadsAsAVerySmallScaleGivesAWarning(string part, string message)
    {
        var d = Assert.Single(Load(part).Diagnostics);

        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(3, d.Line);
        Assert.Equal(message, d.Message);
    }

    [Theory]
    [InlineData("R1 in 0 1m")]
    [InlineData("R1 in 0 1MEG")]
    [InlineData("R1 in 0 1Megohm")]
    [InlineData("C1 in 0 1UF")]
    [InlineData("C1 in 0 10N")]
    [InlineData("L1 in 0 10mH")]
    public void AClearValueGivesNoWarning(string part) => Assert.Empty(Load(part).Diagnostics);

    [Theory]
    [InlineData("R1 in 0 4,7k", "R1 on line 3 has the value 4,7k. Use a point and not a comma: 4.7k.")]
    [InlineData("C1 in 0 0,1u", "C1 on line 3 has the value 0,1u. Use a point and not a comma: 0.1u.")]
    [InlineData("R1 in 0 10 k", "R1 on line 3 has a space in its value. Write 10k.")]
    [InlineData("C1 in 0 0.1 uF", "C1 on line 3 has a space in its value. Write 0.1uF.")]
    [InlineData("R1 in 0 big", "R1 on line 3 has the value big, which is not a number. Write a value such as 10k.")]
    [InlineData("C1 in 0", "C1 on line 3 has no value.")]
    [InlineData("C1 in 0 -10n", "C1 on line 3 has a value of -10n. A capacitor needs a value of 0 or more.")]
    [InlineData("R1 in 0 {rx}", "R1 on line 3 uses {rx}. The netlist has no .param line that sets rx.")]
    public void AValueThatSspCannotReadSaysWhatToWrite(string part, string message)
    {
        var d = Assert.Single(Load(part).Diagnostics);

        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(3, d.Line);
        Assert.Equal(message, d.Message);
    }

    [Fact]
    public void AParameterOfZeroIsAnErrorForAResistor()
    {
        var d = Assert.Single(Load(".param rt=0\nR1 in 0 {rt}").Diagnostics);

        Assert.Equal(4, d.Line);
        Assert.Equal("R1 on line 4 has a value of 0. A resistor needs a value above 0.", d.Message);
    }

    // The value box of the web app and --set read the same text as the netlist.
    [Theory]
    [InlineData("R1=2M2", 2.2e6)]
    [InlineData("R1=4R7", 4.7)]
    [InlineData("R1=100R", 100)]
    [InlineData("C1=4µ7", 4.7e-6)]
    [InlineData("R1=10kΩ", 10e3)]
    public void AnOverrideReadsTheSameValues(string text, double expected) =>
        Assert.Equal(expected, Overrides.Parse(text).Value, expected * 1e-9);
}
