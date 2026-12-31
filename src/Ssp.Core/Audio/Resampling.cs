namespace Ssp.Core.Audio;

/// <summary>
/// Changes the sample rate by a whole factor. Both directions use one linear-phase low-pass filter with its -6 dB point at
/// half of the low rate, so the audio does not move in time.
/// </summary>
public static class Resampling
{
    // The filter reaches this number of low-rate samples to each side. With the Kaiser window below, the stopband is
    // 80 dB down from 0.54 of the low rate, and the passband is flat up to 0.46 of it: 20 kHz at 44.1 kHz.
    const int HalfWidth = 32;
    const double KaiserBeta = 7.86;

    /// <summary>
    /// Returns <c>(samples.Length - 1) * factor + 1</c> samples. Each input sample keeps its value, and the values between
    /// them have no frequency above half of the low rate. The first and the last sample hold their value outside the input.
    /// </summary>
    public static double[] Up(double[] samples, int factor)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        if (factor == 1 || samples.Length == 0) return samples;

        var filter = Filter(factor);
        var output = new double[((samples.Length - 1) * factor) + 1];
        for (var i = 0; i < output.Length; i++)
        {
            var center = i / factor;
            var phase = i % factor;
            if (phase == 0)
            {
                output[i] = samples[center];
                continue;
            }

            // The weights of one phase do not add up to exactly 1, so the sum is normalized. A constant stays constant.
            double sum = 0, weight = 0;
            for (var k = 1 - HalfWidth; k <= HalfWidth; k++)
            {
                var w = filter[Math.Abs((k * factor) - phase)];
                sum += w * samples[Math.Clamp(center + k, 0, samples.Length - 1)];
                weight += w;
            }

            output[i] = sum / weight;
        }

        return output;
    }

    /// <summary>
    /// Removes the frequencies above half of the low rate, then keeps each sample at a multiple of <paramref name="factor"/>.
    /// The first and the last sample hold their value outside the input.
    /// </summary>
    public static double[] Down(double[] samples, int factor)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        if (factor == 1 || samples.Length == 0) return samples;

        var filter = Filter(factor);
        var total = filter[0] + (2 * filter.Skip(1).Sum());
        var output = new double[((samples.Length - 1) / factor) + 1];
        for (var i = 0; i < output.Length; i++)
        {
            var center = i * factor;
            var sum = filter[0] * samples[center];
            for (var k = 1; k < filter.Length; k++)
            {
                sum += filter[k] * (samples[Math.Max(center - k, 0)] + samples[Math.Min(center + k, samples.Length - 1)]);
            }

            output[i] = sum / total;
        }

        return output;
    }

    // One side of the symmetric filter at the high rate: a sinc times a Kaiser window. Index 0 is the center.
    static double[] Filter(int factor)
    {
        var length = HalfWidth * factor;
        var filter = new double[length + 1];
        filter[0] = 1;
        for (var i = 1; i <= length; i++)
        {
            var x = Math.PI * i / factor;
            var position = (double)i / length;
            filter[i] = Math.Sin(x) / x * Bessel(KaiserBeta * Math.Sqrt(1 - (position * position))) / Bessel(KaiserBeta);
        }

        return filter;
    }

    // The modified Bessel function of the first kind, order 0, as its power series.
    static double Bessel(double x)
    {
        double sum = 1, term = 1;
        for (var k = 1; term > 1e-16 * sum; k++)
        {
            term *= x / (2 * k) * (x / (2 * k));
            sum += term;
        }

        return sum;
    }
}
