namespace Ssp.Web.Library;

/// <summary>What a library circuit does, in one line for a reader who does not know the circuit, and the group that the gallery shows it in.</summary>
public sealed record CircuitNote(string FileName, string Group, string Text);

/// <summary>The gallery's order: the simplest group and the simplest circuit come first.</summary>
public static class CircuitNotes
{
    /// <summary>One note for each file in <c>circuits/library/</c>.</summary>
    public static IReadOnlyList<CircuitNote> All { get; } =
    [
        new("clean-boost.cir", "Boosts", "One transistor. The simplest circuit here."),
        new("boost-mosfet-2n7000.cir", "Boosts", "One MOSFET, which loads the pickups very little."),
        new("boost-jfet.cir", "Boosts", "One JFET, with a soft bend when you push it."),
        new("boost-treble-2n5088.cir", "Boosts", "A switch picks a small, medium or large input capacitor: less bass or all of it."),
        new("gain-two-stage-tl072.cir", "Boosts", "Two op-amp stages, one after the other, for a lot of gain. Hard picking clips."),
        new("overdrive-808.cir", "Overdrive and Distortion", "Diodes in the op-amp's feedback clip softly, and the mids stand out."),
        new("overdrive-mosfet-2n7000.cir", "Overdrive and Distortion", "MOSFETs do the gain and the clipping."),
        new("clip-feedback-led-tl072.cir", "Overdrive and Distortion", "The clipping stage alone, with two red LEDs."),
        new("distortion-rat.cir", "Overdrive and Distortion", "An op-amp turned up far, then diodes that cut the peaks flat."),
        new("fuzz-transistor-diode.cir", "Fuzz", "One transistor and two diodes."),
        new("fuzz-face-si.cir", "Fuzz", "Two transistors that switch almost fully on and off."),
        new("fuzz-muff.cir", "Fuzz", "Four transistors and two rounds of clipping, for a long sustain."),
        new("octave-up-transformer.cir", "Fuzz", "A transformer and four diodes fold the wave, so it sounds an octave higher."),
        new("tone-cut-passive.cir", "Tone and Preamps", "Bass cut, treble cut and volume. No battery and no active part."),
        new("tone-stack-tl072.cir", "Tone and Preamps", "Bass, mid and treble as many amplifiers have them, with the lost level put back."),
        new("filter-wah-tl072.cir", "Tone and Preamps", "A wah that stays where you set it: a knob moves one narrow peak."),
        new("tone-baxandall-active-tl072.cir", "Tone and Preamps", "Bass and treble knobs that cut and lift."),
        new("buffer-bootstrap-tl072.cir", "Tone and Preamps", "Passes the signal on unchanged, so a long cable costs no treble."),
        new("preamp-tube-12ax7.cir", "Tone and Preamps", "Both halves of a 12AX7 on 300 V. That voltage kills, so this one is for the simulator."),
        new("compressor-optical-tl072.cir", "Compression", "An LED and a photoresistor turn loud notes down and leave quiet ones alone."),
    ];
}
