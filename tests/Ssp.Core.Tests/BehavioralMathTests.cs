using System.Globalization;
using SpiceSharp;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// The small-signal gain of a behavioral source is the slope of its operating point, for each operator and function that a netlist can use.
/// The two values come from different code: the frequency response uses the derivative of the expression, and the slope uses only its value.
/// </summary>
public class BehavioralMathTests
{
    const double Step = 1e-5;

    static LoadedCircuit Source(string line, double a, double b, string driven)
    {
        string Volts(string node, double value) =>
            string.Create(CultureInfo.InvariantCulture, $"V{node} {node} 0 DC {value:R}{(node == driven ? " AC 1" : "")}");
        var loaded = NetlistLoader.Load($"* behavioral source\n{Volts("a", a)}\n{Volts("b", b)}\n{line}\nR1 out 0 1k\n.END\n");
        Assert.Empty(loaded.Diagnostics);
        return loaded;
    }

    static double Out(LoadedCircuit circuit) => Analyses.OperatingPoint(circuit).NodeVoltages["out"];

    static double Gain(LoadedCircuit circuit)
    {
        var result = Analyses.FrequencyResponse(circuit, new DecadeSweep(1000, 1001, 1));
        return Math.Pow(10, result.MagnitudeDb["out"][0] / 20) * Math.Cos(result.PhaseDegrees["out"][0] * Math.PI / 180);
    }

    // Each value is away from a corner, so the slope exists.
    static readonly (string Expression, double A, double B)[] Expressions =
    [
        ("V(a)+V(b)-2", 0.7, 0.4), ("-V(a)*V(b)", 0.7, 0.4), ("V(a)**2+V(b)^3", 0.7, 0.4), ("V(a)**V(b)", 0.7, 0.4),
        ("V(a)/V(b)", 0.7, 0.4), ("3/V(b)", 0.7, 0.4), ("V(a)/0.1", 0.7, 0.4), ("V(a)/(V(b)+1)*V(b)", 0.7, 0.4), ("exp(V(a)/V(b))", 0.7, 0.4),
        ("V(a)%V(b)", 0.7, 0.4), ("V(a)%V(b)", -1.7, 0.4),
        ("V(a)>V(b)?V(a)*2:V(b)*3", 0.7, 0.4), ("if(V(a)<V(b),V(a)*2,V(b)*3)", 0.7, 0.4),
        ("V(a)>V(b)?exp(V(a)*V(b))+sin(V(a))+cos(V(b))+tanh(V(a)-V(b))+log(2+V(a)*V(b))+sqrt(1+V(a)*V(a)):V(b)", 0.7, 0.4),
        ("abs(V(a))", 0.7, 0.4), ("abs(V(a)*V(b))", -0.7, 0.4), ("fabs(V(a))", -0.7, 0.4), ("sgn(V(a))*V(b)", -0.7, 0.4),
        ("pow(V(a),1.5)+pow(2,V(b))", 0.7, 0.4), ("pow(V(a),3)", -0.7, 0.4),
        ("pwr(V(a),1.5)", 0.7, 0.4), ("pwr(V(a),V(b))", -0.7, 0.4), ("pwrs(V(a),1.5)", 0.7, 0.4), ("pwrs(V(a),V(b))", -0.7, 0.4),
        ("sqrt(V(a))+square(V(b))", 0.7, 0.4), ("hypot(V(a),V(b))", 0.7, 0.4),
        ("min(V(a),max(V(b),0.1))", 0.7, 0.4), ("max(V(a),min(V(b),0.1))", 0.7, 0.4),
        ("exp(V(a))+log(V(b))", 0.7, 0.4), ("ln(V(a))+log10(V(b))", 0.7, 0.4),
        ("sin(V(a))+cos(V(b))+tan(V(a))", 0.7, 0.4), ("asin(V(a))+acos(V(b))+atan(V(a))+atan2(V(a),V(b))", 0.7, 0.4),
        ("sinh(V(a))+cosh(V(b))+tanh(V(a))+atanh(V(b))", 0.7, 0.4),
        ("limit(V(a),0,1)", 0.7, 0.4), ("limit(V(a),0,V(b))", 0.7, 0.4), ("uplim(V(a),1,0.1)", 1.5, 0.4), ("dnlim(V(a),0,0.1)", -0.5, 0.4),
        ("u(V(a))*V(b)+uramp(V(a))", 0.7, 0.4), ("floor(V(a))*V(b)+ceil(V(a))+round(V(a))", 1.7, 0.4),
        ("table(V(a),0,0,1,2,2,3)", 1.5, 0.4),
        ("asinh(V(a))*V(b)", -0.7, 0.4), ("acosh(V(a))*V(b)", 1.7, 0.4), ("acosh(V(a))+V(b)", 0.7, 0.4),
        ("cbrt(V(a)*V(b))", 0.7, 0.4), ("cbrt(V(a))", -0.7, 0.4),
        ("buf(V(a))*V(b)+inv(V(b))*V(a)", 0.7, 0.4), ("int(V(a))*V(b)", -1.7, 0.4), ("asinh(cbrt(V(a))/V(b))", 0.7, 0.4),
    ];

