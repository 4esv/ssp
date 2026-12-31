using System.Numerics;
using SpiceSharp;
using SpiceSharp.Components;
using SpiceSharp.Entities;
using SpiceSharp.ParameterSets;
using SpiceSharp.Simulations;
using SpiceSharp.Simulations.IntegrationMethods;
using Ssp.Core.Audio;
using Ssp.Core.Netlist;

namespace Ssp.Core.Analysis;

public static class Analyses
{
    /// <summary>Computes the DC operating point of a loaded circuit.</summary>
    public static OpResult OperatingPoint(LoadedCircuit circuit, Action<BiasingParameters>? configure = null)
    {
        var op = new OP("op");
        if (configure is not null)
        {
            configure(op.BiasingParameters);
        }

        var nodeExports = circuit.NodeNames.ToDictionary(n => n, n => new RealVoltageExport(op, n), StringComparer.Ordinal);
        var sourceExports = new Dictionary<string, RealPropertyExport>(StringComparer.Ordinal);
        var powerExports = new Dictionary<string, RealPropertyExport>(StringComparer.Ordinal);
        var mosfetExports = new Dictionary<string, RealPropertyExport[]>(StringComparer.Ordinal);
        var jfets = new List<JFET>();
        foreach (var entity in circuit.Circuit)
        {
            if (entity is not IComponent)
            {
                continue;
            }

            if (entity is Mosfet1 or Mosfet2 or Mosfet3)
            {
                mosfetExports[entity.Name] = MosfetPowerExports(op, entity.Name);
            }
            else if (entity is JFET jfet)
            {
                jfets.Add(jfet);
            }
            else
            {
                powerExports[entity.Name] = new RealPropertyExport(op, entity.Name, "p");
            }

            if (entity is VoltageSource)
            {
                sourceExports[entity.Name] = new RealPropertyExport(op, entity.Name, "i");
            }
        }

        // NOTE: The "p" of a source is the power that it delivers, and the "p" of a PNP has the wrong sign (#522).
        // Change both, so each value is the power that the part takes and the values add to 0.
        var opposite = circuit.Circuit
            .Where(e => e is VoltageSource or CurrentSource
                or VoltageControlledVoltageSource or VoltageControlledCurrentSource
                or CurrentControlledVoltageSource or CurrentControlledCurrentSource
                or BehavioralVoltageSource or BehavioralCurrentSource
                || (e is BipolarJunctionTransistor { Model: { } model } && circuit.Circuit.TryGetEntity(model, out var m)
                    && m is BipolarJunctionTransistorModel { Parameters.BipolarType: < 0 }))
            .Select(e => e.Name)
            .ToHashSet(StringComparer.Ordinal);
        var diodes = circuit.Circuit.OfType<Diode>().ToList();

        var voltages = new Dictionary<string, double>(StringComparer.Ordinal);
        var currents = new Dictionary<string, double>(StringComparer.Ordinal);
        var powers = new Dictionary<string, double>(StringComparer.Ordinal);

        // Exports are valid only while the simulation yields, so copy the values inside the loop.
        foreach (var _ in op.Run(circuit.Circuit))
        {
            foreach (var (name, export) in nodeExports)
            {
                voltages[name] = export.Value;
            }

            foreach (var (name, export) in sourceExports)
            {
                currents[name] = export.Value;
            }

            foreach (var (name, export) in powerExports)
            {
                powers[name] = opposite.Contains(name) ? 0.0 - export.Value : export.Value;
            }

            // NOTE: The "p" of a diode leaves out its series resistance RS (#522).
            foreach (var d in diodes)
            {
                var current = op.EntityBehaviors[d.Name].OfType<SpiceSharp.Components.Diodes.Biasing>().First().Current;
                powers[d.Name] = (voltages[d.Nodes[0]] - voltages[d.Nodes[1]]) * current;
            }

            foreach (var (name, exports) in mosfetExports)
            {
                powers[name] = MosfetPower(exports);
            }

            foreach (var jfet in jfets)
            {
                powers[jfet.Name] = JfetPower(op, circuit, jfet);
            }
        }

        return new OpResult(voltages, currents, powers);
    }

