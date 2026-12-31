using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using Ssp.Core.Layout;
using LayoutDoc = Ssp.Core.Layout.Layout;

namespace Ssp.Core.Export;

/// <summary>Exports a circuit as a KiCad schematic.</summary>
public static class KiCad
{
    const double Grid = 2.54;
    const double PinReach = 5.08;
    const double RowStep = 2.54;
    const double Margin = 25.4;

    // NOTE: A step of the layout is 10 units. It becomes two steps of the KiCad grid, so there is room for the net labels.
    const double Scale = 0.508;

    // The box of a symbol and its labels, from its first pin row. No two boxes overlap, so no pin meets a pin of another part.
    const double HalfWidth = 10.16;
    const double Above = 5.08;

    const int UnplacedPerRow = 8;
    const string Effects = "(effects (font (size 1.27 1.27)))";
    const string HiddenEffects = "(effects (font (size 1.27 1.27)) (hide yes))";
    const string NoFootprint = "Unassigned:Unassigned";

    /// <summary>
    /// A <c>.kicad_sch</c> file, version 8. Each part to solder is one symbol: a pot, a switch and a subcircuit instance too.
    /// A local label on each pin gives the net, so the file needs no wire. The layout gives the place of each symbol, and
    /// the symbols are upright. A part that the layout does not place goes in a row below the layout. A source is not
    /// for the board. The output is the same for the same input.
    /// </summary>
    // NOTE: The wires of the layout meet the pins of the ssp symbols, not of these boxes. Drawn here they join two nets.
    public static string ToSchematic(LoadedCircuit circuit, LayoutDoc layout, PartMap parts)
    {
        var all = ExportPart.From(circuit, parts);
        var places = Place(all, layout);
        var symbols = SymbolNames(all);
        var rootUuid = Uuid("root");

        var width = places.Select(p => p.X).DefaultIfEmpty(0).Max() + HalfWidth + Margin;
        var height = all.Zip(places, (part, p) => p.Y + Below(part)).DefaultIfEmpty(0).Max() + Margin;

        var sb = new StringBuilder();
        sb.Append("(kicad_sch\n\t(version 20231120)\n\t(generator \"ssp\")\n\t(generator_version \"8.0\")\n")
          .Append("\t(uuid \"").Append(rootUuid).Append("\")\n\t(paper ")
          .Append(width <= 420 && height <= 297 ? "\"A3\"" : $"\"User\" {N(width)} {N(height)}").Append(")\n\t(lib_symbols\n");
        foreach (var (part, name) in all.Zip(symbols).DistinctBy(s => s.Second).OrderBy(s => s.Second, StringComparer.Ordinal))
        {
            AppendLibSymbol(sb, name, part);
        }
        sb.Append("\t)\n");

        // NOTE: A net name in a netlist has no case, and a net name in KiCad does. The first form of a name stands for all.
        var nets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var n = 0; n < all.Count; n++)
        {
            var (part, (x, y)) = (all[n], places[n]);
            AppendSymbol(sb, part, symbols[n], x, y, rootUuid);
            for (var i = 0; i < part.Pins.Count; i++)
            {
                var (px, py, _) = LibPin(i);
                nets.TryAdd(part.Pins[i].Net, part.Pins[i].Net);
                sb.Append("\t(label ").Append(Str(nets[part.Pins[i].Net])).Append(" (at ").Append(N(x + px)).Append(' ').Append(N(y - py))
                  .Append(i % 2 == 0 ? " 180) (effects (font (size 1.27 1.27)) (justify right bottom)) (uuid \"" : " 0) (effects (font (size 1.27 1.27)) (justify left bottom)) (uuid \"")
                  .Append(Uuid($"label {part.Reference} {i}")).Append("\"))\n");
            }
        }

