using System.Globalization;
using System.Text.RegularExpressions;
using SpiceSharp.Components;

namespace Ssp.Core.Netlist;

public static partial class Overrides
{
    // Longest suffix first: "meg" and "mil" must win over "m".
    private static readonly (string Suffix, double Scale)[] Suffixes =
    {
        ("meg", 1e6), ("mil", 25.4e-6), ("t", 1e12), ("g", 1e9), ("k", 1e3),
        ("m", 1e-3), ("u", 1e-6), ("n", 1e-9), ("p", 1e-12), ("f", 1e-15),
    };

    [GeneratedRegex(@"^(?<int>\d+)(?<suffix>meg|mil|[tgkmunpfrv])(?<frac>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PositionalForm();

    /// <summary>
    /// Writes a value with a letter in place of the decimal point as a SPICE number: 4k7 is 4.7k, 4R7 is 4.7 and 4V5 is 4.5.
    /// SPICE has no such form, so M has the meaning it has on a schematic: 2M2 is 2.2meg, and 2m2 is 2.2m.
    /// Returns null for any other text.
    /// </summary>
    internal static string? Positional(string value)
    {
        var m = PositionalForm().Match(value);
        if (!m.Success)
        {
            return null;
        }

        var suffix = m.Groups["suffix"].Value switch { "M" => "meg", "R" or "r" or "V" or "v" => "", var other => other };
        return $"{m.Groups["int"].Value}.{m.Groups["frac"].Value}{suffix}";
    }

    /// <summary>Parses text such as <c>R1=4k7</c>. Throws <see cref="FormatException"/> on bad text.</summary>
    public static Override Parse(string text)
    {
        var parts = (text ?? string.Empty).Split('=');
        if (parts.Length != 2 || parts[0].Trim().Length == 0)
        {
            throw new FormatException($"Override '{text}' must have the form REF=VALUE.");
        }

        return new Override(parts[0].Trim(), ParseValue(parts[1].Trim(), text!));
    }

    /// <summary>Sets part values in the loaded circuit. An unknown or unsupported reference gives a diagnostic.</summary>
    public static IReadOnlyList<Diagnostic> Apply(LoadedCircuit circuit, IEnumerable<Override> overrides)
    {
        var diagnostics = new List<Diagnostic>();
        foreach (var item in overrides)
        {
            if (!circuit.Circuit.TryGetEntity(item.Reference, out var entity))
            {
                diagnostics.Add(new Diagnostic(Severity.Error, $"Unknown part reference {item.Reference}.", null));
                continue;
            }

            switch (entity)
            {
                case Resistor when item.Value <= 0:
                    diagnostics.Add(new Diagnostic(Severity.Error, $"{item.Reference} cannot take the value {item.Value.ToString(CultureInfo.InvariantCulture)}. A resistor needs a value above 0.", null));
                    break;
                case Resistor r: r.Parameters.Resistance = item.Value; break;
                case Capacitor c: c.Parameters.Capacitance = item.Value; break;
                case Inductor l: l.Parameters.Inductance = item.Value; break;
                case VoltageSource v: v.Parameters.DcValue = item.Value; break;
                case CurrentSource i: i.Parameters.DcValue = item.Value; break;
                default:
                    diagnostics.Add(new Diagnostic(Severity.Error, $"Part {item.Reference} does not support a value override.", null));
                    break;
            }
        }

        return diagnostics;
    }

    private static double ParseValue(string value, string text)
    {
        value = NetlistText.PlainSigns(value);
        value = Positional(value) ?? value;
        var read = Read(value);
        if (read is { Stray.Length: 0 } ok)
        {
            return ok.Value;
        }

        throw new FormatException($"Override '{text}' has a value that is not a SPICE number.");
    }

    private static readonly string[] UnitWords = { "ohm", "ohms", "r", "f", "farad", "farads", "h", "henry", "henries", "v", "volt", "volts", "a", "amp", "amps", "s", "hz" };

    [GeneratedRegex(@"^(?<number>[+-]?(\d+\.?\d*|\.\d+)(e[+-]?\d+)?)(?<rest>[a-z]*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWithLetters();

    /// <summary>
    /// Reads a value the way the netlist reader does: a number, an optional scale suffix, then letters.
    /// The letters in <c>Stray</c> are not a unit word. SpiceSharp reads <c>x</c> as meg, so <c>x</c> is a scale here and is also stray.
    /// Returns null when the text does not start with a number.
    /// </summary>
    public static (double Value, string Stray)? Read(string value)
    {
        var m = NumberWithLetters().Match(value);
        if (!m.Success)
        {
            return null;
        }

        var number = double.Parse(m.Groups["number"].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        var rest = m.Groups["rest"].Value;
        var scale = 1.0;
        var stray = string.Empty;
        if (rest.StartsWith("x", StringComparison.OrdinalIgnoreCase))
        {
            scale = 1e6;
            stray = rest;
            rest = string.Empty;
        }
        else
        {
            foreach (var (suffix, factor) in Suffixes)
            {
                if (rest.StartsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    scale = factor;
                    rest = rest[suffix.Length..];
                    break;
                }
            }
        }

        if (rest.Length > 0 && !UnitWords.Contains(rest, StringComparer.OrdinalIgnoreCase))
        {
            stray = rest;
        }

        return (number * scale, stray);
    }
}