    // NOTE: SpiceSharp gives a MOSFET no "p" property, so a "p" export reads 0. The power is the sum of the terminal
    // voltages times the currents into the terminals. The gate takes no DC current. In the SpiceSharp terms (all in the
    // channel-polarity frame, so the products hold for N and P channel): into the drain id, into the bulk ibs + ibd,
    // and the source takes the rest. With the source as reference: p = vds * id + vbs * (ibs + ibd).
    static RealPropertyExport[] MosfetPowerExports(OP op, string name) =>
        new[] { "vds", "id", "vbs", "ibs", "ibd" }.Select(p => new RealPropertyExport(op, name, p)).ToArray();

    static double MosfetPower(RealPropertyExport[] e) => e[0].Value * e[1].Value + e[2].Value * (e[3].Value + e[4].Value);

    // NOTE: SpiceSharp gives a JFET no "p" property, so a "p" export reads 0. The values of the behavior are in the channel-polarity
    // frame, so the products hold for N and P channel. The source takes the drain and the gate current. The behavior gives the
    // currents of one device, and RD and RS of the model are for an area of 1.
    static double JfetPower(OP op, LoadedCircuit circuit, JFET jfet)
    {
        var j = op.EntityBehaviors[jfet.Name].OfType<SpiceSharp.Components.JFETs.Biasing>().First();
        var (area, count) = (jfet.Parameters.Area, jfet.Parameters.ParallelMultiplier);
        var channel = ((j.Vgs - j.Vgd) * j.Cd) + (j.Vgs * j.Cg);
        var model = jfet.Model is { } name && circuit.Circuit.TryGetEntity(name, out var entity) ? (entity as JFETModel)?.Parameters : null;
        var series = model is null ? 0 : ((j.Cd * j.Cd * model.DrainResistance) + ((j.Cd + j.Cg) * (j.Cd + j.Cg) * model.SourceResistance)) / area;
        return count * (channel + series);
    }

    /// <summary>
    /// Computes the small-signal frequency response of a loaded circuit.
    /// If no source has an AC magnitude, the input source gets 1 V AC for this analysis. The input is the source on the
    /// <c>ssp:input</c> node, or the first voltage source.
    /// </summary>
    public static AcResult FrequencyResponse(LoadedCircuit circuit, DecadeSweep sweep)
    {
        var frequencies = sweep.Frequencies();
        var driven = circuit.Circuit.OfType<VoltageSource>().Any(v => v.Parameters.AcMagnitude != 0)
            || circuit.Circuit.OfType<CurrentSource>().Any(i => i.Parameters.AcMagnitude != 0);
        var input = driven ? null : InputSource(circuit);
        input?.Parameters.AcMagnitude = 1.0;
        try
        {
            return FrequencyResponse(circuit, frequencies);
        }
        finally
        {
            input?.Parameters.AcMagnitude = 0.0;
        }
    }