        sb.Append("\t(sheet_instances (path \"/\" (page \"1\")))\n)\n");
        return sb.ToString();
    }

    static double Below(ExportPart part) => RowStep * ((part.Pins.Count + 1) / 2 - 1) + Above;

    static List<(double X, double Y)> Place(IReadOnlyList<ExportPart> all, LayoutDoc layout)
    {
        var layoutPlaces = layout.Parts.DistinctBy(p => p.Reference, StringComparer.OrdinalIgnoreCase).ToDictionary(p => p.Reference, StringComparer.OrdinalIgnoreCase);
        // NOTE: The layout places a pot or a switch by the name of its first resistor.
        var placed = all.Select(p => layoutPlaces.GetValueOrDefault(p.Reference) ?? p.Members.Select(m => layoutPlaces.GetValueOrDefault(m)).FirstOrDefault(m => m is not null)).ToList();
        var known = placed.OfType<PartPlacement>().ToList();
        var (left, top) = (known.Select(p => p.X).DefaultIfEmpty(0).Min(), known.Select(p => p.Y).DefaultIfEmpty(0).Min());
        var nextRow = known.Count == 0 ? Margin : Snap((known.Max(p => p.Y) - top) * Scale) + Margin + 2 * PinReach + Margin;

        var boxes = new List<(double X, double Y, double Bottom)>();
        var column = 0;
        var tallest = 0.0;
        for (var i = 0; i < all.Count; i++)
        {
            double x, y;
            if (placed[i] is { } p)
            {
                (x, y) = (Margin + Snap((p.X - left) * Scale), Margin + Snap((p.Y - top) * Scale));
            }
            else
            {
                if (column == UnplacedPerRow)
                {
                    nextRow += tallest + Margin;
                    (column, tallest) = (0, 0);
                }
                (x, y) = (Margin + column++ * 12 * Grid, nextRow);
                tallest = Math.Max(tallest, Below(all[i]));
            }
            var below = Below(all[i]);
            while (boxes.Any(b => Math.Abs(b.X - x) < 2 * HalfWidth - Grid / 2 && y - Above < b.Bottom - Grid / 2 && b.Y - Above < y + below - Grid / 2)) x += Grid;
            boxes.Add((x, y, y + below));
        }
        return boxes.Select(b => (Round(b.X), Round(b.Y))).ToList();
    }

    static double Snap(double v) => Math.Round(v / Grid) * Grid;

    // One library symbol for each set of pins. Two parts with one name and other pins get a number after the name.
    static List<string> SymbolNames(IReadOnlyList<ExportPart> all)
    {
        var byPins = new Dictionary<string, string>(StringComparer.Ordinal);
        return all.Select(part =>
        {
            var key = part.Symbol + "\n" + string.Join('\n', part.Pins.Select(p => p.Number + "\t" + p.Name));
            if (byPins.TryGetValue(key, out var name)) return name;
            var plain = string.Concat(part.Symbol.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
            name = plain;
            for (var i = 2; byPins.ContainsValue(name); i++) name = $"{plain}_v{i}";
            return byPins[key] = name;
        }).ToList();
    }

    // Library symbol: pins alternate left and right, two to a row. Coordinates are y-up, as in a KiCad library.
    static (double X, double Y, int Angle) LibPin(int index) =>
        (index % 2 == 0 ? -PinReach : PinReach, -RowStep * (index / 2), index % 2 == 0 ? 0 : 180);

    static void AppendLibSymbol(StringBuilder sb, string name, ExportPart part)
    {
        var rows = (part.Pins.Count + 1) / 2;
        sb.Append("\t\t(symbol \"ssp:").Append(name).Append("\"\n")
          .Append("\t\t\t(pin_names (offset 0))\n\t\t\t(exclude_from_sim no)\n\t\t\t(in_bom yes)\n\t\t\t(on_board yes)\n");
        string[] props = ["Reference", "Value", "Footprint", "Datasheet", "Description"];
        for (var i = 0; i < props.Length; i++)
        {
            sb.Append("\t\t\t(property \"").Append(props[i]).Append("\" \"").Append(i == 0 ? "U" : "")
              .Append("\" (at 0 ").Append(N(RowStep * (i + 1))).Append(" 0) ").Append(i < 2 ? Effects : HiddenEffects).Append(")\n");
        }
        sb.Append("\t\t\t(symbol \"").Append(name).Append("_0_1\"\n\t\t\t\t(rectangle (start -2.54 1.27) (end 2.54 ")
          .Append(N(-RowStep * (rows - 1) - 1.27)).Append(") (stroke (width 0.254) (type default)) (fill (type background)))\n\t\t\t)\n");
        sb.Append("\t\t\t(symbol \"").Append(name).Append("_1_1\"\n");
        for (var i = 0; i < part.Pins.Count; i++)
        {
            var (x, y, angle) = LibPin(i);
            sb.Append("\t\t\t\t(pin passive line (at ").Append(N(x)).Append(' ').Append(N(y)).Append(' ').Append(angle.ToString(CultureInfo.InvariantCulture))
              .Append(") (length 2.54) (name ").Append(Str(part.Pins[i].Name)).Append(' ').Append(Effects).Append(") (number ").Append(Str(part.Pins[i].Number)).Append(' ').Append(Effects).Append("))\n");
        }
        sb.Append("\t\t\t)\n\t\t)\n");
    }

    static void AppendSymbol(StringBuilder sb, ExportPart part, string symbol, double x, double y, string rootUuid)
    {
        var at = $"{N(x)} {N(y)}";
        var board = part.OnBoard ? "yes" : "no";
        sb.Append("\t(symbol (lib_id \"ssp:").Append(symbol).Append("\") (at ").Append(at).Append(" 0) (unit 1)\n\t\t(exclude_from_sim no) (in_bom ")
          .Append(board).Append(") (on_board ").Append(board).Append(") (dnp no)\n\t\t(uuid \"").Append(Uuid($"symbol {part.Reference}")).Append("\")\n");
        sb.Append("\t\t(property \"Reference\" ").Append(Str(part.Reference)).Append(" (at ").Append(N(x)).Append(' ').Append(N(y - 3.81)).Append(" 0) ").Append(Effects).Append(")\n");
        sb.Append("\t\t(property \"Value\" ").Append(Str(part.Value)).Append(" (at ").Append(N(x)).Append(' ').Append(N(y + Below(part) - Above + 3.81)).Append(" 0) ").Append(Effects).Append(")\n");
        sb.Append("\t\t(property \"Footprint\" ").Append(Str(part.Row?.Footprint is { Length: > 0 } f ? f : NoFootprint)).Append(" (at ").Append(at).Append(" 0) ").Append(HiddenEffects).Append(")\n");
        sb.Append("\t\t(property \"Datasheet\" \"\" (at ").Append(at).Append(" 0) ").Append(HiddenEffects).Append(")\n");
        for (var i = 0; i < part.Pins.Count; i++)
        {
            sb.Append("\t\t(pin ").Append(Str(part.Pins[i].Number)).Append(" (uuid \"").Append(Uuid($"pin {part.Reference} {i}")).Append("\"))\n");
        }
        sb.Append("\t\t(instances (project \"ssp\" (path \"/").Append(rootUuid).Append("\" (reference ").Append(Str(part.Reference)).Append(") (unit 1))))\n\t)\n");
    }

    static double Round(double v) => Math.Round(v, 2) + 0.0;

    static string N(double v) => Round(v).ToString("0.##", CultureInfo.InvariantCulture);

    static string Str(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    static string Uuid(string key)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(key));
        return new Guid(bytes).ToString();
    }
}
