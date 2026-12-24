using SpiceSharp.Simulations.Biasing;
using SpiceSharp.Simulations.Variables;
using SpiceSharp.Validation;
using Ssp.Core.Netlist;

namespace Ssp.Core.Diagnostics;

static class EngineRules
{
    /// <summary>Applies every part to the engine rules, as the engine does before a solve, and returns the violations of one rule.</summary>
    public static IEnumerable<IRuleViolation> Collect<TRule>(LoadedCircuit circuit) where TRule : SpiceSharp.Validation.IRule
    {
        var rules = new Rules(new VariableFactory(), StringComparer.Ordinal);
        foreach (var entity in circuit.Circuit)
        {
            (entity as IRuleSubject)?.Apply(rules);
        }

        // NOTE: #459: the engine stops a solve on the count of a rule, not on its list. The floating node rule can list a node that a
        // later part grounds, as in a stage with a triode as the first part. Its count is then not positive, and the circuit solves.
        return rules.GetRules<TRule>().Where(r => r.ViolationCount > 0).SelectMany(r => r.Violations);
    }
}
