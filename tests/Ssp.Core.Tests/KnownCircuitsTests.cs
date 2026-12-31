using System.Globalization;
using System.Numerics;
using Ssp.Core.Analysis;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using Xunit.Abstractions;

namespace Ssp.Core.Tests;

/// <summary>
/// Circuits with a known answer. Each test has a netlist and the answer from circuit theory. The answers do not use the engine.
/// The tolerance of each check is the last argument of <see cref="Near(string, double, double, double)"/>, as a part of the answer.
/// The test output gives the measured error. Capacitors that only block or bypass are 1 F, so their impedance is less than 1 mohm at 1 kHz.
/// </summary>
public class KnownCircuitsTests(ITestOutputHelper output)
{
    const double Boltzmann = 1.380649e-23;
    const double Charge = 1.602176634e-19;

    // The engine default temperature is 27 °C.
    const double Kelvin = 300.15;
    const double Vt = Boltzmann * Kelvin / Charge;
    const double FourKT = 4 * Boltzmann * Kelvin;

    static readonly Complex J = Complex.ImaginaryOne;

    // ---- Passive filters ----

    [Theory]
    [InlineData(0.01)]
    [InlineData(1)]
    [InlineData(100)]
    public void RcLowPassAndHighPass(double x)
    {
        var f = x / (2 * Math.PI * 4_700 * 22e-9);
        var c = Load("V1 in 0 AC 1\nR1 in lp 4.7k\nC1 lp 0 22n\nC2 in hp 22n\nR2 hp 0 4.7k");

        Near("low-pass", 1 / (1 + J * x), Gain(c, "lp", f), 1e-6);
        Near("high-pass", J * x / (1 + J * x), Gain(c, "hp", f), 1e-6);
    }

    // Series R, L and C, output across C. H = 1/(1 - x² + jx/Q) with x = f/f0. At f0 the gain is Q and the phase is -90 degrees.
    [Theory]
    [InlineData(100, 0.5)]
    [InlineData(100, 1)]
    [InlineData(100, 1.02)]
    [InlineData(5_000, 1)]
    [InlineData(5_000, 3)]
    public void RlcResonance(double r, double x)
    {
        const double L = 0.5, C = 10e-9;
        var f0 = 1 / (2 * Math.PI * Math.Sqrt(L * C));
        var q = Math.Sqrt(L / C) / r;
        var c = Load($"V1 in 0 AC 1\nR1 in a {r}\nL1 a out 0.5\nC1 out 0 10n");

        Near($"Q = {q:G3}, x = {x}", 1 / (1 - (x * x) + (J * x / q)), Gain(c, "out", f0 * x), 1e-6);
    }

    // Unloaded twin-T: H = (1 - x²)/(1 - x² + 4jx), so f0 has no output.
    [Theory]
    [InlineData(0.2)]
    [InlineData(0.9)]
    [InlineData(1)]
    [InlineData(5)]
    public void TwinTNotch(double x)
    {
        var f = x / (2 * Math.PI * 10_000 * 10e-9);
        var c = Load("V1 in 0 AC 1\nR1 in a 10k\nR2 a out 10k\nC3 a 0 20n\nC1 in b 10n\nC2 b out 10n\nR3 b 0 5k");
        var expected = (1 - (x * x)) / (1 - (x * x) + (4 * J * x));

        var actual = Gain(c, "out", f);
        output.WriteLine($"x = {x}: |H| = {actual.Magnitude:G6}, expected {expected.Magnitude:G6}");
        Assert.True((actual - expected).Magnitude < 1e-6);
    }

    // Wien network: H = jx/(1 - x² + 3jx), so f0 gives one third with no phase shift.
    [Theory]
    [InlineData(0.3)]
    [InlineData(1)]
    [InlineData(4)]
    public void WienNetwork(double x)
    {
        var f = x / (2 * Math.PI * 10_000 * 10e-9);
        var c = Load("V1 in 0 AC 1\nR1 in a 10k\nC1 a out 10n\nR2 out 0 10k\nC2 out 0 10n");

        Near($"x = {x}", J * x / (1 - (x * x) + (3 * J * x)), Gain(c, "out", f), 1e-6);
    }

