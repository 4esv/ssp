using System.Text;
using SpiceSharp.Simulations.Biasing;
using SpiceSharp.Simulations.Variables;
using SpiceSharp.Validation;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Floating = SpiceSharp.Validation.FloatingNodeRule;

namespace Ssp.Core.Tests;

// NOTE: temporary. It prints what the engine rule says about each circuit.
public class TriodeProbeTests
{
    static string Rule(LoadedCircuit circuit)
    {
        var rules = new Rules(new VariableFactory(), StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entity in circuit.Circuit)
        {
            order.Add(entity.Name + ":" + entity.GetType().Name);
            (entity as IRuleSubject)?.Apply(rules);
        }
        var text = new StringBuilder();
        foreach (var rule in rules.GetRules<Floating>())
        {
            text.Append(" COUNT " + rule.ViolationCount);
            foreach (var v in rule.Violations)
                text.Append(" [" + string.Join(", ", v.GetType().GetProperties().Select(p => p.Name + "=" + p.GetValue(v) switch { SpiceSharp.Entities.IEntity e => e.Name, SpiceSharp.Simulations.IVariable n => n.Name, var o => o?.ToString() })) + "]");
        }
        return text + " ORDER " + string.Join(" ", order);
    }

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

        foreach (var (name, body) in new[]
        {
            ("div y/z", "V1 a 0 DC 2 AC 1\nV2 g 0 DC 3\nB1 0 b I={V(g)/V(a)}\nR1 b 0 1"),
            ("div y*(1/z)", "V1 a 0 DC 2 AC 1\nV2 g 0 DC 3\nB1 0 b I={V(g)*(1/V(a))}\nR1 b 0 1"),
        })
            Try(name + " ac dB, 0.75 is -2.4988", () => Analyses.FrequencyResponse(NetlistLoader.Load("* probe\n" + body + "\n.END\n"), new DecadeSweep(1000, 10_000, 1)).MagnitudeDb["b"][0].ToString("G6"));

        foreach (var (name, body) in new[]
        {
            ("R only", "R9 p k 1k\nV1 s 0 1\nR1 s p 1k\nR2 k 0 1k"),
            ("I first", "I1 p k 1m\nV1 s 0 1\nR1 s p 1k\nR2 k 0 1k"),
            ("B first", "B1 p k I={0.001*V(p,k)}\nV1 s 0 1\nR1 s p 1k\nR2 k 0 1k"),
            ("B last", "V1 s 0 1\nR1 s p 1k\nR2 k 0 1k\nB1 p k I={0.001*V(p,k)}"),
            ("B and C first", "B1 p k I={0.001*V(p,k)}\nC1 p k 1p\nV1 s 0 1\nR1 s p 1k\nR2 k 0 1k"),
            ("C first", "C1 p k 1p\nV1 s 0 1\nR1 s p 1k\nR2 k 0 1k"),
            ("C last", "V1 s 0 1\nR1 s p 1k\nR2 k 0 1k\nC1 p k 1p"),
            ("C twice first", "C1 p k 1p\nC2 g k 1p\nV1 s 0 1\nV2 g 0 1\nR1 s p 1k\nR2 k 0 1k"),
        })
            Try(name, () => Rule(NetlistLoader.Load("* probe\n" + body + "\n.END\n")));

        var model = File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "triode-12ax7.cir")).ReplaceLineEndings("\n");
        const string Parts = "V1 s 0 DC 300\nV2 g 0 DC 0 AC 1\nR1 s p 100k\nR2 k 0 900\nR3 o 0 240k\nC1 k 0 100u\nC2 p o 1u\n";
        Try("stage X first", () => Rule(NetlistLoader.Load("* probe\n" + model + "\nX1 p g k T12AX7\n" + Parts + ".END\n")));
        Try("stage X last", () => Rule(NetlistLoader.Load("* probe\n" + model + "\n" + Parts + "X1 p g k T12AX7\n.END\n")));

        foreach (var supply in new[] { 9, 90, 180, 300, 400 })
        foreach (var plate in new[] { "47k", "100k", "240k", "510k" })
        foreach (var cathode in new[] { "0.001", "900", "1800", "5k" })
        {
            var netlist = "* probe\n" + model + "\nX1 p g k T12AX7\n" + Parts.Replace("DC 300", "DC " + supply).Replace("p 100k", "p " + plate).Replace("0 900", "0 " + cathode) + ".END\n";
            Try($"{supply} {plate} {cathode}", () => Analyses.OperatingPoint(NetlistLoader.Load(netlist)).NodeVoltages["p"].ToString("G6"));
        }

        Assert.Fail(text.ToString());
    }
}