    [Fact]
    public void TheGainIsTheSlopeOfTheOperatingPointForEachOperatorAndFunction()
    {
        var wrong = new List<string>();
        foreach (var (expression, a, b) in Expressions)
        {
            foreach (var driven in new[] { "a", "b" }.Where(n => expression.Contains($"V({n})", StringComparison.Ordinal)))
            {
                var line = $"B1 out 0 V={{{expression}}}";
                double At(double d) => driven == "a" ? Out(Source(line, a + d, b, driven)) : Out(Source(line, a, b + d, driven));
                try
                {
                    var slope = (At(Step) - At(-Step)) / (2 * Step);
                    var gain = Gain(Source(line, a, b, driven));
                    if (!(Math.Abs(gain - slope) <= 1e-4 * (1 + Math.Abs(slope))))
                    {
                        wrong.Add($"{expression} to V({driven}): gain {gain:G5}, slope {slope:G5}");
                    }
                }
                catch (Exception ex) when (ex is InvalidProgramException or NotSupportedException or SpiceSharpException)
                {
                    wrong.Add($"{expression} to V({driven}): {ex.GetType().Name}, {ex.Message}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // The values are from the definitions in the LTspice manual. acosh is the real part, thus 0 below 1. A number of exactly 0.5 is false.
    [Theory]
    [InlineData("asinh(V(a))", -0.7, -0.652666566082356)]
    [InlineData("acosh(V(a))", 1.7, 1.12323098258874)]
    [InlineData("acosh(V(a))", 0.5, 0)]
    [InlineData("cbrt(V(a))", -8, -2)]
    [InlineData("CBRT(V(a))", 0, 0)]
    [InlineData("buf(V(a))+10*inv(V(a))", 0.6, 1)]
    [InlineData("buf(V(a))+10*inv(V(a))", 0.5, 10)]
    [InlineData("int(V(a))", 1.7, 1)]
    [InlineData("int(V(a))", -1.7, -1)]
    [InlineData("V(a)*cbrt(8)+asinh(0)", 1, 2)]
    public void AFunctionFromOtherSpiceToolsHasItsValue(string expression, double a, double expected) =>
        Assert.Equal(expected, Out(Source($"B1 out 0 V={{{expression}}}", a, 0.4, "a")), 1e-6);

    // A tube stage written with V()/V(), pwr and sgn, the usual form of a triode equation. The numbers are round and not from a datasheet.
    // V(p) is in the numerator, and the load resistor closes the loop around the derivative.
    [Fact]
    public void ATriodeStageHasTheGainOfItsOperatingPoint()
    {
        const string triode = """
            Rk k 0 1.5k
            Ck k 0 100u
            Rp vcc p 100k
            Vcc vcc 0 DC 250
            Bp p k I={(pwr(V(p,k)/600*log(1+exp(600*(0.01+V(a,k)/sqrt(300+V(p,k)*V(p,k))))),1.4)/1000)*(1+sgn(V(p,k)))}
            Bs out 0 V={V(p)/V(b)}
            """;
        var bias = Analyses.OperatingPoint(Source(triode, 0, 2, "a")).NodeVoltages;

        // With the cathode at its bias voltage, the slope to the grid is the gain with the cathode bypassed.
        var held = string.Create(CultureInfo.InvariantCulture, $"{triode}\nVk k 0 DC {bias["k"]:R}");
        var slope = (Out(Source(held, Step, 2, "a")) - Out(Source(held, -Step, 2, "a"))) / (2 * Step);
        var gain = Gain(Source(held, 0, 2, "a"));

        Assert.InRange(bias["p"], 100, 240);
        Assert.InRange(gain / slope, 0.999, 1.001);
    }
}
