using Ssp.Core.Analysis;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// The harmonics of a clipper above half of the sample rate fold back into the audio band as tones that are not in the
/// scale of the input. Oversampling removes them only if a low-pass filter comes before the output drops samples.
/// </summary>
public class OversampleTests
{
    const int Fs = 44_100;

    const string Head = "* oversample\n* ssp:input in\n* ssp:output out\nV1 in 0 0\n";
    const string Clipper = Head + ".model DX D(IS=4e-9 N=1.8)\nR1 in out 2.2k\nC1 out 0 10n\nD1 out 0 DX\nD2 0 out DX\n.END\n";
    const string Divider = Head + "R1 in out 1k\nR2 out 0 1k\n.END\n";

    static double[] Sine(double level, double frequency) =>
        Enumerable.Range(0, 4410).Select(i => level * Math.Sin(2 * Math.PI * frequency * i / Fs)).ToArray();

    static double[] Render(string netlist, double[] input, int oversample) =>
        Analyses.Render(NetlistLoader.Load(netlist), input, Fs, oversample);

    // The amplitude at a whole multiple of 100 Hz. The 441 samples hold whole periods.
    static double Amplitude(double[] output, double frequency)
    {
        double re = 0, im = 0;
        for (var i = 0; i < 441; i++)
        {
            re += output[2205 + i] * Math.Cos(2 * Math.PI * frequency * i / Fs);
            im += output[2205 + i] * Math.Sin(2 * Math.PI * frequency * i / Fs);
        }

        return 2 * Math.Sqrt((re * re) + (im * im)) / 441;
    }

    // A 5 kHz tone gives odd harmonics. At 44.1 kHz, 25 kHz folds to 19.1 kHz, 35 kHz to 9.1 kHz and 45 kHz to 0.9 kHz.
    [Theory]
    [InlineData(19_100)]
    [InlineData(9_100)]
    [InlineData(900)]
    public void OversamplingRemovesTheFoldedHarmonicsOfAClipper(double folded)
    {
        var output = Render(Clipper, Sine(9, 5000), 8);

        var level = 20 * Math.Log10(Amplitude(output, folded) / Amplitude(output, 5000));

        Assert.True(level < -40, $"The tone at {folded} Hz is at {level:0.0} dB from the 5 kHz tone.");
    }

    [Theory]
    [InlineData(100, 2)]
    [InlineData(10_000, 2)]
    [InlineData(19_000, 2)]
    [InlineData(19_000, 8)]
    public void OversamplingKeepsTheLevelOfAToneInTheAudioBand(double frequency, int oversample)
    {
        var output = Render(Divider, Sine(1, frequency), oversample);

        Assert.InRange(Amplitude(output, frequency), 0.495, 0.505);
    }

    [Fact]
    public void OversamplingKeepsTheTimeOfTheSamples()
    {
        var input = Sine(1, 1000);

        var output = Render(Divider, input, 4);

        Assert.Equal(input.Length, output.Length);
        for (var i = 100; i < input.Length - 100; i++)
        {
            Assert.Equal(input[i] / 2, output[i], 1e-3);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AShortInputAtItsRestLevelStaysThere(int samples)
    {
        var output = Render(Divider, Enumerable.Repeat(0.4, samples).ToArray(), 3);

        Assert.Equal(samples, output.Length);
        Assert.All(output, v => Assert.Equal(0.2, v, 1e-9));
    }
}
