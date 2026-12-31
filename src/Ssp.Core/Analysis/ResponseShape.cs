namespace Ssp.Core.Analysis;

/// <summary>The peak of the output node in the sweep, and where the output is 3 dB below it.</summary>
/// <param name="PeakHz">Frequency of the highest level in hertz.</param>
/// <param name="PeakDb">The highest level in dB.</param>
/// <param name="CornersHz">Each frequency where the output has half the power of the peak, in ascending order.</param>
public sealed record ResponseShape(double PeakHz, double PeakDb, IReadOnlyList<double> CornersHz)
{
    /// <summary>The level of half the power, the exact value of "3 dB below": 10 log10(2) = 3.0103 dB.</summary>
    public const double HalfPowerDb = 3.0102999566398120;

    // Points inside one search interval. Each round makes the interval 5 times smaller.
    const int Inner = 9;
    const int Rounds = 4;
    const int CornerRounds = 20;

    /// <summary>The level of a point with no signal. The bottom of an ideal notch can be exactly 0 V.</summary>
    internal const double FloorDb = -400;

    /// <summary>
    /// Gives the frequencies to measure after the sweep, and calls <paramref name="found"/> with the shape. The caller measures each
    /// frequency and adds it to <paramref name="points"/> before it asks for the next one.
    /// </summary>
    /// <remarks>
    /// A sweep with 10 points in each decade steps over the top of a resonance. So search around each high and each low of the sweep,
    /// then search for the half-power level between two points on opposite sides of it.
    /// </remarks>
    internal static IEnumerable<double> Search(SortedList<double, double> points, Action<ResponseShape> found)
    {
        if (points.Values.All(db => db <= FloorDb) || points.Values.Any(double.IsNaN))
        {
            yield break;
        }

        foreach (var (low, high, sign) in Turns(points))
        {
            var (a, b) = (low, high);
            for (var round = 0; round < Rounds; round++)
            {
                var ratio = Math.Pow(b / a, 1.0 / (Inner + 1));
                for (var i = 1; i <= Inner; i++)
                {
                    yield return a * Math.Pow(ratio, i);
                }

                var best = a;
                for (var k = points.IndexOfKey(a); k < points.Count && points.Keys[k] <= b; k++)
                {
                    if (sign * points.Values[k] > sign * points[best])
                    {
                        best = points.Keys[k];
                    }
                }

                (a, b) = (Math.Max(a, best / ratio), Math.Min(b, best * ratio));
                (a, b) = (Nearest(points, a), Nearest(points, b));
            }
        }

        var peak = points.MaxBy(p => p.Value);
        var target = peak.Value - HalfPowerDb;
        var corners = new List<double>();
        foreach (var (low, high) in Sides(points, target))
        {
            var (a, b) = (low, high);
            for (var round = 0; round < CornerRounds; round++)
            {
                // NOTE: A straight line through the bottom of a notch is far from the curve, so take the middle there.
                var hz = Math.Abs(points[a] - points[b]) > 6 ? Math.Sqrt(a * b) : Between(points, a, b, target);
                if (hz <= a || hz >= b)
                {
                    break;
                }

                yield return hz;
                (a, b) = points[hz] > target == points[a] > target ? (hz, b) : (a, hz);
                if (Math.Abs(points[hz] - target) < 1e-6)
                {
                    break;
                }
            }

            corners.Add(Between(points, a, b, target));
        }

        found(new ResponseShape(peak.Key, peak.Value, corners));
    }

    // The interval around each local high (+1) and low (-1) of the sweep. A level that does not change has none.
    static List<(double Low, double High, int Sign)> Turns(SortedList<double, double> points)
    {
        var turns = new List<(double, double, int)>();
        var (hz, db) = (points.Keys, points.Values);
        for (var i = 0; i < hz.Count && hz.Count > 1; i++)
        {
            var (before, after) = (Math.Max(i - 1, 0), Math.Min(i + 1, hz.Count - 1));
            foreach (var sign in (int[])[1, -1])
            {
                var (left, right) = (sign * (db[i] - db[before]), sign * (db[i] - db[after]));
                if (left >= 0 && right >= 0 && left + right > 1e-6)
                {
                    turns.Add((hz[before], hz[after], sign));
                }
            }
        }

        return turns;
    }

    static List<(double Low, double High)> Sides(SortedList<double, double> points, double target)
    {
        var sides = new List<(double, double)>();
        for (var i = 1; i < points.Count; i++)
        {
            if (points.Values[i - 1] > target != points.Values[i] > target)
            {
                sides.Add((points.Keys[i - 1], points.Keys[i]));
            }
        }

        return sides;
    }

    // The frequency of the target level on the straight line between two points, on a log frequency axis.
    static double Between(SortedList<double, double> points, double a, double b, double target) =>
        a * Math.Pow(b / a, (points[a] - target) / (points[a] - points[b]));

    // The rounding of a power can miss a key by one step of a double.
    static double Nearest(SortedList<double, double> points, double hz) =>
        points.ContainsKey(hz) ? hz : points.Keys.MinBy(k => Math.Abs(k - hz));
}
