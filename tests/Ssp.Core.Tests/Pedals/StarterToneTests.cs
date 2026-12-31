using static Ssp.Core.Tests.Pedals.StarterBench;

namespace Ssp.Core.Tests.Pedals;

/// <summary>The passive tone control, the tone stack and the fixed wah have the corners, the ranges and the peak that their netlists state.</summary>
public class StarterToneTests
{
    const string Cut = "tone-cut-passive.cir";
    const string Wah = "filter-wah-tl072.cir";
    const string Stack = "tone-stack-tl072.cir";

    [Theory]
    [InlineData(100)]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void WithAllKnobsUpThePassiveToneControlIsFlat(double hz) =>
        Assert.InRange(Gain(Load(Cut, ("RV1", 1), ("RV2", 1), ("RV3", 1)), hz), -0.5, 0);

    // R1 and C1 are a low-pass at 723 Hz, so 7.23 kHz is 20 dB down.
    [Fact]
    public void TheTrebleCutStartsAtItsCorner()
    {
        var circuit = Load(Cut, ("RV1", 0), ("RV2", 1), ("RV3", 1));

        Assert.InRange(Gain(circuit, 723), -4, -2.5);
        Assert.InRange(Gain(circuit, 7_230), -21, -19);
    }

    [Fact]
    public void TheBassCutTakesTenDecibelsFromTheLowestNotes()
    {
        var circuit = Load(Cut, ("RV1", 1), ("RV2", 0), ("RV3", 1));

        Assert.InRange(Gain(circuit, 30), -10.5, -8.5);
        Assert.InRange(Gain(circuit, 5_000), -1, 0);
    }

    // The centre is 1 / (2 pi * C * sqrt(R4 * Rp)), and the gain there is R4 / (2 * R2) at each position.
    [Theory]
    [InlineData(0, 403)]
    [InlineData(0.5, 759)]
    [InlineData(1, 2110)]
    public void TheFrequencyKnobMovesThePeakAndKeepsItsHeight(double position, double hz)
    {
        var circuit = Load(Wah, ("RV1", position), ("RV2", 1));

        Assert.InRange(Gain(circuit, hz), 6.9, 7.6);
        Assert.True(Gain(circuit, hz / 2) < Gain(circuit, hz) - 4);
        Assert.True(Gain(circuit, hz * 2) < Gain(circuit, hz) - 4);
    }

    [Theory]
    [InlineData("RV1", 10_000, 17)]
    [InlineData("RV2", 63, 16)]
    [InlineData("RV3", 400, 7)]
    public void EachKnobOfTheToneStackLiftsItsOwnBand(string knob, double hz, double range) =>
        Assert.InRange(Gain(Load(Stack, (knob, 1)), hz) - Gain(Load(Stack, (knob, 0)), hz), range - 1, range + 1);

    [Fact]
    public void TheToneStackIsFlatWithTheMidUpAndTheOthersDown()
    {
        var circuit = Load(Stack, ("RV1", 0), ("RV2", 0), ("RV3", 1));

        Assert.All(new[] { 63.0, 250, 1_000, 4_000, 10_000 }, hz => Assert.InRange(Gain(circuit, hz), -1, 3));
    }

    // At the middle settings the network takes 14 dB at 400 Hz, and X2 gives 15 dB back.
    [Fact]
    public void TheToneStackScoopsTheMidsAtTheMiddleSettings()
    {
        var circuit = Load(Stack);

        Assert.InRange(Gain(circuit, 400), 0, 2);
        Assert.True(Gain(circuit, 100) > Gain(circuit, 400) + 3);
        Assert.True(Gain(circuit, 5_000) > Gain(circuit, 400) + 6);
    }

    [Theory]
    [InlineData(Cut, "RV3")]
    [InlineData(Stack, "RV4")]
    [InlineData(Wah, "RV2")]
    public void TheVolumeGoesToSilence(string file, string volume) => Assert.True(Peak(Sine(Load(file, (volume, 0)), 0.1, 500)) < 1e-3);
}
