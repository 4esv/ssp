using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using PartsApi = Ssp.Core.Parts.Parts;

namespace Ssp.Core.Tests;

/// <summary>
/// The low-noise, PNP, germanium and Darlington transistors against their datasheets. A current source drives the base,
/// a voltage source holds the collector, and the test reads the collector current and the base voltage.
/// </summary>
public class TransistorDatasheetTests
{
    static string Lib(string file) => File.ReadAllText(Path.Combine(RepoPaths.Root, "models", file));

    static OpResult Solve(string file, FormattableString body)
    {
        var loaded = NetlistLoader.Load(Lib(file) + "\n" + body.ToString(CultureInfo.InvariantCulture) + "\n.END\n");
        Assert.True(loaded.Diagnostics.Count == 0, string.Join("\n", loaded.Diagnostics.Select(d => d.Message)));
        return Analyses.OperatingPoint(loaded);
    }

    // The base current that gives the collector current at a collector voltage. The sign is -1 for a PNP.
    // A bisection on a log scale from 1 nA to 10 mA.
    static (double Hfe, double Vbe) At(string file, string device, double collector, double volts, int sign = 1)
    {
        var (low, high) = (1e-9, 1e-2);
        OpResult op = null!;
        for (var i = 0; i < 50; i++)
        {
            var middle = Math.Sqrt(low * high);
            op = Solve(file, $"VC c 0 {sign * volts}\nIB 0 b {sign * middle}\n{device}");
            if (Math.Abs(op.SourceCurrents["VC"]) < collector) low = middle;
            else high = middle;
        }

        return (collector / low, Math.Abs(op.NodeVoltages["b"]));
    }

    // MPSA18/D Rev. 1, onsemi, VCE = 5 V, typical: hFE 580, 850, 1100 and 1150; VBE(on) 0.6 V at 1 mA.
    [Theory]
    [InlineData(10e-6, 580)]
    [InlineData(100e-6, 850)]
    [InlineData(1e-3, 1100)]
    [InlineData(10e-3, 1150)]
    public void TheMpsa18HasTheTypicalGainOfItsSheet(double collector, double hfe) =>
        Assert.Equal(hfe, At("bjts-lownoise.lib", "Q1 c b 0 QMPSA18", collector, 5).Hfe, hfe * 0.05);

    // BC550C/D Rev. 2, onsemi, VCE = 5 V, typical, C grade: hFE 270 at 10 uA and 500 at 2 mA.
    [Theory]
    [InlineData(10e-6, 270)]
    [InlineData(2e-3, 500)]
    public void TheBc549CHasTheTypicalGainOfItsSheet(double collector, double hfe) =>
        Assert.Equal(hfe, At("bjts-lownoise.lib", "Q1 c b 0 QBC549C", collector, 5).Hfe, hfe * 0.03);

    // MPSA18/D: VBE(on) 0.6 V typical at 1 mA. BC550/D Rev. 6: VBE(on) 0.66 V typical at 2 mA, 0.72 V max at 10 mA.
    [Fact]
    public void TheLowNoiseTransistorsHaveTheTypicalBaseVoltage()
    {
        Assert.Equal(0.60, At("bjts-lownoise.lib", "Q1 c b 0 QMPSA18", 1e-3, 5).Vbe, 0.005);
        Assert.Equal(0.66, At("bjts-lownoise.lib", "Q1 c b 0 QBC549C", 2e-3, 5).Vbe, 0.005);
        Assert.InRange(At("bjts-lownoise.lib", "Q1 c b 0 QBC549C", 10e-3, 5).Vbe, 0.66, 0.72);
    }

    // 2N3906/D Rev. 0, onsemi: hFE 80 min at 1 mA and 100 to 300 at 10 mA, VCE = 1 V;
    // VBE(sat) 0.65 to 0.85 V and VCE(sat) 0.25 V max at IC = 10 mA, IB = 1 mA; hoe 3 to 60 umho at 1 mA, 10 V.
    [Fact]
    public void The2N3906IsInsideItsSheet()
    {
        Assert.InRange(At("bjts-pnp.lib", "Q1 c b 0 Q2N3906", 1e-3, 1, -1).Hfe, 80, 300);
        Assert.InRange(At("bjts-pnp.lib", "Q1 c b 0 Q2N3906", 10e-3, 1, -1).Hfe, 100, 300);

        var sat = Solve("bjts-pnp.lib", $"IC c 0 10m\nIB b 0 1m\nQ1 c b 0 Q2N3906").NodeVoltages;
        Assert.InRange(-sat["b"], 0.65, 0.85);
        Assert.InRange(-sat["c"], 0, 0.25);

        double Collector(double volts) => Solve("bjts-pnp.lib", $"VC c 0 {-volts}\nVB b 0 -0.655\nQ1 c b 0 Q2N3906").SourceCurrents["VC"];
        Assert.InRange((Collector(10.5) - Collector(9.5)) / Collector(10) * 1e-3, 3e-6, 60e-6);
    }

