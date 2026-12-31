using Ssp.Core.Analysis;
using Ssp.Core.Audio;
using static Ssp.Core.Tests.Pedals.StarterBench;

namespace Ssp.Core.Tests.Pedals;

/// <summary>The optical compressor gives a quiet note its full gain and holds loud notes at nearly one level.</summary>
public class StarterCompressorTests
{
    const string File = "compressor-optical-tl072.cir";

    // The gain of X2, 21 dB to 41 dB, less the 1.7 dB of the divider with the LED dark.
    [Theory]
    [InlineData(0, 19.1)]
    [InlineData(1, 39.2)]
    public void TheGainForAQuietNoteAgreesWithTheHandCalculation(double sustain, double db) =>
        Assert.InRange(Gain(Load(File, ("RV1", sustain), ("RV2", 1)), 440), db - 0.5, db + 0.5);

    [Fact]
    public void AnInputTwentySixDecibelsLouderComesOutLessThanSixDecibelsLouder()
    {
        double Level(double amplitude) => Peak(Sine(Load(File, ("RV1", 1), ("RV2", 1)), amplitude, 440, 0.8));
        var (quiet, loud) = (Level(0.02), Level(0.4));

        Assert.InRange(quiet, 1.5, 1.9);
        Assert.InRange(loud, 2.4, 2.9);
        Assert.True(20 * Math.Log10(loud / quiet) < 6);
    }

    // NOTE: A loud pick drives X2 from rail to rail. Without C5 across the LED the solver stopped on it.
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.85)]
    [InlineData(1)]
    public void AHotGuitarRendersToTheEnd(double sustain)
    {
        using var stream = System.IO.File.OpenRead(Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "Audio", "riff.wav"));
        var riff = Wav.Read(stream).Channels[0].Take(Fs / 4).Select(v => v * 4).ToArray();

        var output = Analyses.Render(Load(File, ("RV1", sustain), ("RV2", 1)), riff, Fs, 1);

        Assert.Equal(riff.Length, output.Length);
        Assert.InRange(Peak(output), 1.5, 3.1);
    }

    // The mean square of the harmonics is what is left when the fundamental is taken out.
    [Fact]
    public void ALoudNoteKeepsItsShape()
    {
        const double Hz = 110;
        var wave = Sine(Load(File, ("RV1", 1), ("RV2", 1)), 0.2, Hz, 0.8)[^(Fs / 5)..];
        var (re, im) = (0.0, 0.0);
        for (var i = 0; i < wave.Length; i++) (re, im) = (re + wave[i] * Math.Cos(2 * Math.PI * Hz * i / Fs), im + wave[i] * Math.Sin(2 * Math.PI * Hz * i / Fs));
        var fundamental = 2 * (re * re + im * im) / ((double)wave.Length * wave.Length);
        var total = wave.Sum(v => v * v) / wave.Length;

        Assert.InRange(Math.Sqrt(Math.Max(0, total / fundamental - 1)), 0, 0.05);
    }
}
