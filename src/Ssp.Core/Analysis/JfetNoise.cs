using System.Numerics;
using SpiceSharp.Behaviors;
using SpiceSharp.Components;
using SpiceSharp.Components.JFETs;
using SpiceSharp.Components.NoiseSources;
using SpiceSharp.Entities;
using SpiceSharp.Simulations;

namespace Ssp.Core.Analysis;

/// <summary>
/// The noise of a JFET. SpiceSharp 3.2.3 has a noise behavior for each other semiconductor, but not for a JFET.
/// Put one in the circuit for each JFET while a noise analysis runs.
/// </summary>
/// <remarks>
/// The channel gives 4kT (2/3) gm and KF Id^AF / f from drain to source. RD and RS give 4kT/R. These are the terms of the SPICE model.
/// </remarks>
sealed class JfetNoise(JFET jfet, ModelParameters model) : Entity("ssp:noise:" + jfet.Name)
{
    public override void CreateBehaviors(ISimulation simulation)
    {
        // NOTE: The indexer makes the behaviors of the JFET first if they are not there yet.
        var bias = simulation.EntityBehaviors[jfet.Name].OfType<Biasing>().First();
        simulation.EntityBehaviors.Add(new BehaviorContainer(Name) { new Sources(Name, jfet, model, bias, simulation) });
    }

    public override IEntity Clone() => new JfetNoise(jfet, model);

    sealed class Sources : Behavior, INoiseBehavior
    {
        readonly JFET jfet;
        readonly ModelParameters model;
        readonly Biasing bias;
        readonly INoiseSimulationState noise;
        readonly NoiseThermal channel;
        readonly NoiseGain flicker;
        readonly NoiseThermal drain;
        readonly NoiseThermal source;

        public Sources(string name, JFET jfet, ModelParameters model, Biasing bias, ISimulation simulation)
            : base(name)
        {
            (this.jfet, this.model, this.bias) = (jfet, model, bias);
            noise = simulation.GetState<INoiseSimulationState>();
            var state = simulation.GetState<IComplexSimulationState>();
            var d = state.GetSharedVariable(jfet.Nodes[0]);
            var s = state.GetSharedVariable(jfet.Nodes[2]);
            var innerDrain = Inner(state, "drain") ?? d;
            var innerSource = Inner(state, "source") ?? s;
            channel = new NoiseThermal("channel", innerDrain, innerSource);
            flicker = new NoiseGain("flicker", innerDrain, innerSource);
            drain = new NoiseThermal("rd", d, innerDrain);
            source = new NoiseThermal("rs", s, innerSource);
        }

        public double OutputNoiseDensity => All.Sum(n => n.OutputNoiseDensity);

        public double TotalOutputNoise => All.Sum(n => n.TotalOutputNoise);

        public double TotalInputNoise => All.Sum(n => n.TotalInputNoise);

        IEnumerable<NoiseSource> All => [channel, flicker, drain, source];

        // The node between a series resistance of the model and the channel. The engine makes it only if the resistance is more than 0.
        IVariable<Complex>? Inner(IComplexSimulationState state, string pin) => state.Map
            .Select(v => v.Key)
            .OfType<IVariable<Complex>>()
            .FirstOrDefault(v => v.Name.StartsWith(jfet.Name, StringComparison.Ordinal)
                && v.Name.Length == jfet.Name.Length + 1 + pin.Length
                && v.Name.EndsWith(pin, StringComparison.Ordinal));

        void INoiseSource.Initialize()
        {
            foreach (var n in All)
            {
                n.Initialize();
            }
        }

        void INoiseBehavior.Load()
        {
        }

        void INoiseBehavior.Compute()
        {
            var parameters = jfet.Parameters;
            var kelvin = parameters.Temperature.Value;
            var size = parameters.Area * parameters.ParallelMultiplier;
            channel.Compute(2.0 / 3.0 * Math.Abs(bias.Gm) * parameters.ParallelMultiplier, kelvin);
            flicker.Compute(model.FnCoefficient * Math.Pow(Math.Max(Math.Abs(bias.Cd), 1e-38), model.FnExponent)
                * parameters.ParallelMultiplier / noise.Point.Value.Frequency);
            drain.Compute(model.DrainConductance * size, kelvin);
            source.Compute(model.SourceConductance * size, kelvin);
        }
    }
}
