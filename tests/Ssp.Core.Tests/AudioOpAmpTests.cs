using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using PartsApi = Ssp.Core.Parts.Parts;

namespace Ssp.Core.Tests;

/// <summary>The NE5532, the OPA2134, the LM741 and the LM13700 against their datasheets, at VS = +-15 V.</summary>
public class AudioOpAmpTests
{
    // Typical values. NE5532/D Rev. 2, onsemi: 100 V/mV, 10 MHz, 9 V/us, +-13 V at 600 ohm; SLOS075K, TI: 300 kohm.
    // SBOS058B, TI: 120 dB, 8 MHz, 20 V/us, V+ - 1.2 V at 10 kohm, 1e13 ohm, 10 ohm.
    // SNOSC25D, TI: 200 V/mV, 0.5 V/us, +-14 V at 10 kohm, 2 Mohm, rise time 0.3 us, so 0.35 / 0.3 us = 1.17 MHz.
    static readonly OpAmpModel Ne5532 = new(Gain: 100e3, Gbw: 10e6, SlewRate: 9e6, RailDrop: 2.0, OutputResistance: 10, InputResistance: 300e3);
    static readonly OpAmpModel Opa2134 = new(Gain: 1e6, Gbw: 8e6, SlewRate: 20e6, RailDrop: 1.2, OutputResistance: 10, InputResistance: 1e13);
    static readonly OpAmpModel Lm741 = new(Gain: 200e3, Gbw: 1.17e6, SlewRate: 0.5e6, RailDrop: 1.0, OutputResistance: 75, InputResistance: 2e6);

    static OpAmpModel Set(string name) => name switch { "NE5532" => Ne5532, "OPA2134" => Opa2134, _ => Lm741 };

    static string Model(string name) =>
        File.ReadAllText(Path.Combine(RepoPaths.Root, "models", $"{(name == "LM13700" ? "ota" : "opamp")}-{name.ToLowerInvariant()}.cir")).ReplaceLineEndings("\n");

    static LoadedCircuit Load(string name, FormattableString body)
    {
        var loaded = NetlistLoader.Load(Model(name) + "\n* ssp:input in\n* ssp:output out\nVcc vcc 0 15\nVee vee 0 -15\n"
            + body.ToString(CultureInfo.InvariantCulture) + "\n.END\n");
        Assert.Empty(loaded.Diagnostics);
        return loaded;
    }

    [Theory]
    [InlineData("NE5532")]
    [InlineData("OPA2134")]
    [InlineData("LM741")]
    public void TheFileHasTheTextOfTheMacroModel(string name)
    {
        Assert.StartsWith("* provenance:", Model(name));
        Assert.EndsWith(Set(name).ToSubcircuit(name) + "\n", Model(name));
    }

    // The largest output with the load of the sheet: 13 V at 600 ohm, 13.8 V at 10 kohm, 14 V at 10 kohm.
    [Theory]
    [InlineData("NE5532", 600, 13.0)]
    [InlineData("OPA2134", 10e3, 13.8)]
    [InlineData("LM741", 10e3, 14.0)]
    public void TheOutputStopsAtTheSheetSwing(string name, double load, double swing)
    {
        var op = Analyses.OperatingPoint(Load(name, $"V1 in 0 DC 20 AC 1\nX1 in out out vcc vee {name}\nRL out 0 {load}"));

        Assert.Equal(swing, op.NodeVoltages["out"], 0.05);
    }

    // A gain of 101 falls by 3 dB at GBW / 101.
    [Theory]
    [InlineData("NE5532", 10e6)]
    [InlineData("OPA2134", 8e6)]
    [InlineData("LM741", 1.17e6)]
    public void AGainOf101HasTheSheetBandwidth(string name, double gbw)
    {
        var circuit = Load(name, $"V1 in 0 DC 0 AC 1\nX1 in n out vcc vee {name}\nRF n out 100k\nRG n 0 1k\nRL out 0 10k");

        var corner = gbw / 101;
        var ac = Analyses.FrequencyResponse(circuit, new DecadeSweep(corner / 1000, corner * 10, 200));

        var db = ac.MagnitudeDb["out"];
        Assert.Equal(20 * Math.Log10(101), db[0], 0.1);
        var measured = ac.Frequencies[db.ToList().FindIndex(d => d < db[0] - 3.0103)];
        Assert.InRange(measured, 0.95 * corner, 1.05 * corner);
    }

    static double OtaOutput(double bias, double input, double load)
    {
        var op = Analyses.OperatingPoint(Load("LM13700", $"IB 0 ib {bias}\nV1 in 0 {input}\nX1 in 0 out ib vcc vee LM13700\nRL out 0 {load}"));
        return op.NodeVoltages["out"];
    }

    // SNOSBW2F, TI, LM13700, typical: gm 9600 umho at IABC = 500 uA (6700 to 13000); peak output current 5 uA at 5 uA
    // and 500 uA at 500 uA; peak output voltage +14.2 V and -14.4 V.
    [Fact]
    public void TheLm13700HasTheTypicalValuesOfItsSheet()
    {
        Assert.Equal(9600e-6, OtaOutput(500e-6, 1e-3, 100) / 100 / 1e-3, 200e-6);
        Assert.Equal(500e-6, OtaOutput(500e-6, 1, 100) / 100, 5e-6);
        Assert.Equal(5e-6, OtaOutput(5e-6, 1, 1e3) / 1e3, 0.05e-6);
        Assert.Equal(14.2, OtaOutput(500e-6, 1, 1e6), 0.05);
        Assert.Equal(-14.4, OtaOutput(500e-6, -1, 1e6), 0.05);
    }

    // The bias current sets the gain: that is what a voltage-controlled filter or a compressor uses.
    [Theory]
    [InlineData(5e-6)]
    [InlineData(50e-6)]
    public void TheGainOfTheLm13700FollowsTheBiasCurrent(double bias) =>
        Assert.Equal(bias / 500e-6, OtaOutput(bias, 1e-3, 100) / OtaOutput(500e-6, 1e-3, 100), bias / 500e-6 * 0.01);

    // One 9 V battery: the inputs and the load are at the half supply, and 15 kohm sets IABC to (9 V - 1.4 V) / 15 kohm.
    [Fact]
    public void TheLm13700SolvesOnOneBattery()
    {
        var loaded = NetlistLoader.Load(Model("LM13700") + "\nVcc vcc 0 9\nVB vb 0 4.5\nRB vcc ib 15k\nX1 vb vb out ib vcc 0 LM13700\nRL out vb 10k\n.END\n");
        var op = Analyses.OperatingPoint(loaded);

        Assert.Equal(4.5, op.NodeVoltages["out"], 0.01);
        Assert.Equal(1.4, op.NodeVoltages["ib"], 0.05);
    }

    [Theory]
    [InlineData("NE5532")]
    [InlineData("OPA2134")]
    [InlineData("LM741")]
    [InlineData("JRC4558")]
    [InlineData("LM308")]
    public void ThePartRowNamesItsModel(string id)
    {
        var row = PartsApi.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml")).Get(id);

        Assert.NotNull(row);
        Assert.Equal("opamp", row.Kind);
        Assert.Equal(id, row.Model);
        Assert.Contains($"opamp-{id.ToLowerInvariant()}.cir", row.Provenance);
        Assert.Contains($".subckt {id} inp inn out vcc vee", Model(id));
    }
}
