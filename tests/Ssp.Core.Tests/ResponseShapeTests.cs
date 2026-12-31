using System.Globalization;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Xunit.Abstractions;

namespace Ssp.Core.Tests;

/// <summary>
/// The peak and the 3 dB corners of circuits with a known answer (#524). The sweep has 10 points in each decade, thus 26 % between points.
/// </summary>
public class ResponseShapeTests(ITestOutputHelper output)
{
    static ResponseShape Shape(string body)
    {
        var loaded = NetlistLoader.Load("* shape\n* ssp:input in\n* ssp:output out\nV1 in 0 AC 1\n" + body + "\n.END\n");
        Assert.True(loaded.Diagnostics.Count == 0, string.Join("\n", loaded.Diagnostics.Select(d => d.Message)));
        var shape = Analyses.FrequencyResponse(loaded, RunOptions.DefaultSweep).Shape;
        Assert.NotNull(shape);
        return shape;
    }

    void Near(string what, double expected, double actual, double tolerance)
    {
        output.WriteLine($"{what}: expected {expected:G7}, got {actual:G7}, error {(actual / expected) - 1:0.0E+0}");
        Assert.InRange(actual, expected * (1 - tolerance), expected * (1 + tolerance));
    }

    // The voltage across C of a series R, L and C. R sets Q, and C puts f0 at the worst place, the middle between two points of the sweep.
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(50)]
    public void ResonantLowPass(double q)
    {
        var f0 = 1_000 * Math.Pow(10, 0.05);
        const double L = 0.1;
        var c = 1 / (Math.Pow(2 * Math.PI * f0, 2) * L);
        var r = 2 * Math.PI * f0 * L / q;
        var shape = Shape(string.Create(CultureInfo.InvariantCulture, $"R1 in a {r:R}\nL1 a out 0.1\nC1 out 0 {c:R}"));

        // 1/|H|² = u² - 2pu + 1 with u = x² and p = 1 - 1/(2Q²). The least value is 1 - p² at u = p. Two times that is at u = p ± sqrt(1 - p²).
        var p = 1 - (1 / (2 * q * q));
        var least = 1 - (p * p);
        Near("peak", f0 * Math.Sqrt(p), shape.PeakHz, 1e-3);
        Assert.Equal(-10 * Math.Log10(least), shape.PeakDb, 1e-3);
        var squares = new[] { p - Math.Sqrt(least), p + Math.Sqrt(least) }.Where(u => u > 0).ToList();
        Assert.Equal(squares.Count, shape.CornersHz.Count);
        for (var i = 0; i < squares.Count; i++)
        {
            Near("corner", f0 * Math.Sqrt(squares[i]), shape.CornersHz[i], 1e-4);
        }
    }

    // C1 and R1 are a high-pass and R2 and C2 are a low-pass of 100 times the frequency. The second loads the first by 1E-6.
    [Fact]
    public void BandPassFromRc()
    {
        var shape = Shape("C1 in a 1u\nR1 a 0 1k\nE1 b 0 a 0 1\nR2 b out 1k\nC2 out 0 10n");
        var (low, high) = (1 / (2 * Math.PI * 1e-3), 1 / (2 * Math.PI * 1e-5));

        // |H|² = 1/((1 + a/f²)(1 + f²/b)) has its peak at f² = low high. Half of that is where f² + low² high²/f² = low² + high² + 4 low high.
        Near("peak", Math.Sqrt(low * high), shape.PeakHz, 1e-3);
        var sum = (low * low) + (high * high) + (4 * low * high);
        var root = Math.Sqrt((sum * sum) - (4 * low * low * high * high));
        Assert.Equal(2, shape.CornersHz.Count);
        Near("low corner", Math.Sqrt((sum - root) / 2), shape.CornersHz[0], 1e-4);
        Near("high corner", Math.Sqrt((sum + root) / 2), shape.CornersHz[1], 1e-4);
    }

    // A series R to an L and C trap: H = (1 - x²)/(1 - x² + jx/Q). It is 3 dB down where |x - 1/x| = 1/Q. The first notch is
    // between two points of the sweep. The second is on a point, where the output is 0 V.
    [Theory]
    [InlineData(1122.018454301963)]
    [InlineData(1000)]
    public void ANarrowNotchHasTwoCorners(double f0)
    {
        const double Q = 20, L = 0.1;
        var c = 1 / (Math.Pow(2 * Math.PI * f0, 2) * L);
        var r = 2 * Math.PI * f0 * L / Q;
        var shape = Shape(string.Create(CultureInfo.InvariantCulture, $"R1 in out {r:R}\nL1 out a 0.1\nC1 a 0 {c:R}"));

        Assert.Equal(0, shape.PeakDb, 1e-3);
        Assert.Equal(2, shape.CornersHz.Count);
        var half = 1 / (2 * Q);
        Near("low corner", f0 * (Math.Sqrt(1 + (half * half)) - half), shape.CornersHz[0], 1e-4);
        Near("high corner", f0 * (Math.Sqrt(1 + (half * half)) + half), shape.CornersHz[1], 1e-4);
    }

    // The twin-T has its corners at x = sqrt(5) ± 2. At the ends of the sweep it is 0.007 dB down, which moves them by less than 0.2 %.
    [Fact]
    public void TwinTWithItsNullOnAPointOfTheSweep()
    {
        var shape = Shape("R1 in a 10k\nR2 a out 10k\nC3 a 0 31.8309886n\nC1 in b 15.9154943n\nC2 b out 15.9154943n\nR3 b 0 5k");

        Assert.Equal(2, shape.CornersHz.Count);
        Near("low corner", 1_000 * (Math.Sqrt(5) - 2), shape.CornersHz[0], 2e-3);
        Near("high corner", 1_000 * (Math.Sqrt(5) + 2), shape.CornersHz[1], 2e-3);
    }

    [Fact]
    public void AnRcCornerIsTheTextbookValue()
    {
        var shape = Shape("R1 in out 1k\nC1 out 0 100n");

        Near("corner", 1 / (2 * Math.PI * 1e-4), Assert.Single(shape.CornersHz), 1e-4);
    }

    [Fact]
    public void AFlatResponseHasNoCorner()
    {
        var shape = Shape("R1 in out 1k\nR2 out 0 1k");

        Assert.Empty(shape.CornersHz);
        Assert.Equal(-20 * Math.Log10(2), shape.PeakDb, 1e-9);
    }

    [Fact]
    public void TheReportGivesTheMeasuredPeak()
    {
        var text = Report.Render(Runner.Run("* rlc\n* ssp:input in\n* ssp:output out\nV1 in 0 AC 1\nR1 in a 35.3\nL1 a out 0.1\nC1 out 0 201n\n.END\n", new RunOptions()));

        // f0 = 1.1226 kHz and Q = 19.98.
        Assert.Contains("Node out peaks at 26.02 dB at 1.12 kHz.", text);
        Assert.Contains("Node out is 3 dB below its peak at 1.09 kHz.", text);
        Assert.Contains("Node out is 3 dB below its peak at 1.15 kHz.", text);
    }

    [Fact]
    public void TheSeriesHaveOnlyThePointsOfTheSweep()
    {
        var loaded = NetlistLoader.Load(Fixtures.Read("rc-lowpass.cir"));

        var ac = Analyses.FrequencyResponse(loaded, RunOptions.DefaultSweep);

        Assert.Equal(RunOptions.DefaultSweep.Frequencies(), ac.Frequencies);
        Assert.All(ac.MagnitudeDb.Values, s => Assert.Equal(ac.Frequencies.Count, s.Count));
    }
}
