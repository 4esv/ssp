using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using PartsApi = Ssp.Core.Parts.Parts;

namespace Ssp.Core.Tests;

/// <summary>
/// The Zener, Schottky and germanium diodes against their datasheets. A current source or a voltage source sets the
/// datasheet condition, and the test reads the other value.
/// </summary>
public class ClippingDiodeTests
{
    static string Lib(string file) => File.ReadAllText(Path.Combine(RepoPaths.Root, "models", file));

    static PartsTable Table => PartsApi.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml"));

    static OpResult Solve(string file, FormattableString body)
    {
        var loaded = NetlistLoader.Load(Lib(file) + "\n" + body.ToString(CultureInfo.InvariantCulture) + "\n.END\n");
        Assert.Empty(loaded.Diagnostics);
        return Analyses.OperatingPoint(loaded);
    }

    static double Forward(string file, string model, double current) =>
        Solve(file, $"I1 0 a {current}\nD1 a 0 {model}").NodeVoltages["a"];

    static double Breakdown(string file, string model, double current) =>
        Solve(file, $"I1 0 k {current}\nD1 0 k {model}").NodeVoltages["k"];

    static double Leakage(string file, string model, double volts) =>
        Math.Abs(Solve(file, $"V1 k 0 {volts}\nD1 0 k {model}").SourceCurrents["V1"]);

    // BZX79 series, Philips, 2002 Feb 27: VF 0.9 V max at IF = 10 mA, for all types.
    // The sheet gives no minimum. A silicon junction is above 0.6 V at 10 mA.
    [Theory]
    [InlineData("DZ_5V1")]
    [InlineData("DZ_9V1")]
    public void AZenerConductsForwardLikeASiliconDiode(string model) =>
        Assert.InRange(Forward("diodes.lib", model, 10e-3), 0.6, 0.9);

    // BZX79-C at IZ = 5 mA: C5V1 4.8 V to 5.4 V, C9V1 8.5 V to 9.6 V. The model is at the nominal voltage.
    [Theory]
    [InlineData("DZ_5V1", 5.1)]
    [InlineData("DZ_9V1", 9.1)]
    public void AZenerHasItsNominalVoltageAtFiveMilliamps(string model, double nominal) =>
        Assert.Equal(nominal, Breakdown("diodes.lib", model, 5e-3), 0.02);

    // BZX79: IR 2 uA max at VR = 2 V for the 5V1, 500 nA max at VR = 6 V for the 9V1.
    [Theory]
    [InlineData("DZ_5V1", 2, 2e-6)]
    [InlineData("DZ_9V1", 6, 500e-9)]
    public void AZenerLeakageIsBelowTheSheetMaximum(string model, double volts, double max) =>
        Assert.InRange(Leakage("diodes.lib", model, volts), 0, max);

    // BAT41, Vishay document 85659, Rev. 2.1: VF 400 mV typ and 450 mV max at 1 mA, 1 V max at 200 mA,
    // IR 100 nA max at 50 V.
    [Fact]
    public void TheBat41MatchesItsSheet()
    {
        Assert.Equal(0.400, Forward("diodes-schottky.lib", "BAT41", 1e-3), 0.005);
        Assert.InRange(Forward("diodes-schottky.lib", "BAT41", 0.2), 0.45, 1.0);
        Assert.InRange(Leakage("diodes-schottky.lib", "BAT41", 50), 0, 100e-9);
    }

    // 1N34A, BKC and MCC sheets: VF 1.0 V max at 5 mA, IR 30 uA max at 10 V.
    // The 0.32 V at 1 mA is the target of the model. No sheet gives it.
    [Fact]
    public void The1N34AMatchesItsSheet()
    {
        Assert.Equal(0.32, Forward("diodes-ge.lib", "1N34A", 1e-3), 0.01);
        Assert.InRange(Forward("diodes-ge.lib", "1N34A", 5e-3), 0.32, 1.0);
        Assert.InRange(Leakage("diodes-ge.lib", "1N34A", 10), 1e-6, 30e-6);
    }

    [Fact]
    public void AGermaniumDiodeClipsBelowASiliconDiode() =>
        Assert.True(Forward("diodes-ge.lib", "1N34A", 1e-3) < Forward("diodes-si.lib", "1N4148", 1e-3) - 0.2);

    [Theory]
    [InlineData("ZENER-5V1", "zener", "DZ_5V1", "diodes.lib")]
    [InlineData("ZENER-9V1", "zener", "DZ_9V1", "diodes.lib")]
    [InlineData("BAT41", "schottky", "BAT41", "diodes-schottky.lib")]
    [InlineData("1N34A", "diode", "1N34A", "diodes-ge.lib")]
    public void ThePartRowNamesAModelInAFileWithAProvenanceHeader(string id, string kind, string model, string file)
    {
        var row = Table.Get(id);

        Assert.NotNull(row);
        Assert.Equal(kind, row.Kind);
        Assert.Equal(model, row.Model);
        Assert.Contains(file, row.Provenance);
        var text = Lib(file);
        Assert.Matches($@"(?im)^\.model\s+{model}\s+D\b", text);
        Assert.StartsWith("* provenance:", text);
        Assert.Contains("https://", text);
    }
}
