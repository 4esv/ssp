using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// A JFET in a common-source stage with 1 kohm to 9 V and -1 V on the gate: Id = Beta (Vgs - Vto)² = 1.25 mA and gm = 2.5 mS.
/// The P-channel stage is the mirror image. The engine has no noise and no power for a JFET, and opens the channel for RD or RS (#521).
/// </summary>
public class JfetTests
{
    const double FourKT = 4 * 1.380649e-23 * 300.15;
    const double Rd = 1e3, Id = 1.25e-3, Gm = 2.5e-3;

    static LoadedCircuit Stage(string type, string model = "", string part = "J1 d in 0 JX")
    {
        var sign = type == "NJF" ? "" : "-";
        var gate = type == "NJF" ? "-" : "";
        var loaded = NetlistLoader.Load($"""
            * JFET stage
            * ssp:input in
            * ssp:output d
            V1 in 0 DC {gate}1 AC 1
            VDD vdd 0 {sign}9
            {part}
            RD vdd d 1k
            .model JX {type}(Beta=1.25m Vto=-2 {model})
            .END
            """);
        Assert.True(loaded.Diagnostics.Count == 0, string.Join("\n", loaded.Diagnostics.Select(d => d.Message)));
        return loaded;
    }

    static double Noise(LoadedCircuit circuit, double hz) => Analyses.Noise(circuit, new DecadeSweep(hz, 10 * hz, 1)).Density[0];

    static void Near(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance * Math.Abs(expected), $"Expected {expected:G6}, got {actual:G6}.");

    [Theory]
    [InlineData("NJF", "RD=100 RS=47", "J1 d1 in s1 JX\nR1 d d1 100\nR2 s1 0 47")]
    [InlineData("PJF", "RD=100 RS=47", "J1 d1 in s1 JX\nR1 d d1 100\nR2 s1 0 47")]
    [InlineData("NJF", "RS=47", "J1 d in s1 JX\nR2 s1 0 47")]
    [InlineData("NJF", "RD=100", "J1 d1 in 0 JX\nR1 d d1 100")]
    public void SeriesResistanceInTheModelIsTheSameAsAResistorInTheNetlist(string type, string model, string parts)
    {
        var inModel = Stage(type, model);
        var inNetlist = Stage(type, "", parts);
        var sweep = new DecadeSweep(1_000, 10_000, 1);
        var (a, b) = (Analyses.OperatingPoint(inModel), Analyses.OperatingPoint(inNetlist));

        Assert.InRange(Math.Abs(a.NodeVoltages["d"]), 7, 8.5);
        Near(b.NodeVoltages["d"], a.NodeVoltages["d"], 1e-6);
        Near(new[] { "J1", "R1", "R2" }.Sum(n => b.DevicePowers.GetValueOrDefault(n)), a.DevicePowers["J1"], 1e-5);
        Near(Analyses.FrequencyResponse(inNetlist, sweep).MagnitudeDb["d"][0], Analyses.FrequencyResponse(inModel, sweep).MagnitudeDb["d"][0], 1e-6);
        Near(Noise(inNetlist, 1_000), Noise(inModel, 1_000), 1e-6);
    }

    [Theory]
    [InlineData("NJF")]
    [InlineData("PJF")]
    public void TheChannelGivesTwoThirdsOfTheThermalNoiseOfGm(string type)
    {
        var circuit = Stage(type);
        var parts = circuit.Circuit.Select(e => e.Name).ToList();

        Near(Rd * Math.Sqrt((FourKT / Rd) + (FourKT * 2 / 3 * Gm)), Noise(circuit, 1_000), 1e-3);
        Assert.Equal(parts, circuit.Circuit.Select(e => e.Name).ToList());
    }

    [Fact]
    public void FlickerNoiseIsKfTimesIdToTheAfOverF()
    {
        var circuit = Stage("NJF", "KF=1e-14 AF=1.2");
        double Expected(double hz) => Rd * Math.Sqrt((FourKT / Rd) + (FourKT * 2 / 3 * Gm) + (1e-14 * Math.Pow(Id, 1.2) / hz));

        Near(Expected(10), Noise(circuit, 10), 1e-3);
        Near(Expected(10_000), Noise(circuit, 10_000), 1e-3);
    }

    [Theory]
    [InlineData("NJF", "", 9.6875e-3)]
    [InlineData("PJF", "", 9.6875e-3)]
    [InlineData("NJF", "RD=100 RS=47", null)]
    public void ThePowerIsWhatTheOtherPartsDeliver(string type, string model, double? watts)
    {
        var op = Analyses.OperatingPoint(Stage(type, model));
        var delivered = -(op.NodeVoltages["vdd"] * op.SourceCurrents["VDD"]) - (op.NodeVoltages["in"] * op.SourceCurrents["V1"]);

        Near(delivered - op.DevicePowers["RD"], op.DevicePowers["J1"], 1e-6);
        if (watts is { } w)
        {
            Near(w, op.DevicePowers["J1"], 1e-5);
        }
    }

    [Fact]
    public void AreaAndCountScaleTheNoiseAndThePower()
    {
        var two = Stage("NJF", "RS=47", "J1 d in 0 JX\nJ2 d in 0 JX");
        var area = Stage("NJF", "RS=47");
        ((SpiceSharp.Components.JFET)area.Circuit["J1"]).Parameters.Area = 2;

        Near(Noise(two, 1_000), Noise(area, 1_000), 1e-6);
        var pair = Analyses.OperatingPoint(two).DevicePowers;
        Near(pair["J1"] + pair["J2"], Analyses.OperatingPoint(area).DevicePowers["J1"], 1e-6);
    }
}
