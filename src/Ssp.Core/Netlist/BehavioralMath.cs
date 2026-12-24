using System.Numerics;
using SpiceSharp;
using SpiceSharp.Components.BehavioralSources;
using SpiceSharpBehavioral;
using SpiceSharpBehavioral.Builders.Functions;
using SpiceSharpBehavioral.Parsers.Nodes;

namespace Ssp.Core.Netlist;

/// <summary>
/// Corrects the derivatives of the behavioral expressions of SpiceSharpBehavioral 3.2.0. The solver and the small-signal analyses use them.
/// </summary>
/// <remarks>
/// The package has these faults:
/// <list type="bullet">
/// <item>x/y and x%y give a wrong derivative to a node that is only in y.</item>
/// <item>hypot gives half the derivative. pwrs gives the wrong sign below 0. pwr and pwrs with a node in the exponent give NaN below 0.</item>
/// <item>The code it makes for the small-signal analyses is not valid for sgn, thus also for the derivative of abs and pwr, and for a branch that is long.</item>
/// </list>
/// <see cref="Correct"/> puts x/y and x%y in functions of this class, which have a correct derivative rule. It puts the full expression in
/// <see cref="Whole"/>. The rule of that function keeps each derivative in <see cref="Whole"/>, so the small-signal analyses
/// run the same compiled derivative as the operating point.
/// The package also has no asinh, acosh, cbrt, buf, inv and int. This class adds them with the definitions of the LTspice manual.
/// </remarks>
internal static class BehavioralMath
{
    // NOTE: a netlist cannot write a name with a colon, so these names do not hide a function of a user.
    const string Whole = "ssp:whole";
    const string Quotient = "ssp:quotient";
    const string Remainder = "ssp:remainder";

    // NOTE: acosh is the real part, and buf and inv compare with 0.5, as in LTspice. cbrt, buf, inv and int agree with the value of a part.
    static readonly Dictionary<string, Func<double, double>> Added = new(StringComparer.OrdinalIgnoreCase)
    {
        ["asinh"] = Math.Asinh,
        ["acosh"] = x => x > 1 ? Math.Acosh(x) : 0,
        ["cbrt"] = Math.Cbrt,
        ["buf"] = x => x > 0.5 ? 1 : 0,
        ["inv"] = x => x > 0.5 ? 0 : 1,
        ["int"] = Math.Truncate,
    };

    // NOTE: the engine reads the rules from a static property and has no hook for each circuit. Set a copy, because another
    // thread can read the old one.
    static BehavioralMath() => DerivativesHelper.Defaults =
        new Dictionary<string, FunctionRule>(DerivativesHelper.Defaults, DerivativesHelper.Defaults.Comparer)
        {
            [Whole] = (f, d) => d[0] is null ? null : Node.Function(Whole, d[0]),
            [Quotient] = (f, d) => Sum(d[0], d[1] is null ? null : -(d[1] * f)) is { } n ? Node.Divide(n, f.Arguments[1]) : null,
            // x%y = x - y*trunc(x/y), so the derivative to y is -trunc(x/y) = (x%y - x)/y.
            [Remainder] = (f, d) => Sum(d[0], d[1] is null ? null : d[1] * Node.Divide(f - f.Arguments[0], f.Arguments[1])),
            ["hypot"] = (f, d) => Sum(d[0] is null ? null : f.Arguments[0] * d[0], d[1] is null ? null : f.Arguments[1] * d[1]) is { } n ? Node.Divide(n, f) : null,
            // pwr(x,y) = |x|^y and pwrs(x,y) = sgn(x)*|x|^y.
            ["pwr"] = (f, d) => Power(f, d, "pwrs"),
            ["pwrs"] = (f, d) => Power(f, d, "pwr"),
            ["asinh"] = (f, d) => d[0] is null ? null : Node.Divide(d[0], Node.Function("sqrt", 1.0 + f.Arguments[0] * f.Arguments[0])),
            // The value is 0 up to 1, thus the derivative is 0 there also.
            ["acosh"] = (f, d) => d[0] is null ? null : Node.Conditional(
                Node.GreaterThan(f.Arguments[0], 1.0), Node.Divide(d[0], Node.Function("sqrt", f.Arguments[0] * f.Arguments[0] - 1.0)), 0.0),
            ["cbrt"] = (f, d) => d[0] is null ? null : Node.Divide(d[0], 3.0 * f * f),
            // The value of these is constant between the steps.
            ["buf"] = (_, _) => null,
            ["inv"] = (_, _) => null,
            ["int"] = (_, _) => null,
        };

    /// <summary>Corrects the expression of each behavioral part of the circuit.</summary>
    public static void Correct(Circuit circuit)
    {
        foreach (var parameters in circuit.OfType<BehavioralComponent>().Select(c => c.Parameters))
        {
            var parse = parameters.ParseAction;
            parameters.ParseAction = expression => Node.Function(Whole, Rewrite(parse(expression)));
            parameters.RealBuilderCreated += (_, e) => e.Builder.FunctionFound += Emit;
            parameters.ComplexBuilderCreated += (_, e) => e.Builder.FunctionFound += (_, found) => EmitReal(parameters, e, found);
        }
    }