    // The share of the pot below the wiper. A log taper gives 10 % at half way, 1 % at a quarter and 0.1 % at an eighth.
    // A revlog taper is the mirror image.
    [Theory]
    [InlineData("linear", 0.25, 0.25)]
    [InlineData("linear", 0.5, 0.5)]
    [InlineData("linear", 0.9, 0.9)]
    [InlineData("log", 0.125, 0.001)]
    [InlineData("log", 0.25, 0.01)]
    [InlineData("log", 0.5, 0.1)]
    [InlineData("log", 1, 1)]
    [InlineData("revlog", 0.5, 0.9)]
    [InlineData("revlog", 0.75, 0.99)]
    public void LoadedPot(string taper, double position, double share)
    {
        const double Pot = 100e3, Load = 47e3, C = 1e-9, F = 5_000;
        var c = KnownCircuitsTests.Load($"* ssp:knob RV1 {taper} {position}\nV1 in 0 AC 1\nRV1_1 in out 50k\nRV1_2 out 0 50k\nR1 out 0 47k\nC1 out 0 1n");
        Assert.Empty(Ssp.Core.Parts.Pot.Apply(c));

        var top = Pot * (1 - share);
        var bottom = 1 / ((1 / (Pot * share)) + (1 / Load) + (J * 2 * Math.PI * F * C));
        Near($"{taper} {position}", bottom / (top + bottom), Gain(c, "out", F), 1e-5);
    }

    // ---- Op-amp stages. The open-loop gain is A = A0/(1 + jf A0/GBW). ----

    static readonly OpAmpModel Amp = new(Gain: 100e3, Gbw: 1e6, SlewRate: 1e6, RailDrop: 1, OutputResistance: 1e-3, InputResistance: 1e12);

    static Complex OpenLoop(double f) => Amp.Gain / (1 + (J * f * Amp.Gain / Amp.Gbw));

    static LoadedCircuit OpAmpStage(FormattableString body) =>
        Load($"{Amp.ToSubcircuit("AMP")}VP p 0 15\nVN n 0 -15\nV1 in 0 DC 0 AC 1\n{body.ToString(CultureInfo.InvariantCulture)}");

    // Gain 101 with 1 MHz of gain-bandwidth: 40.1 dB and a corner at 9.9 kHz.
    [Theory]
    [InlineData(100)]
    [InlineData(9_900)]
    [InlineData(100_000)]
    public void NonInvertingAndInvertingStage(double f)
    {
        var follower = OpAmpStage($"X1 in m out p n AMP\nR1 m 0 1k\nR2 out m 100k");
        var inverter = OpAmpStage($"X1 0 m out p n AMP\nR1 in m 1k\nR2 out m 100k");
        var a = OpenLoop(f);

        Near("non-inverting", a / (1 + (a / 101)), Gain(follower, "out", f), 1e-4);
        Near("inverting", -100 * a / (101 + a), Gain(inverter, "out", f), 1e-4);
    }

    // Unity-gain Sallen-Key low-pass. With K = A/(1 + A): H = K/(1 + s(C2(R1 + R2) + R1 C1 (1 - K)) + s² R1 R2 C1 C2).
    [Theory]
    [InlineData(100)]
    [InlineData(3_386)]
    [InlineData(30_000)]
    [InlineData(300_000)]
    public void SallenKeyLowPass(double f)
    {
        const double R = 10e3, C1 = 10e-9, C2 = 2.21e-9;
        var c = OpAmpStage($"R1 in a 10k\nR2 a b 10k\nC1 a out 10n\nC2 b 0 2.21n\nX1 b out out p n AMP");
        var (a, s) = (OpenLoop(f), J * 2 * Math.PI * f);
        var k = a / (1 + a);

        // NOTE: At 300 kHz the 1 mohm output resistance of the model adds 2E-4.
        Near($"{f} Hz", k / (1 + (s * ((C2 * 2 * R) + (R * C1 * (1 - k)))) + (s * s * R * R * C1 * C2)), Gain(c, "out", f), 1e-3);
    }

    // ---- Transistor and tube stages ----

    const double Is = 1e-14, Beta = 200;

    /// <summary>The collector current for a base supply <paramref name="vb"/> behind <paramref name="rb"/> and an emitter resistor to ground.</summary>
    static double CollectorCurrent(double vb, double rb, double re) =>
        Bisect(0, vb / re, i => (i / Beta * rb) + (Vt * Math.Log((i / Is) + 1)) + (i * (1 + (1 / Beta)) * re) - vb);

