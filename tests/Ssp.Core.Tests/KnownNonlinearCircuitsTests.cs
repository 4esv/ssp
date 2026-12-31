using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// Compares <see cref="Analyses.Render"/> with solutions that do not use the engine. The diode circuits have one unknown,
/// so the test solves them with its own Newton iteration. The other circuits use numbers from a separate nodal solver,
/// with trapezoidal steps of 1 / (44100 * 64) s. The same numbers came from half as many steps.
/// </summary>
public class KnownNonlinearCircuitsTests
{
    const int Fs = 44_100;

    // One period of the 441 Hz test tone is 100 samples, so a DFT over whole periods has no leakage.
    const int Period = 100;

    // The engine takes 27 C.
    const double Vt = 1.380649e-23 * 300.15 / 1.602176634e-19;

    const double Is = 4e-9;
    const double N = 1.8;

    const string Head = "* known circuit\n* ssp:input in\n* ssp:output out\nV1 in 0 0\n";
    const string Diode = ".model DX D(IS=4e-9 N=1.8)\n";

    const string FeedbackClipper = Head + Diode + """
        E1 out 0 in fb 1e5
        RF out fb 100k
        CF out fb 51p
        D1 out fb DX
        D2 fb out DX
        RG fb g 4.7k
        CG g 0 47n
        .END
        """;

    const string Boost = Head + """
        .model QX NPN(IS=1e-14 BF=300 VAF=100)
        VCC vcc 0 9
        C1 in b 1u
        R1 vcc b 100k
        R2 b 0 22k
        RC vcc c 4.7k
        RE e 0 820
        CE e 0 22u
        Q1 c b e QX
        C2 c out 1u
        RL out 0 100k
        .END
        """;

    const string FuzzPair = Head + """
        .model QX NPN(IS=1e-14 BF=200)
        VCC vcc 0 9
        C1 b1 in 2.2u
        Q1 c1 b1 0 QX
        R2 vcc c1 33k
        R3 e2 b1 100k
        Q2 c2 c1 e2 QX
        R4 vcc n1 470
        R5 n1 c2 8.2k
        C3 n1 out 10n
        RL out 0 500k
        RA e2 fw 10
        RB fw 0 990
        C4 fw 0 20u
        .END
        """;

