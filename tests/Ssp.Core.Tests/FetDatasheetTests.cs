using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using PartsApi = Ssp.Core.Parts.Parts;

namespace Ssp.Core.Tests;

/// <summary>The J201, the 2N5457 and the BS170 against their datasheets. Voltage sources hold the gate and the drain.</summary>
public class FetDatasheetTests
{
    static string Lib(string file) => File.ReadAllText(Path.Combine(RepoPaths.Root, "models", file));

    static double Drain(string file, string device, double gate, double drain)
    {
        var body = string.Create(CultureInfo.InvariantCulture, $"VD d 0 {drain}\nVG g 0 {gate}\n{device}\n.END\n");
        var loaded = NetlistLoader.Load(Lib(file) + "\n" + body);
        Assert.Empty(loaded.Diagnostics);
        return -Analyses.OperatingPoint(loaded).SourceCurrents["VD"];
    }

    static double Transconductance(string file, string device, double gate, double drain) =>
        (Drain(file, device, gate + 0.005, drain) - Drain(file, device, gate - 0.005, drain)) / 0.01;

    const string Jfets = "jfets-small.lib";

    // Vishay 70233 Rev. G, J201: IDSS 0.2 to 1.0 mA at VDS = 15 V; VGS(off) -0.3 to -1.5 V at ID = 10 nA; gfs 0.5 mS min.
    [Fact]
    public void TheJ201IsAtTheMiddleOfItsSheet()
    {
        Assert.Equal(0.6e-3, Drain(Jfets, "J1 d g 0 J201", 0, 15), 0.01e-3);
        Assert.True(Drain(Jfets, "J1 d g 0 J201", -0.3, 15) > 10e-9);
        Assert.True(Drain(Jfets, "J1 d g 0 J201", -1.5, 15) < 10e-9);
        Assert.InRange(Transconductance(Jfets, "J1 d g 0 J201", -0.005, 15), 0.5e-3, 2e-3);
    }

    // 2N5457/D Rev. 4, onsemi, 2N5457 at VDS = 15 V: IDSS 3.0 mA typical; VGS(off) -0.5 to -6.0 V at ID = 10 nA;
    // forward transfer admittance 3000 umho typical; output admittance 10 umho typical, 50 umho max.
    [Fact]
    public void The2N5457HasTheTypicalValuesOfItsSheet()
    {
        Assert.Equal(3.0e-3, Drain(Jfets, "J1 d g 0 J2N5457", 0, 15), 0.05e-3);
        Assert.True(Drain(Jfets, "J1 d g 0 J2N5457", -0.5, 15) > 10e-9);
        Assert.True(Drain(Jfets, "J1 d g 0 J2N5457", -6, 15) < 10e-9);
        Assert.Equal(3.0e-3, Transconductance(Jfets, "J1 d g 0 J2N5457", -0.005, 15), 0.1e-3);
        Assert.Equal(10e-6, Drain(Jfets, "J1 d g 0 J2N5457", 0, 15.5) - Drain(Jfets, "J1 d g 0 J2N5457", 0, 14.5), 1e-6);
    }

    const string Mosfet = "mosfet-bs170.lib";

    // BS170/D Rev. 5, onsemi: VGS(th) 2.0 V typical at VDS = VGS, ID = 1 mA; gfs 200 mS typical at VDS = 10 V, ID = 250 mA;
    // rDS(on) 1.8 ohm typical and 5 ohm max at VGS = 10 V, ID = 200 mA.
    [Fact]
    public void TheBs170HasTheTypicalValuesOfItsSheet()
    {
        Assert.Equal(1e-3, Drain(Mosfet, "M1 d g 0 0 MBS170", 2.0, 2.0), 0.02e-3);

        const double gate = 4.342; // The gate voltage for 250 mA: VTO + sqrt(2 * 0.25 / KP).
        Assert.Equal(0.25, Drain(Mosfet, "M1 d g 0 0 MBS170", gate, 10), 0.003);
        Assert.Equal(0.2, Transconductance(Mosfet, "M1 d g 0 0 MBS170", gate, 10), 0.005);

        var on = 0.3 / Drain(Mosfet, "M1 d g 0 0 MBS170", 10, 0.3);
        Assert.InRange(on, 1.3, 2.3);
    }

    [Theory]
    [InlineData("J201", "njf", "J201", Jfets)]
    [InlineData("2N5457", "njf", "J2N5457", Jfets)]
    [InlineData("BS170", "nmos", "MBS170", Mosfet)]
    public void ThePartRowNamesAModelInAFileWithAProvenanceHeader(string id, string kind, string model, string file)
    {
        var row = PartsApi.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml")).Get(id);

        Assert.NotNull(row);
        Assert.Equal(kind, row.Kind);
        Assert.Equal(model, row.Model);
        Assert.Contains(file, row.Provenance);
        var text = Lib(file);
        Assert.Matches($@"(?im)^\.model\s+{model}\s", text);
        Assert.StartsWith("* provenance:", text);
        Assert.Contains("https://", text);
    }
}