    [Fact]
    public void CommonEmitterWithABypassedEmitter()
    {
        const double R1 = 100e3, R2 = 22e3, Rc = 4.7e3, Re = 1e3, Vcc = 9;
        var c = Load("* ssp:input in\n* ssp:output out\nV1 in 0 DC 0 AC 1\nVCC vcc 0 9\nC1 in b 1\nR1 vcc b 100k\nR2 b 0 22k\nQ1 out b e QX\nRC vcc out 4.7k\nRE e 0 1k\nC2 e 0 1\n.model QX NPN(IS=1e-14 BF=200)");
        var rb = Parallel(R1, R2);
        var ic = CollectorCurrent(Vcc * R2 / (R1 + R2), rb, Re);
        var gm = ic / Vt;

        var op = Analyses.OperatingPoint(c);
        Near("collector current", ic, (Vcc - op.NodeVoltages["out"]) / Rc, 1e-4);
        Near("emitter voltage", ic * (1 + (1 / Beta)) * Re, op.NodeVoltages["e"], 1e-4);
        Near("gain gm Rc", -gm * Rc, Gain(c, "out", 1_000), 2e-3);
        var z = Impedance(c, 1_000);
        Near("input impedance R1 || R2 || beta/gm", Parallel(rb, Beta / gm), z.Input[0], 2e-3);
        Near("output impedance Rc", Rc, z.Output[0], 1e-4);
    }

    // The Early voltage adds ro = VAF / (IS exp(Vbe/Vt)) from collector to emitter.
    [Fact]
    public void CommonEmitterWithAnEarlyVoltage()
    {
        const double Vaf = 50, Vbe = 0.62, Rc = 4.7e3, Vcc = 9;
        var c = Load("V1 b 0 DC 0.62 AC 1\nVCC vcc 0 9\nQ1 out b 0 QX\nRC vcc out 4.7k\n.model QX NPN(IS=1e-14 BF=200 VAF=50)");

        // Ic = I0 (1 + Vcb/VAF) and Vc = Vcc - Ic Rc.
        var i0 = Is * (Math.Exp(Vbe / Vt) - 1);
        var ic = i0 * (1 + ((Vcc - Vbe) / Vaf)) / (1 + (i0 * Rc / Vaf));
        var (gm, ro) = ((ic / Vt) - (i0 / Vaf), Vaf / i0);
        Near("collector current", ic, (Vcc - Analyses.OperatingPoint(c).NodeVoltages["out"]) / Rc, 1e-3);
        Near("gain gm (Rc || ro)", -gm * Parallel(Rc, ro), Gain(c, "out", 1_000), 2e-3);
    }

    [Fact]
    public void EmitterFollower()
    {
        const double Rs = 10e3, Rb = 470e3, Re = 10e3;
        var c = Load("* ssp:input in\n* ssp:output e\nV1 in 0 DC 0 AC 1\nVCC vcc 0 9\nVB bias 0 4.5\nRS in a 10k\nC1 a b 1\nRB bias b 470k\nQ1 vcc b e QX\nRE e 0 10k\n.model QX NPN(IS=1e-14 BF=200)");
        var ic = CollectorCurrent(4.5, Rb, Re);
        var rpi = Beta * Vt / ic;
        var intoBase = rpi + ((Beta + 1) * Re);
        var zin = Rs + Parallel(Rb, intoBase);

        Near("emitter voltage", ic * (1 + (1 / Beta)) * Re, Analyses.OperatingPoint(c).NodeVoltages["e"], 1e-4);
        Near("gain", Parallel(Rb, intoBase) / zin * (Beta + 1) * Re / intoBase, Gain(c, "e", 1_000), 1e-4);
        var z = Impedance(c, 1_000);
        Near("input impedance", zin, z.Input[0], 1e-3);
        Near("output impedance", Parallel(Re, (Parallel(Rs, Rb) + rpi) / (Beta + 1)), z.Output[0], 2e-3);
    }