    static Node? Sum(Node? a, Node? b) => a is null ? b : b is null ? a : a + b;

    static Node? Power(FunctionNode f, IReadOnlyList<Node> d, string other)
    {
        var (x, y) = (f.Arguments[0], f.Arguments[1]);
        return Sum(
            d[0] is null ? null : y * Node.Function(other, x, y - 1.0) * d[0],
            d[1] is null ? null : f * Node.Function("log", Node.Function("abs", x)) * d[1]);
    }

    static Node Rewrite(Node node) => node switch
    {
        BinaryOperatorNode { NodeType: NodeTypes.Divide } b when !IsConstant(b.Right) => Node.Function(Quotient, Rewrite(b.Left), Rewrite(b.Right)),
        BinaryOperatorNode { NodeType: NodeTypes.Modulo } b when !IsConstant(b.Right) => Node.Function(Remainder, Rewrite(b.Left), Rewrite(b.Right)),
        BinaryOperatorNode b => Binary(b.NodeType, Rewrite(b.Left), Rewrite(b.Right)),
        UnaryOperatorNode u => Unary(u.NodeType, Rewrite(u.Argument)),
        TernaryOperatorNode t => Node.Conditional(Rewrite(t.Condition), Rewrite(t.IfTrue), Rewrite(t.IfFalse)),
        FunctionNode f => Node.Function(f.Name, f.Arguments.Select(Rewrite).ToArray()),
        _ => node,
    };

    static bool IsConstant(Node node) => node.Properties.HasFlag(NodeProperties.Constant);

    static Node Binary(NodeTypes type, Node left, Node right) => type switch
    {
        NodeTypes.Add => Node.Add(left, right),
        NodeTypes.Subtract => Node.Subtract(left, right),
        NodeTypes.Multiply => Node.Multiply(left, right),
        NodeTypes.Divide => Node.Divide(left, right),
        NodeTypes.Modulo => Node.Modulo(left, right),
        NodeTypes.And => Node.And(left, right),
        NodeTypes.Or => Node.Or(left, right),
        NodeTypes.Xor => Node.Xor(left, right),
        NodeTypes.Equals => Node.Equals(left, right),
        NodeTypes.NotEquals => Node.NotEquals(left, right),
        NodeTypes.LessThan => Node.LessThan(left, right),
        NodeTypes.GreaterThan => Node.GreaterThan(left, right),
        NodeTypes.LessThanOrEqual => Node.LessThanOrEqual(left, right),
        NodeTypes.GreaterThanOrEqual => Node.GreaterThanOrEqual(left, right),
        NodeTypes.Pow => Node.Power(left, right),
        _ => throw new NotSupportedException($"Unknown operator {type}."),
    };

    static Node Unary(NodeTypes type, Node argument) => type switch
    {
        NodeTypes.Plus => Node.Plus(argument),
        NodeTypes.Minus => Node.Minus(argument),
        NodeTypes.Not => Node.Not(argument),
        _ => throw new NotSupportedException($"Unknown operator {type}."),
    };

    // Writes the functions of this class with the operators of the engine, so the values and the guard for y = 0 do not change.
    static void Emit(object? sender, FunctionFoundEventArgs<double> found)
    {
        var arguments = found.Function.Arguments;
        if (Added.TryGetValue(found.Function.Name, out var function))
        {
            found.ILState.Call(function, arguments);
            found.Created = true;
            return;
        }

        Node? node = found.Function.Name switch
        {
            Whole => arguments[0],
            Quotient => Node.Divide(arguments[0], arguments[1]),
            Remainder => Node.Modulo(arguments[0], arguments[1]),
            _ => null,
        };
        if (node is not null)
        {
            found.ILState.Push(node);
            found.Created = true;
        }
    }

    // A small-signal analysis evaluates the derivatives only at the operating point, where each variable is real.
    // Compile the derivative as the operating point does, and call the result from the code of the engine.
    static void EmitReal(Parameters parameters, BuilderCreatedEventArgs<Complex> created, FunctionFoundEventArgs<Complex> found)
    {
        if (found.Function.Name != Whole)
        {
            return;
        }

        var builder = new RealFunctionBuilder();
        parameters.RegisterBuilder(created.Context, builder);
        builder.VariableFound += (_, e) =>
        {
            if (e.Variable is null)
            {
                var value = created.Builder.Build(e.Node);
                e.Variable = new FuncVariable<double>(e.Node.Name, () => value().Real, null);
            }
        };
        var real = builder.Build(found.Function.Arguments[0]);
        found.ILState.Call(() => new Complex(real(), 0));
        found.Created = true;
    }
}