    static AcResult FrequencyResponse(LoadedCircuit circuit, IReadOnlyList<double> frequencies)
    {

        var magnitude = circuit.NodeNames.ToDictionary(n => n, _ => new List<double>(frequencies.Count), StringComparer.Ordinal);
        var phase = circuit.NodeNames.ToDictionary(n => n, _ => new List<double>(frequencies.Count), StringComparer.Ordinal);
        var output = circuit.Directives.Output ?? "out";
        var points = new SortedList<double, double>();
        ResponseShape? shape = null;

        // NOTE: The engine asks for one frequency at a time, so the search for the peak and the corners can use the points so far.
        // Keep the frequency that the search asks for, because the engine rounds it.
        var hz = 0.0;
        IEnumerable<double> Points()
        {
            var search = magnitude.ContainsKey(output) ? ResponseShape.Search(points, s => shape = s) : [];
            foreach (var next in frequencies.Concat(search))
            {
                yield return hz = next;
            }
        }

        var ac = new AC("ac", Points());
        var exports = circuit.NodeNames.ToDictionary(n => n, n => new ComplexVoltageExport(ac, n), StringComparer.Ordinal);

        // Exports are valid only while the simulation yields, so copy the values inside the loop.
        var count = 0;
        foreach (var _ in ac.Run(circuit.Circuit, AC.ExportSmallSignal))
        {
            if (count++ >= frequencies.Count)
            {
                points[hz] = Math.Max(Db(exports[output].Value), ResponseShape.FloorDb);
                continue;
            }

            foreach (var (name, export) in exports)
            {
                var value = export.Value;
                magnitude[name].Add(Db(value));
                phase[name].Add(value.Phase * 180.0 / Math.PI);
            }

            if (magnitude.TryGetValue(output, out var series))
            {
                points[hz] = Math.Max(series[^1], ResponseShape.FloorDb);
            }
        }

        return new AcResult(
            frequencies,
            magnitude.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<double>)kv.Value, StringComparer.Ordinal),
            phase.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<double>)kv.Value, StringComparer.Ordinal)) { Shape = shape };

        static double Db(Complex value) => 20.0 * Math.Log10(value.Magnitude);
    }

    /// <summary>
    /// Computes input and output impedance from 10 Hz to 100 kHz, 10 points in each decade.
    /// </summary>
    public static ZResult Impedance(LoadedCircuit circuit) => Impedance(circuit, new DecadeSweep(10, 100_000, 10));

    /// <summary>
    /// Computes input and output impedance over a sweep.
    /// Input impedance is V/I at the input source. The input is the source on the <c>ssp:input</c> node, or the first voltage source.
    /// Output impedance is the voltage at the output node for 1 A of AC current, with the input source set to zero.
    /// The output node is the <c>ssp:output</c> node, or <c>out</c>. The circuit is the same afterwards.
    /// If the circuit has no voltage source or no output node, the result has a diagnostic and no points.
    /// </summary>
    public static ZResult Impedance(LoadedCircuit circuit, DecadeSweep sweep)
    {
        var frequencies = sweep.Frequencies();
        var sources = circuit.Circuit.OfType<VoltageSource>().ToList();
        if (InputSource(circuit) is not { } input)
        {
            return new ZResult([], [], [], [new Diagnostic(Severity.Warning, "Impedance needs a voltage source as the input.", null)]);
        }
        var outNode = circuit.Directives.Output ?? "out";
        if (!circuit.NodeNames.Contains(outNode, StringComparer.Ordinal))
        {
            return new ZResult([], [], [], [new Diagnostic(Severity.Warning, $"Impedance needs the output node '{outNode}' in the circuit.", null)]);
        }

        var saved = sources.ToDictionary(v => v, v => v.Parameters.AcMagnitude);
        var zin = new List<Complex>(frequencies.Count);
        var zout = new List<Complex>(frequencies.Count);
        try
        {
            foreach (var v in sources)
            {
                v.Parameters.AcMagnitude = 0.0;
            }

            input.Parameters.AcMagnitude = 1.0;
            var acIn = new AC("zin", frequencies);
            var current = new ComplexPropertyExport(acIn, input.Name, "i");
            var inVoltage = new ComplexVoltageExport(acIn, input.Nodes[0], input.Nodes[1]);
            foreach (var _ in acIn.Run(circuit.Circuit, AC.ExportSmallSignal))
            {
                // SPICE sign: the source current is positive into the positive pin, so the load current is its negative.
                zin.Add(inVoltage.Value / -current.Value);
            }

            input.Parameters.AcMagnitude = 0.0;
            var probe = new CurrentSource("I_ssp_zout");
            probe.Connect("0", outNode);
            probe.Parameters.DcValue = 0.0;
            probe.Parameters.AcMagnitude = 1.0;
            circuit.Circuit.Add(probe);
            try
            {
                var acOut = new AC("zout", frequencies);
                var outVoltage = new ComplexVoltageExport(acOut, outNode);
                foreach (var _ in acOut.Run(circuit.Circuit, AC.ExportSmallSignal))
                {
                    zout.Add(outVoltage.Value);
                }
            }
            finally
            {
                circuit.Circuit.Remove(probe);
            }
        }
        finally
        {
            foreach (var (v, magnitude) in saved)
            {
                v.Parameters.AcMagnitude = magnitude;
            }
        }

        return new ZResult(frequencies, zin, zout, []);
    }

    /// <summary>The voltage source with a pin on the <c>ssp:input</c> node, the plus pin first. If there is none, the first voltage source.</summary>
    static VoltageSource? InputSource(LoadedCircuit circuit)
    {
        var sources = circuit.Circuit.OfType<VoltageSource>().ToList();
        return circuit.Directives.Input is { } node
            ? sources.FirstOrDefault(v => string.Equals(v.Nodes[0], node, StringComparison.Ordinal))
                ?? sources.FirstOrDefault(v => string.Equals(v.Nodes[1], node, StringComparison.Ordinal))
                ?? sources.FirstOrDefault()
            : sources.FirstOrDefault();
    }

    /// <summary>
    /// Computes the output noise density from 10 Hz to 100 kHz, 10 points in each decade.
    /// </summary>
    public static NoiseResult Noise(LoadedCircuit circuit) => Noise(circuit, new DecadeSweep(10, 100_000, 10));

    /// <summary>
    /// Computes the output noise density over a sweep.
    /// The input is the independent source on the <c>ssp:input</c> node. The output is the <c>ssp:output</c> node, or <c>out</c>, relative to ground.
    /// If the input or the output is not in the circuit, the result has a diagnostic and no points.
    /// </summary>
    public static NoiseResult Noise(LoadedCircuit circuit, DecadeSweep sweep)
    {
        if (circuit.Directives.Input is not { } inNode)
        {
            return Skip("Noise needs an ssp:input directive.");
        }

        var input = circuit.Circuit
            .Where(e => e is VoltageSource or CurrentSource)
            .Cast<IComponent>()
            .FirstOrDefault(c => c.Nodes.Contains(inNode, StringComparer.Ordinal));
        if (input is null)
        {
            return Skip($"Noise needs a voltage or current source on the ssp:input node '{inNode}'.");
        }

        var outNode = circuit.Directives.Output ?? "out";
        if (!circuit.NodeNames.Contains(outNode, StringComparer.Ordinal))
        {
            return Skip($"Noise needs the output node '{outNode}' in the circuit.");
        }

        var frequencies = sweep.Frequencies();
        var noise = new Noise("noise", input.Name, outNode, "0", frequencies);
        var export = new OutputNoiseDensityExport(noise);
        var density = new List<double>(frequencies.Count);
        var jfets = circuit.Circuit.OfType<JFET>()
            .Where(j => j.Model is not null && circuit.Circuit.TryGetEntity(j.Model, out var m) && m is JFETModel)
            .Select(j => new JfetNoise(j, ((JFETModel)circuit.Circuit[j.Model]).Parameters))
            .ToList();
        try
        {
            foreach (var jfet in jfets)
            {
                circuit.Circuit.Add(jfet);
            }

            // Exports are valid only while the simulation yields, so copy the values inside the loop.
            foreach (var _ in noise.Run(circuit.Circuit, SpiceSharp.Simulations.Noise.ExportNoise))
            {
                // NOTE: The engine gives the density in V²/Hz.
                density.Add(Math.Sqrt(export.Value));
            }
        }
        finally
        {
            foreach (var jfet in jfets)
            {
                circuit.Circuit.Remove(jfet);
            }
        }

        return new NoiseResult(frequencies, density, []);

        static NoiseResult Skip(string message) => new([], [], [new Diagnostic(Severity.Warning, message, null)]);
    }

    /// <summary>
    /// Renders an input signal through a circuit and returns the output samples, one for each input sample.
    /// The input drives the <c>ssp:input</c> node through a piecewise-linear source.
    /// The output is the voltage at the <c>ssp:output</c> node, or <c>out</c>.
    /// The solver uses fixed trapezoidal steps of 1 / (fs * oversample). If a fixed step does not converge, the render starts
    /// again with variable trapezoidal steps of at most half that size. The variable steps land on each fixed step time.
    /// With <paramref name="oversample"/> above 1, a low-pass filter makes the input samples between the given ones, and the
    /// same filter removes the output above fs / 2 before the output drops to fs. So far fewer harmonics of a clipper fold back.
    /// The circuit is the same afterwards.
    /// <paramref name="progress"/> gets the number of output samples done, about ten times for each second of audio.
    /// A render with variable steps starts again from 0. <paramref name="statistics"/>, if given, gets the solver work.
    /// If <paramref name="variableSteps"/> is true, the render does not try fixed steps. A caller that saw a render of the
    /// same circuit use variable steps can skip the fixed attempt that does not converge.
    /// </summary>
    /// <exception cref="InvalidOperationException">The variable steps also do not converge. The message gives the time
    /// and the node that changes most in the last iteration.</exception>
    public static double[] Render(LoadedCircuit circuit, double[] input, int fs, int oversample, Action<int>? progress = null, RenderStatistics? statistics = null, bool variableSteps = false)
    {
        if (fs <= 0 || oversample < 1)
        {
            throw new ArgumentException("Render needs fs > 0 and oversample >= 1.");
        }

        if (input.Length == 0)
        {
            return [];
        }

        var inNode = circuit.Directives.Input
            ?? throw new InvalidOperationException("Render needs an ssp:input node.");
        var outNode = circuit.Directives.Output ?? "out";
        if (!circuit.NodeNames.Contains(outNode, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"The output node '{outNode}' is not in the circuit.");
        }

        var rate = (double)fs * oversample;
        var drive = Resampling.Up(input, oversample);
        var points = new double[2 * Math.Max(drive.Length, 2)];
        for (var i = 0; i < points.Length / 2; i++)
        {
            points[2 * i] = i / rate;
            points[(2 * i) + 1] = drive[Math.Min(i, drive.Length - 1)];
        }

        var sources = circuit.Circuit.OfType<VoltageSource>().ToList();
        var existing = sources.FirstOrDefault(v => string.Equals(v.Nodes[0], inNode, StringComparison.Ordinal)
                && string.Equals(v.Nodes[1], "0", StringComparison.Ordinal));
        // NOTE: A source drawn with its plus on ground has Nodes[0] = 0. It drives the input node with the input negated (#216).
        var reversed = existing is null
            ? sources.FirstOrDefault(v => string.Equals(v.Nodes[0], "0", StringComparison.Ordinal)
                && string.Equals(v.Nodes[1], inNode, StringComparison.Ordinal))
            : null;
        existing ??= reversed;
        if (reversed is not null)
        {
            for (var i = 1; i < points.Length; i += 2)
            {
                points[i] = -points[i];
            }
        }

        var pwl = new Pwl();
        pwl.SetPoints(points);

        var source = existing ?? new VoltageSource("V_ssp_render", inNode, "0", 0.0);
        var saved = source.Parameters.Waveform;
        var step = 1.0 / rate;
        var stop = (drive.Length - 1) * step;
        Action<int>? samplesDone = progress is null ? null : done => progress((done + oversample - 1) / oversample);
        try
        {
            source.Parameters.Waveform = pwl;
            if (existing is null)
            {
                circuit.Circuit.Add(source);
            }

            if (!variableSteps)
            {
                try
                {
                    var fixedSteps = new FixedTrapezoidal { Step = step, StopTime = stop };
                    return Resampling.Down(Sample(circuit, fixedSteps, outNode, drive.Length, rate, samplesDone, statistics), oversample);
                }
                catch (TimestepTooSmallException)
                {
                    // NOTE: A loud transient into a saturating op-amp model needs steps near 1e-10 s for one sample (#210).
                    // The fixed method cannot make the step smaller, so the variable method renders the full input again.
                }
            }

            // PERF: The Pwl sets a breakpoint at each sample, and the engine cuts the step after a breakpoint to a tenth.
            // That is 4.6 steps for each sample (#219). The ramp has no breakpoints, and the method lands on each sample.
            statistics?.VariableSteps = true;
            var values = new double[points.Length / 2];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = points[(2 * i) + 1];
            }

            source.Parameters.Waveform = new SampledRamp(values, rate);
            var method = new SampleTrapezoidal(step) { StopTime = stop, MaxStep = step / 2, InitialStep = step / 2 };
            return Resampling.Down(Sample(circuit, method, outNode, drive.Length, rate, samplesDone, statistics), oversample);
        }
        finally
        {
            source.Parameters.Waveform = saved;
            if (existing is null)
            {
                circuit.Circuit.Remove(source);
            }
        }
    }

    // Streams the accepted time points and keeps the output at each sample time i / fs, interpolated between the two
    // time points around it. A time point within 1e-6 of a sample period from a sample time is that sample.
    private static double[] Sample(LoadedCircuit circuit, TimeParameters method, string outNode, int count, double fs, Action<int>? progress, RenderStatistics? statistics)
    {
        var tran = new Transient("render", method);
        if (method is SampleTrapezoidal)
        {
            // PERF: A relative tolerance of 1e-2, not 1e-3, takes 10 % fewer Newton iterations on the drawn fuzz chain, and the
            // output moves by -60.6 dBFS RMS (#219). The step count does not change.
            tran.BiasingParameters.RelativeTolerance = 1e-2;
        }

        var voltage = new RealVoltageExport(tran, outNode);
        var output = new double[count];
        var written = 0;
        var reported = 0;
        var tenth = Math.Max(1, (int)(fs / 10));
        double lastTime = 0, lastValue = 0;
        IBiasingSimulationState? state = null;
        try
        {
            foreach (var _ in tran.Run(circuit.Circuit, Transient.ExportTransient))
            {
                state ??= tran.GetState<IBiasingSimulationState>();
                if (statistics is not null)
                {
                    statistics.Steps++;
                }
                var time = tran.Time;
                var value = voltage.Value;
                while (written < count)
                {
                    var target = (double)written / fs;
                    if (Math.Abs(time - target) * fs < 1e-6)
                    {
                        output[written++] = value;
                    }
                    else if (target < time && written > 0)
                    {
                        output[written++] = lastValue + ((value - lastValue) * (target - lastTime) / (time - lastTime));
                    }
                    else
                    {
                        break;
                    }
                }

                if (progress is not null && written / tenth != reported / tenth)
                {
                    progress(written);
                }

                reported = written;
                lastTime = time;
                lastValue = value;
            }
        }
        catch (TimestepTooSmallException e) when (method is not FixedTrapezoidal)
        {
            throw new InvalidOperationException(
                $"The render stops at t = {e.Time:0.000000} s: the solver does not converge with a step of {e.Timestep:G3} s. "
                + $"The node that changes most in the last iteration is {LargestChange(state)}.", e);
        }
        finally
        {
            statistics?.Iterations += tran.Statistics.TransientIterations;
        }

        if (written != count)
        {
            throw new InvalidOperationException($"The solver gave {written} of {count} output samples.");
        }

        return output;
    }

    private static string LargestChange(IBiasingSimulationState? state)
    {
        if (state is null)
        {
            return "not known";
        }

        var name = "not known";
        var largest = -1.0;
        foreach (var (variable, index) in state.Map)
        {
            var change = Math.Abs(state.Solution[index] - state.OldSolution[index]);
            if (index > 0 && change > largest)
            {
                largest = change;
                name = $"{variable.Name}, by {change:G3}";
            }
        }

        return name;
    }

    // The input as a line through the samples, like a Pwl with a point at each sample, but with no breakpoints.
    private sealed class SampledRamp(double[] values, double fs) : ParameterSet<IWaveformDescription>, IWaveformDescription
    {
        public IWaveform Create(IBindingContext context)
        {
            IIntegrationMethod? method = null;
            context?.TryGetState(out method);
            return new Instance(values, fs, method);
        }

        private sealed class Instance(double[] values, double fs, IIntegrationMethod? method) : IWaveform
        {
            public double Value { get; private set; } = values[0];

            public void Probe()
            {
                var x = (method?.Time ?? 0.0) * fs;
                var i = (int)Math.Floor(x);
                Value = i < 0 ? values[0]
                    : i >= values.Length - 1 ? values[^1]
                    : values[i] + ((values[i + 1] - values[i]) * (x - i));
            }

            public void Accept()
            {
            }
        }
    }

    // Variable trapezoidal steps that do not step over a sample time, so each sample is a solver time point.
    // Unlike a breakpoint, a sample time does not cut the next step or the integration order.
    private sealed class SampleTrapezoidal(double period) : Trapezoidal
    {
        // The part of a sample period below which the integration is of order 1.
        // NOTE: The current of a capacitor is its charge difference divided by the step. In a very small step the rounding of the
        // charge gives a current error above the solver tolerance. Order 2 keeps that error from step to step, so no larger step
        // converges and the render stays on the smallest step. Order 1 drops the error at each step.
        const double SmallStep = 1e-6;

        public override IIntegrationMethod Create(IBiasingSimulationState state) => new SampleInstance(this, state, period);

        private sealed class SampleInstance(Trapezoidal parameters, IBiasingSimulationState state, double period) : Instance(parameters, state)
        {
            public override void Prepare()
            {
                base.Prepare();
                if (Delta < SmallStep * period)
                {
                    Order = 1;
                }

                var k = Math.Round(BaseTime / period);
                var next = Math.Abs(BaseTime - (k * period)) <= 1e-9 * period ? (k + 1) * period : Math.Ceiling(BaseTime / period) * period;
                if (BaseTime + Delta > next)
                {
                    Delta = next - BaseTime;
                    States.Value.Delta = Delta;
                }
            }
        }
    }
}