    // Id = B (Vgs - Vto)² (1 + lambda Vds), self bias through Rs. gm = 2 Id/(Vgs - Vto).
    [Theory]
    [InlineData(0)]
    [InlineData(0.01)]
    public void JfetStageWithSelfBias(double lambda)
    {
        const double B = 1.25e-3, Vto = -2, Rd = 4.7e3, Rs = 2.2e3, Vdd = 9;
        var c = Load($"* ssp:input in\n* ssp:output d\nV1 in 0 DC 0 AC 1\nVDD vdd 0 9\nC1 in g 1\nRG g 0 1Meg\nJ1 d g s JX\nRD vdd d 4.7k\nRS s 0 2.2k\nC2 s 0 1\n.model JX NJF(Beta=1.25m Vto=-2 Lambda={lambda})");
        double Vds(double i) => Vdd - (i * (Rd + Rs));
        var id = Bisect(0, -Vto / Rs, i => i - (B * Math.Pow(-(i * Rs) - Vto, 2) * (1 + (lambda * Vds(i)))));
        var vov = -(id * Rs) - Vto;
        Assert.True(Vds(id) > vov, "The answer assumes saturation.");
        var (gm, gds) = (2 * id / vov, B * vov * vov * lambda);

        Near("source voltage", id * Rs, Analyses.OperatingPoint(c).NodeVoltages["s"], 1e-4);
        Near("gain gm (Rd || rds)", -gm * Rd / (1 + (gds * Rd)), Gain(c, "d", 1_000), 2e-3);
        var z = Impedance(c, 1_000);
        Near("input impedance RG", 1e6, z.Input[0], 1e-3);
        Near("output impedance Rd || rds", Rd / (1 + (gds * Rd)), z.Output[0], 1e-3);
    }

    // Id = KP/2 (Vgs - Vto)². The source resistor has no bypass: gain = -gm Rd/(1 + gm Rs).
    [Fact]
    public void MosfetStageWithSourceDegeneration()
    {
        const double Kp = 50e-3, Vto = 2, Vg = 3, Rd = 2.2e3, Rs = 470;
        var c = Load("* ssp:input in\n* ssp:output d\nV1 in 0 DC 3 AC 1\nVDD vdd 0 9\nM1 d in s s MX\nRD vdd d 2.2k\nRS s 0 470\n.model MX NMOS(LEVEL=1 VTO=2 KP=50m)");
        var id = Bisect(0, (Vg - Vto) / Rs, i => i - (Kp / 2 * Math.Pow(Vg - (i * Rs) - Vto, 2)));
        var gm = 2 * id / (Vg - (id * Rs) - Vto);

        Near("source voltage", id * Rs, Analyses.OperatingPoint(c).NodeVoltages["s"], 1e-4);
        Near("drain gain", -gm * Rd / (1 + (gm * Rs)), Gain(c, "d", 1_000), 1e-3);
        Near("source gain", gm * Rs / (1 + (gm * Rs)), Gain(c, "s", 1_000), 1e-3);
    }

    // A 1 Mohm source into Cgs and Cgd. A junction capacitance at a reverse voltage Vr is C/sqrt(1 + Vr/PB).
    // The two node equations: Vd (1/Rd + s Cgd) = Vg (s Cgd - gm) and Vg (1/Rg + s(Cgs + Cgd)) - s Cgd Vd = Vin/Rg.
    [Theory]
    [InlineData(1_000)]
    [InlineData(30_000)]
    [InlineData(1_000_000)]
    public void MillerCapacitanceOfAJfetStage(double f)
    {
        const double Rg = 1e6, Rd = 1e3, Gm = 2.5e-3, Vgs = -1, Vds = 9 - (1.25e-3 * Rd);
        var c = Load("V1 in 0 DC -1 AC 1\nVDD vdd 0 9\nR1 in g 1Meg\nJ1 d g 0 JX\nRD vdd d 1k\n.model JX NJF(Beta=1.25m Vto=-2 CGS=10p CGD=5p PB=1)");
        var s = J * 2 * Math.PI * f;
        var cgs = 10e-12 / Math.Sqrt(1 - Vgs);
        var cgd = 5e-12 / Math.Sqrt(1 + Vds - Vgs);
        var drain = ((s * cgd) - Gm) / ((1 / Rd) + (s * cgd));
        var gate = (1 / Rg) / ((1 / Rg) + (s * (cgs + cgd)) - (s * cgd * drain));

        Near($"{f} Hz", gate * drain, Gain(c, "d", f), 1e-4);
    }

