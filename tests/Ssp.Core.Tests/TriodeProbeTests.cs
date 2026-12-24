using System.Text;
using Ssp.Core.Analysis;
using Ssp.Core.Diagnostics;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

// NOTE: temporary. It prints what the engine does with each function of the model and with each leak resistor.
public class TriodeProbeTests
{
    [Fact]
    public void Report()
    {
        var text = new StringBuilder("\n");
        void Try(string name, Func<string> run)
        {
            string result;
            try { result = run(); }
            catch (Exception e) { result = e.GetType().Name + ": " + e.Message; }
            text.AppendLine("PROBE " + name + " = " + result);
        }

        foreach (var f in new[] { "abs(V(a))", "log(V(a))", "exp(V(a))", "sqrt(V(a))", "pow(V(a),1.2)", "V(a)^1.2", "max(V(a),0)", "log(1+exp(-V(a)))", "exp(-sqrt(V(a)*V(a)))", "exp(1.2*log(V(a)))" })
        {
            var netlist = $"* probe\nV1 a 0 DC 0.7 AC 1\nB1 0 b I={{{f}}}\nR1 b 0 1\n.END\n";
            Try(f + " op", () => Analyses.OperatingPoint(NetlistLoader.Load(netlist)).NodeVoltages["b"].ToString("G6"));
            Try(f + " ac dB", () => Analyses.FrequencyResponse(NetlistLoader.Load(netlist), new DecadeSweep(1000, 10_000, 1)).MagnitudeDb["b"][0].ToString("G6"));
        }

        var model = File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "triode-12ax7.cir")).ReplaceLineEndings("\n");
        const string Stage = "X1 p g k T12AX7\nV1 s 0 DC 300\nV2 g 0 DC 0 AC 1\nR1 s p 100k\nR2 k 0 900\nR3 o 0 240k\nC1 k 0 100u\nC2 p o 1u\n.END\n";
        var variants = new Dictionary<string, string>
        {
            ["both leaks"] = model,
            ["no Rgk"] = model.Replace("Rgk g k 1E+09\n", ""),
            ["no Rak"] = model.Replace("Rak a k 1E+09\n", ""),
            ["no leaks"] = model.Replace("Rgk g k 1E+09\n", "").Replace("Rak a k 1E+09\n", ""),
            ["no capacitors"] = model.Replace("Cga g a 1.7p\nCgk g k 1.6p\nCak a k 0.46p\n", ""),
        };
        foreach (var (name, m) in variants)
        {
            var netlist = "* probe\n" + m + "\n" + Stage;
            Try(name + " floating", () => string.Join(" ", new FloatingNodeRule().Check(NetlistLoader.Load(netlist)).Select(d => d.Message)));
            Try(name + " op", () => Analyses.OperatingPoint(NetlistLoader.Load(netlist)).NodeVoltages["p"].ToString("G6"));
            Try(name + " ac dB", () => Analyses.FrequencyResponse(NetlistLoader.Load(netlist), new DecadeSweep(1000, 10_000, 1)).MagnitudeDb["o"][0].ToString("G6"));
        }

        foreach (var supply in new[] { 9, 90, 180, 300, 400 })
        foreach (var plate in new[] { "47k", "100k", "240k", "510k" })
        foreach (var cathode in new[] { "0.001", "900", "1800", "5k" })
        {
            var netlist = "* probe\n" + model + "\n" + Stage.Replace("DC 300", "DC " + supply).Replace("p 100k", "p " + plate).Replace("0 900", "0 " + cathode);
            Try($"{supply} {plate} {cathode}", () => Analyses.OperatingPoint(NetlistLoader.Load(netlist)).NodeVoltages["p"].ToString("G6"));
        }

        Assert.Fail(text.ToString());
    }
}