    static string Triode()
    {
        var model = File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "triode-12ax7.cir"));
        return Head + model[model.IndexOf(".subckt", StringComparison.Ordinal)..] + """

            VCC vcc 0 300
            C1 in p 22n
            R1 p 0 1Meg
            R2 p g 68k
            X1 a g k T12AX7
            R3 vcc a 100k
            R4 k 0 1.5k
            C2 k 0 22u
            C3 a out 22n
            R5 out 0 1Meg
            .END
            """;
    }

    static double[] Sine(double level, int samples)
    {
        var x = new double[samples];
        for (var i = 0; i < samples; i++)
        {
            x[i] = level * Math.Sin(2 * Math.PI * i / Period);
        }

        return x;
    }

    static double[] Render(string netlist, double[] input) => Analyses.Render(NetlistLoader.Load(netlist), input, Fs, 1);

    // Renders the line through the input samples with more than one solver step for each sample.
    static double[] RenderSteps(string netlist, double[] input, int steps)
    {
        var line = new double[((input.Length - 1) * steps) + 1];
        for (var i = 0; i < line.Length; i++)
        {
            var k = Math.Min(i / steps, input.Length - 2);
            line[i] = input[k] + ((input[k + 1] - input[k]) * (i - (k * steps)) / steps);
        }

        var output = Analyses.Render(NetlistLoader.Load(netlist), line, Fs * steps, 1);
        return input.Select((_, i) => output[i * steps]).ToArray();
    }

    static double Rms(IEnumerable<double> x) => Math.Sqrt(x.Average(v => v * v));

    // Solves C * dv/dt = f(input, v) with trapezoidal steps of 1 / (Fs * steps) and a line between two input samples.
    // slope is df/dv. The circuit is at rest at time 0.
    static double[] Solve(double[] input, double c, int steps, Func<double, double, double> f, Func<double, double, double> slope)
    {
        var h = 1.0 / (Fs * (double)steps);
        var output = new double[input.Length];
        double v = 0, before = 0;
        for (var i = 1; i < input.Length; i++)
        {
            for (var k = 1; k <= steps; k++)
            {
                var u = input[i - 1] + ((input[i] - input[i - 1]) * k / steps);
                var old = v;
                for (var n = 0; ; n++)
                {
                    var delta = ((c * (v - old)) - (h / 2 * (f(u, v) + before))) / (c - (h / 2 * slope(u, v)));
                    v -= Math.Clamp(delta, -0.1, 0.1);
                    if (Math.Abs(delta) < 1e-12)
                    {
                        break;
                    }

                    Assert.True(n < 1000, "The solver of the test does not converge.");
                }

                before = f(u, v);
            }

            output[i] = v;
        }

        return output;
    }

    static double Current(double v) => Is * (Math.Exp(v / (N * Vt)) - 1);

    static double Conductance(double v) => Is / (N * Vt) * Math.Exp(v / (N * Vt));

    static void AssertClose(double[] expected, double[] actual, double rms, double max)
    {
        var error = expected.Zip(actual, (a, b) => b - a).ToArray();
        var relative = Rms(error) / Rms(expected);
        var largest = error.Max(Math.Abs) / expected.Max(Math.Abs);
        Assert.True(relative < rms, $"The RMS error is {relative:P3} of the RMS value. The limit is {rms:P3}.");
        Assert.True(largest < max, $"The largest error is {largest:P3} of the peak. The limit is {max:P3}.");
    }

    // The error of the trapezoidal step is largest on the edge where the diodes start to conduct.
    // Measured at 9 V: RMS 0.63 % and largest 11 % with one step for each sample, and RMS 0.02 % and largest 0.2 % with 8.
    [Theory]
    [InlineData(0.1, 1, 0.002, 0.02)]
    [InlineData(1, 1, 0.002, 0.04)]
    [InlineData(9, 1, 0.01, 0.15)]
    [InlineData(9, 8, 0.0005, 0.004)]
    public void DiodePairToGround(double level, int steps, double rms, double max)
    {
        const double R = 2200;
        var input = Sine(level, 1000);
        var expected = Solve(input, 10e-9, 32,
            (u, v) => ((u - v) / R) - Current(v) + Current(-v),
            (_, v) => (-1 / R) - Conductance(v) - Conductance(-v));

        var actual = RenderSteps(Head + Diode + "R1 in out 2.2k\nC1 out 0 10n\nD1 out 0 DX\nD2 0 out DX\n.END\n", input, steps);

        AssertClose(expected, actual, rms, max);
    }

    [Theory]
    [InlineData(0.3)]
    [InlineData(1)]
    [InlineData(5)]
    public void SeriesDiode(double level)
    {
        const double R = 10_000;
        var input = Sine(level, 1000);
        var expected = Solve(input, 22e-9, 32, (u, v) => Current(u - v) - (v / R), (u, v) => -Conductance(u - v) - (1 / R));

        var actual = Render(Head + Diode + "D1 in out DX\nR1 out 0 10k\nC1 out 0 22n\n.END\n", input);

        AssertClose(expected, actual, 0.005, 0.01);
    }

    // Each row has the highest value, the lowest value and the amplitudes of harmonics 1 to 5, in volts, over 5 periods.
    [Theory]
    [InlineData("feedback", 0.1, "0.43012 -0.43012 0.477520 0 0.090729 0 0.036779")]
    [InlineData("feedback", 1, "1.44523 -1.44523 1.399686 0 0.165948 0 0.091701")]
    [InlineData("boost", 0.05, "4.21370 -3.30109 4.091868 0.753467 0.392788 0.339272 0.181613")]
    [InlineData("boost", 1, "4.34257 -4.27832 2.310495 2.063890 1.680899 1.214019 0.734202")]
    [InlineData("fuzz", 0.05, "0.36949 -0.09790 0.160324 0.131098 0.089522 0.044504 0.004747")]
    [InlineData("fuzz", 0.5, "0.40056 -0.05139 0.085346 0.081437 0.074812 0.065974 0.055517")]
    [InlineData("triode", 1, "51.18145 -54.86991 53.644826 2.180144 0.551162 0.117654 0.058413")]
    [InlineData("triode", 8, "79.63924 -110.06030 95.145874 48.614894 4.217852 16.816959 14.052729")]
    public void PeaksAndHarmonicsMatchTheSeparateSolver(string circuit, double level, string reference)
    {
        var expected = reference.Split(' ').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        var netlist = circuit switch
        {
            "feedback" => FeedbackClipper,
            "boost" => Boost,
            "fuzz" => FuzzPair,
            _ => Triode(),
        };

        var tail = Render(netlist, Sine(level, 1300))[^(5 * Period)..];

        // The limit is 1 % of the fundamental, or -40 dB.
        var limit = 0.01 * expected[2];
        Assert.InRange(tail.Max(), expected[0] - (3 * limit), expected[0] + (3 * limit));
        Assert.InRange(tail.Min(), expected[1] - (3 * limit), expected[1] + (3 * limit));
        for (var h = 1; h <= 5; h++)
        {
            Assert.InRange(Harmonic(tail, h), expected[h + 1] - limit, expected[h + 1] + limit);
        }
    }

    static double Harmonic(double[] x, int h)
    {
        double re = 0, im = 0;
        for (var i = 0; i < x.Length; i++)
        {
            re += x[i] * Math.Cos(2 * Math.PI * h * i / Period);
            im += x[i] * Math.Sin(2 * Math.PI * h * i / Period);
        }

        return 2 * Math.Sqrt((re * re) + (im * im)) / x.Length;
    }

    // The supply charges the coupling capacitors before the first sample. A render of silence has no thump.
    [Theory]
    [InlineData(Boost)]
    [InlineData(FuzzPair)]
    public void SilenceInGivesSilenceOut(string netlist)
    {
        var output = Render(netlist, new double[Fs / 20]);

        Assert.True(output.Max(Math.Abs) < 1e-9, $"The largest output is {output.Max(Math.Abs)} V.");
    }

    // The trapezoidal step lowers the frequency of a resonance: tan(pi * f * h) = pi * f0 * h. It adds no damping.
    // The ring is at 1591.53 Hz, and the output is at 1584.76 Hz with one step for each sample.
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void AnLcRingHasTheFrequencyAndTheDecayOfTheTrapezoidalRule(int steps)
    {
        var input = Enumerable.Range(0, 4410).Select(i => i == 0 ? 0.0 : 1.0).ToArray();

        var ring = RenderSteps(Head + "R1 in a 10\nL1 a out 100m\nC1 out 0 100n\n.END\n", input, steps)
            .Skip(10).Select(v => v - 1).ToArray();

        // A damped sine obeys y[n] = p * y[n-1] + q * y[n-2], with p = 2 * r * cos(w) and q = -r^2.
        double aa = 0, ab = 0, bb = 0, ay = 0, by = 0;
        for (var i = 2; i < ring.Length; i++)
        {
            aa += ring[i - 1] * ring[i - 1];
            ab += ring[i - 1] * ring[i - 2];
            bb += ring[i - 2] * ring[i - 2];
            ay += ring[i - 1] * ring[i];
            by += ring[i - 2] * ring[i];
        }

        var det = (aa * bb) - (ab * ab);
        var p = ((ay * bb) - (by * ab)) / det;
        var q = ((by * aa) - (ay * ab)) / det;
        var r = Math.Sqrt(-q);
        var frequency = Math.Acos(p / (2 * r)) * Fs / (2 * Math.PI);
        var decay = -Math.Log(r) * Fs;

        double alpha = 10 / (2 * 0.1), w0 = Math.Sqrt((1 / (0.1 * 100e-9)) - (alpha * alpha));
        double rate = 2.0 * Fs * steps;
        Assert.Equal(rate * Math.Atan(w0 / rate) / (2 * Math.PI), frequency, 0.05);
        Assert.InRange(decay, 0.98 * alpha, 1.001 * alpha);
    }
}