    // The equation in the header of models/triode-12ax7.cir, with its slopes from differences of 1 mV and 10 mV.
    // Without a cathode capacitor the gain is -mu Rp/(rp + Rp + (mu + 1) Rk).
    [Fact]
    public void TriodeStageFromTheModelEquation()
    {
        const double Vbb = 250, Rp = 100e3, Rk = 1.5e3;
        static double Plate(double vak, double vgk) =>
            Math.Pow(vak / 565 * Math.Log(1 + Math.Exp(565 * ((1.0 / 97) + (vgk / Math.Sqrt(6500 + (vak * vak)))))), 1.2) / 525;
        var model = File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "triode-12ax7.cir"));
        var c = Load(model + "V1 in 0 DC 0 AC 1\nVBB bb 0 250\nRP bb a 100k\nX1 a in kk T12AX7\nRK kk 0 1.5k");
        var ip = Bisect(0, Vbb / (Rp + Rk), i => i - Plate(Vbb - (i * (Rp + Rk)), -i * Rk));
        var (vak, vgk) = (Vbb - (ip * (Rp + Rk)), -ip * Rk);
        var gm = (Plate(vak, vgk + 1e-3) - Plate(vak, vgk - 1e-3)) / 2e-3;
        var rp = 2e-2 / (Plate(vak + 1e-2, vgk) - Plate(vak - 1e-2, vgk));
        var mu = gm * rp;

        Near("plate voltage", Vbb - (ip * Rp), Analyses.OperatingPoint(c).NodeVoltages["a"], 1e-3);
        Near("gain", -mu * Rp / (rp + Rp + ((mu + 1) * Rk)), Gain(c, "a", 1_000), 2e-3);
    }

    // ---- Transformer. M = k sqrt(L1 L2), I1 = Vin/(Rs + jwL1 + (wM)²/(jwL2 + Rl)), Vout = jwM I1 Rl/(jwL2 + Rl). ----

    [Theory]
    [InlineData(0.9999, 5)]
    [InlineData(0.9999, 1_000)]
    [InlineData(0.9, 1_000)]
    [InlineData(0.9, 20_000)]
    public void CoupledTransformerWithALoad(double k, double f)
    {
        const double L1 = 10, L2 = 40, Rs = 1e3, Rl = 47e3;
        var model = File.ReadAllText(Path.Combine(RepoPaths.Root, "models", "transformer.cir"));
        var c = Load(model + $"* ssp:input in\n* ssp:output out\nV1 in 0 AC 1\nRS in p 1k\nX1 p 0 out 0 transformer n=2 lp=10 k={k.ToString(CultureInfo.InvariantCulture)}\nRL out 0 47k");
        var w = 2 * Math.PI * f;
        var m = k * Math.Sqrt(L1 * L2);
        var secondary = (J * w * L2) + Rl;
        var zin = Rs + (J * w * L1) + (w * w * m * m / secondary);

        Near("gain", J * w * m / zin * Rl / secondary, Gain(c, "out", f), 1e-6);
        Near("input impedance", zin, Impedance(c, f).Input[0], 1e-6);
    }

    // ---- Noise ----

    [Fact]
    public void ThermalNoiseOfADivider()
    {
        var c = Load("* ssp:input in\n* ssp:output out\nV1 in 0 AC 1\nR1 in out 10k\nR2 out 0 47k");

        Near("sqrt(4kT R1||R2)", Math.Sqrt(FourKT * Parallel(10e3, 47e3)), Noise(c, 1_000), 1e-4);
    }

    // A capacitor across a resistor leaves kT/C in total, for each value of the resistor.
    [Theory]
    [InlineData("10k")]
    [InlineData("1Meg")]
    public void TotalNoiseOfAnRcIsKtOverC(string r)
    {
        var c = Load($"* ssp:input in\n* ssp:output out\nV1 in 0 AC 1\nR1 in out {r}\nC1 out 0 100p");
        var noise = Analyses.Noise(c, new DecadeSweep(0.1, 1e9, 50));

        var total = 0.0;
        for (var i = 1; i < noise.Density.Count; i++)
        {
            var (a, b) = (noise.Density[i - 1], noise.Density[i]);
            total += ((a * a) + (b * b)) / 2 * (noise.Frequencies[i] - noise.Frequencies[i - 1]);
        }

        Near("sqrt(kT/C)", Math.Sqrt(Boltzmann * Kelvin / 100e-12), Math.Sqrt(total), 1e-3);
    }

    // Shot noise 2qI in the diode resistance Vt/I.
    [Fact]
    public void ShotNoiseOfADiode()
    {
        const double I = 1e-3;
        var c = Load("* ssp:input out\n* ssp:output out\nI1 0 out DC 1m AC 1\nD1 out 0 DX\n.model DX D(IS=1e-14)");

        Near("sqrt(2qI) Vt/I", Math.Sqrt(2 * Charge * I) * Vt / I, Noise(c, 1_000), 1e-3);
    }

    // The collector gives 2q Ic, the base 2q Ib into Rs || rpi, and each resistor 4kT/R.
    [Fact]
    public void NoiseOfACommonEmitterStage()
    {
        const double Rs = 10e3, Rc = 4.7e3, Vb = 0.67;
        var c = Load("* ssp:input in\n* ssp:output out\nV1 in 0 DC 0.67 AC 1\nVCC vcc 0 9\nRS in b 10k\nQ1 out b 0 QX\nRC vcc out 4.7k\n.model QX NPN(IS=1e-14 BF=200)");
        var ic = Bisect(0, Vb / Rs * Beta, i => (i / Beta * Rs) + (Vt * Math.Log((i / Is) + 1)) - Vb);
        var gm = ic / Vt;
        var rb = Parallel(Rs, Beta / gm);

        var expected = Rc * Math.Sqrt((2 * Charge * ic) + (FourKT / Rc) + (gm * gm * rb * rb * ((2 * Charge * ic / Beta) + (FourKT / Rs))));
        Near("output density", expected, Noise(c, 1_000), 2e-3);
    }

    // The channel gives 4kT (2/3) gm.
    [Fact]
    public void ChannelNoiseOfAMosfet()
    {
        const double Rd = 1e3;
        var c = Load("* ssp:input in\n* ssp:output d\nV1 in 0 DC 3 AC 1\nVDD vdd 0 9\nM1 d in 0 0 MX\nRD vdd d 1k\n.model MX NMOS(LEVEL=1 VTO=2 KP=2.5m)");
        const double Gm = 2.5e-3;

        var expected = Rd * Math.Sqrt((FourKT * 2 / 3 * Gm) + (FourKT / Rd));
        Near("output density", expected, Noise(c, 1_000), 1e-3);
    }

    // ---- Helpers ----

    static LoadedCircuit Load(string body)
    {
        var loaded = NetlistLoader.Load("* known circuit\n" + body + "\n.END\n");
        Assert.True(loaded.Diagnostics.Count == 0, string.Join("\n", loaded.Diagnostics.Select(d => d.Message)));
        return loaded;
    }

    static Complex Gain(LoadedCircuit circuit, string node, double f)
    {
        var ac = Analyses.FrequencyResponse(circuit, new DecadeSweep(f, 10 * f, 1));
        return Complex.FromPolarCoordinates(Math.Pow(10, ac.MagnitudeDb[node][0] / 20), ac.PhaseDegrees[node][0] * Math.PI / 180);
    }

    static ZResult Impedance(LoadedCircuit circuit, double f) => Analyses.Impedance(circuit, new DecadeSweep(f, 10 * f, 1));

    static double Noise(LoadedCircuit circuit, double f)
    {
        var noise = Analyses.Noise(circuit, new DecadeSweep(f, 10 * f, 1));
        Assert.Empty(noise.Diagnostics);
        return noise.Density[0];
    }

    static double Parallel(double a, double b) => a * b / (a + b);

    static double Bisect(double low, double high, Func<double, double> rising)
    {
        for (var i = 0; i < 200; i++)
        {
            var middle = (low + high) / 2;
            (low, high) = rising(middle) < 0 ? (middle, high) : (low, middle);
        }

        return low;
    }

    void Near(string what, double expected, double actual, double tolerance) => Near(what, new Complex(expected, 0), new Complex(actual, 0), tolerance);

    // The error of a complex value is the length of the difference, so it covers the magnitude and the phase.
    void Near(string what, Complex expected, Complex actual, double tolerance)
    {
        var error = (actual - expected).Magnitude / expected.Magnitude;
        output.WriteLine($"{what}: expected {Text(expected)}, got {Text(actual)}, error {error:0.0E+0}");
        Assert.True(error <= tolerance, $"{what}: expected {Text(expected)}, got {Text(actual)}. The error is {error:0.0E+0} and the tolerance is {tolerance:0.0E+0}.");

        static string Text(Complex z) => string.Create(CultureInfo.InvariantCulture, $"{z.Magnitude:G6} at {z.Phase * 180 / Math.PI:0.00}°");
    }
}
