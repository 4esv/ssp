using System.Globalization;
using System.Numerics;
using System.Text;
using Ssp.Core.Audio;

namespace Ssp.Cli;

/// <summary>
/// Compares the input and the output of a render in numbers, because an agent cannot listen to the file.
/// 0 dBFS is a peak of 1, which is 1 V in the circuit.
/// </summary>
internal static class McpLevels
{
    const int BlockSize = 16384;

    /// <summary>The largest sample that a 24-bit file can hold. A sample at this level was probably larger.</summary>
    const double FullScale = 1 - (1.5 / 8388608);

    // NOTE: The bands start at 20 Hz. The DC and the start of a render are not bass that a person can hear.
    static readonly (string Name, double Low, double High)[] Bands =
    [
        ("20 to 200 Hz", 20, 200),
        ("200 to 800 Hz", 200, 800),
        ("800 Hz to 3 kHz", 800, 3000),
        ("above 3 kHz", 3000, double.PositiveInfinity),
    ];

    public static string Compare(WavData input, WavData output)
    {
        var text = new StringBuilder();
        var length = (output.Channels[0].Length / (double)output.SampleRate).ToString("0.00", CultureInfo.InvariantCulture);
        text.Append(CultureInfo.InvariantCulture, $"Length {length} s, {output.SampleRate} Hz, channels {output.Channels.Length}.\n");
        text.Append("Levels in dBFS (0 dBFS is 1 V), input -> output:\n");
        Line(text, "peak", Peak(input), Peak(output));
        Line(text, "RMS", Rms(input), Rms(output));
        var (before, after) = (BandLevels(input), BandLevels(output));
        for (var i = 0; i < Bands.Length; i++)
        {
            Line(text, Bands[i].Name, before[i], after[i]);
        }

        if (Peak(output) == 0)
        {
            text.Append("The output is silent. Call explain to find where the signal stops.\n");
        }
        else if (Peak(output) >= FullScale)
        {
            text.Append("The output is larger than 1 V, so the file cuts its peaks. Turn down the volume of the circuit to hear only its own clipping.\n");
        }

        return text.ToString();
    }

    static void Line(StringBuilder text, string name, double before, double after) =>
        text.Append("  ").Append(name).Append(": ").Append(Db(before)).Append(" -> ").Append(Db(after)).Append('\n');

    static string Db(double level) => level <= 1e-9 ? "silent" : (20 * Math.Log10(level)).ToString("0.0", CultureInfo.InvariantCulture);

    static double Peak(WavData wav) => wav.Channels.Max(c => c.Length == 0 ? 0 : c.Max(Math.Abs));

    static double Rms(WavData wav) => Math.Sqrt(wav.Channels.Average(c => c.Length == 0 ? 0 : c.Average(v => v * v)));

    /// <summary>The RMS level of each band. In power, the bands add up to the RMS level of the file less what is below 20 Hz.</summary>
    static double[] BandLevels(WavData wav)
    {
        var power = new double[Bands.Length];
        var samples = 0L;
        foreach (var channel in wav.Channels)
        {
            samples += channel.Length;
            for (var start = 0; start < channel.Length; start += BlockSize)
            {
                var block = new Complex[BlockSize];
                for (var i = 0; i < Math.Min(BlockSize, channel.Length - start); i++)
                {
                    block[i] = channel[start + i];
                }

                Transform(block);
                for (var k = 0; k <= BlockSize / 2; k++)
                {
                    var hz = k * (double)wav.SampleRate / BlockSize;
                    var band = Array.FindIndex(Bands, b => hz >= b.Low && hz < b.High);
                    if (band >= 0)
                    {
                        // NOTE: Each bin but the last also stands for its negative frequency.
                        var m = block[k].Magnitude;
                        power[band] += (k == BlockSize / 2 ? 1 : 2) * m * m / BlockSize;
                    }
                }
            }
        }

        return power.Select(p => samples == 0 ? 0 : Math.Sqrt(p / samples)).ToArray();
    }

    /// <summary>A radix-2 Fourier transform in place.</summary>
    static void Transform(Complex[] x)
    {
        for (int i = 1, j = 0; i < x.Length; i++)
        {
            var bit = x.Length >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (x[i], x[j]) = (x[j], x[i]);
            }
        }

        for (var size = 2; size <= x.Length; size *= 2)
        {
            var step = Complex.FromPolarCoordinates(1, -2 * Math.PI / size);
            for (var start = 0; start < x.Length; start += size)
            {
                var turn = Complex.One;
                for (var k = 0; k < size / 2; k++)
                {
                    var (even, odd) = (x[start + k], x[start + k + (size / 2)] * turn);
                    x[start + k] = even + odd;
                    x[start + k + (size / 2)] = even - odd;
                    turn *= step;
                }
            }
        }
    }
}