    // 2N404 sheet: hFE 86 typical; ICBO 5 uA max at VCB = 12 V; VBE 0.35 V max and VCE(sat) 0.15 V max at IC = 12 mA,
    // IB = 0.4 mA. The 0.20 V at 1 mA is the target of the model. No sheet gives it.
    [Fact]
    public void The2N404IsAGermaniumTransistorWithLeakage()
    {
        var emitterOpen = Solve("bjts-ge.lib", $"VC c 0 -12\nVB b 0 0\nQ1 c b e Q2N404\nRE e 0 1e12");
        Assert.InRange(Math.Abs(emitterOpen.SourceCurrents["VC"]), 1e-6, 5e-6);

        // NOTE: with the base open, the transistor multiplies its own leakage.
        var baseOpen = Solve("bjts-ge.lib", $"VC c 0 -12\nQ1 c b 0 Q2N404\nRB b 0 1e9");
        Assert.InRange(Math.Abs(baseOpen.SourceCurrents["VC"]), 100e-6, 5e-6 * 87);

        Assert.Equal(0.20, At("bjts-ge.lib", "Q1 c b 0 Q2N404", 1e-3, 5, -1).Vbe, 0.01);
        var sat = Solve("bjts-ge.lib", $"IC c 0 12m\nIB b 0 0.4m\nQ1 c b 0 Q2N404").NodeVoltages;
        Assert.InRange(-sat["b"], 0.2, 0.35);
        Assert.InRange(-sat["c"], 0, 0.15);
    }

    // MPSA13 sheet, Rev. B: hFE 5000 min at 10 mA and 10000 min at 100 mA, VBE(on) 2.0 V max at 100 mA, all at VCE = 5 V;
    // VCE(sat) 1.5 V max at IC = 100 mA, IB = 0.1 mA. A Darlington has two base-emitter junctions, and it can not
    // saturate below one of them.
    [Fact]
    public void TheMpsa13IsADarlington()
    {
        var (hfe10, vbe10) = At("darlington-mpsa13.cir", "X1 c b 0 MPSA13", 10e-3, 5);
        var (hfe100, vbe100) = At("darlington-mpsa13.cir", "X1 c b 0 MPSA13", 100e-3, 5);
        Assert.InRange(hfe10, 5000, 50000);
        Assert.InRange(hfe100, 10000, 50000);
        Assert.InRange(vbe10, 1.1, vbe100);
        Assert.InRange(vbe100, 1.2, 2.0);

        var sat = Solve("darlington-mpsa13.cir", $"IC 0 c 100m\nIB 0 b 0.1m\nX1 c b 0 MPSA13").NodeVoltages["c"];
        Assert.InRange(sat, 0.6, 1.5);
    }

    [Theory]
    [InlineData("MPSA18", "npn", "QMPSA18", "bjts-lownoise.lib")]
    [InlineData("BC549C", "npn", "QBC549C", "bjts-lownoise.lib")]
    [InlineData("2N3906", "pnp", "Q2N3906", "bjts-pnp.lib")]
    [InlineData("2N404", "pnp", "Q2N404", "bjts-ge.lib")]
    [InlineData("MPSA13", "npn", "MPSA13", "darlington-mpsa13.cir")]
    public void ThePartRowNamesAModelInAFileWithAProvenanceHeader(string id, string kind, string model, string file)
    {
        var row = PartsApi.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml")).Get(id);

        Assert.NotNull(row);
        Assert.Equal(kind, row.Kind);
        Assert.Equal(model, row.Model);
        Assert.Contains(file, row.Provenance);
        var text = Lib(file);
        Assert.Matches($@"(?im)^\.(model|subckt)\s+{model}\b", text);
        Assert.StartsWith("* provenance:", text);
        Assert.Contains("https://", text);
    }
}
