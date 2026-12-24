using System.Globalization;
using System.Security;
using System.Text;
using Ssp.Core.Layout;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using SpiceSharp;
using SpiceSharp.Components;
using LayoutDoc = Ssp.Core.Layout.Layout;
using Point = Ssp.Core.Layout.Point;

namespace Ssp.Web.Schematic;

/// <summary>
/// One symbol of a schematic. A subcircuit instance is one element, a pot resistor pair is one element, and each other
/// component is one element. <paramref name="Members"/> are the netlist components the element draws.
/// A null <paramref name="Kind"/> draws as a box.
/// </summary>
public sealed record SchematicElement(string Reference, string? Kind, IReadOnlyList<string> Nodes, string Value, IReadOnlyList<string> Members);

/// <summary>A rectangle in schematic units. Boxes that only touch do not overlap.</summary>
public readonly record struct SchematicBox(double X0, double Y0, double X1, double Y1)
{
    public bool Overlaps(SchematicBox other) => X0 < other.X1 && other.X0 < X1 && Y0 < other.Y1 && other.Y0 < Y1;
}

/// <summary>A part as drawn, with the box of its symbol.</summary>
public sealed record DrawnPart(string Reference, string? Kind, SchematicBox Box);

/// <summary>
/// A piece of text as drawn, with the box of the text. <paramref name="Owner"/> is the box of the part or the ground or
/// supply symbol that the text labels, or null for a net name.
/// </summary>
public sealed record DrawnText(string Text, SchematicBox Box, SchematicBox? Owner = null);

/// <summary>A node voltage drawn on the schematic: its node, its text, where the text starts and its box.</summary>
public sealed record VoltageLabel(string Node, string Text, double X, double Y, SchematicBox Box);

/// <summary>
/// The marker of the input or the output jack. <paramref name="Tip"/> is where the symbol is drawn, on the pin or on a lead
/// up or down from it, to the left or to the <paramref name="Right"/>. <paramref name="Body"/> is the box of the jack and its text.
/// </summary>
public sealed record JackMarker(string Label, Point Pin, Point Tip, bool Right, SchematicBox Body);

/// <summary>A pin of a drawn part: its net and where it is drawn.</summary>
public sealed record DrawnPin(string Reference, string Net, Point At);

/// <summary>A schematic as drawn: the SVG, the box of each part, the box of each piece of text, and where each pin is.</summary>
public sealed record SchematicDrawing(string Svg, IReadOnlyList<DrawnPart> Parts, IReadOnlyList<DrawnText> Text, IReadOnlyList<DrawnPin> Pins)
{
    /// <summary>The wires as drawn.</summary>
    public IReadOnlyList<WireRoute> Wires { get; init; } = [];

    /// <summary>The box of each ground or supply symbol that the drawing puts at a pin.</summary>
    public IReadOnlyList<SchematicBox> Marks { get; init; } = [];
}

/// <summary>Draws a circuit as an SVG schematic from its layout.</summary>
public static class SchematicRenderer
{
    const double Margin = 20;
    const double LabelGap = 4;
    const double FontSize = 10;
    const double SymbolLength = 20;

    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    // NOTE: These models have the pins inp inn out vcc vee, like models/opamp-*.cir, so they draw the opamp5 symbol
    // instead of the box that names the declared pins.
    static readonly HashSet<string> OpampModels = new(Names)
    {
        "OPAMP", "TL071", "TL072", "TL074", "JRC4558", "NJM4558", "RC4558", "LM308", "LM358", "LM741", "UA741", "NE5532", "OPA2134",
    };

    // NOTE: These models have the pins plate grid cathode, like models/triode-12ax7.cir.
    static readonly HashSet<string> TriodeModels = new(Names) { "T12AX7", "12AX7", "ECC83" };

    static readonly string[] RailPrefixes = ["vcc", "vee", "vdd", "vss", "vbat", "v+", "v-"];

    /// <summary>
    /// An SVG document. Each placed element is its symbol at the layout position, with the layout rotation and flip.
    /// Its reference is above it and its value is below it, upright. A pin on ground has a ground symbol.
    /// An element with no symbol is a box. Each layout wire is a polyline. An element is placed by its reference, or
    /// else by the first placed member. An element that the layout does not place is not drawn. The output is the same
    /// for the same input.
    /// </summary>
    public static string ToSvg(LoadedCircuit circuit, LayoutDoc layout, PartMap parts) => Draw(circuit, layout, parts).Svg;

    /// <summary>
    /// The drawing of a circuit, with the box of each part and of each piece of text. The parts are drawn first and the
    /// text last, and a piece of text that would sit on a part or on a piece of text before it moves aside.
    /// </summary>
    public static SchematicDrawing Draw(LoadedCircuit circuit, LayoutDoc layout, PartMap parts)
    {
        var placements = layout.Parts.ToDictionary(p => p.Reference, Names);
        var bounds = new Bounds();
        var body = new StringBuilder();
        var ink = new Ink();
        var drawn = new List<DrawnPart>();
        var pinned = new List<DrawnPin>();
        var wanted = new List<Wanted>();
        var elements = Elements(circuit, parts);
        // NOTE: #316: the X line gives the connected nodes, so the pin names of an instance come from its .subckt
        // definition. An instance with no symbol draws a box that names them.
        var declared = circuit.Subcircuits.ToDictionary(x => x.Name, x => circuit.SubcircuitPins.GetValueOrDefault(x.Model) ?? [], Names);
        var levers = circuit.Directives.Switches.DistinctBy(s => s.Part, Names).ToDictionary(s => s.Part, s => s.Position, Names);
        // NOTE: An edit can merge the pins of two rails onto one node. The first rail in element order wins the lookup.
        var rails = elements.Where(e => e.Kind == "rail").GroupBy(e => e.Nodes[0], Names).ToDictionary(g => g.Key, g => g.First().Value, Names);
        var named = new List<(string Net, Point At)>();
        var marks = new List<SchematicBox>();
        var railPins = elements.Where(e => e.Kind == "rail").Select(e => placements.GetValueOrDefault(e.Reference)).OfType<PartPlacement>()
            .Select(p => (p.X, p.Y)).ToHashSet();

        foreach (var e in elements)
        {
            var p = placements.GetValueOrDefault(e.Reference)
                    ?? e.Members.Order(Names).Select(placements.GetValueOrDefault).FirstOrDefault(m => m is not null);
            if (p is null) continue;
            var symbol = Fits(Symbols.Find(e.Kind), e.Nodes.Count);
            var (inner, box) = symbol is null ? Fallback(e.Nodes.Count) : Drawing(symbol);
            var part = Outline(p, box);
            var own = new SchematicBox(part.MinX, part.MinY, part.MaxX, part.MaxY);
            if (symbol is null) PinNames(wanted, p, e.Nodes.Count, declared.GetValueOrDefault(e.Reference) ?? [], own);

            body.Append("<g data-ref=\"").Append(Escape(e.Reference)).Append("\" transform=\"").Append(Transform(p)).Append("\">")
                .Append(inner).Append(symbol is not null && levers.TryGetValue(e.Reference, out var at) ? Lever(symbol.Kind, at) : "").Append("</g>\n");

            if (e.Kind != "rail")
            {
                var pins = LocalPins(symbol, e.Nodes.Count);
                for (var i = 0; i < e.Nodes.Count; i++)
                {
                    if (symbol?.Pins[i].Hidden == true) continue;
                    var (x, y) = Place(p, pins[i].X, pins[i].Y);
                    var pinAt = new Point(Math.Round(x, 2) + 0.0, Math.Round(y, 2) + 0.0);
                    pinned.Add(new DrawnPin(e.Reference, e.Nodes[i], pinAt));
                    if (Named(rails, e.Nodes[i])) named.Add((e.Nodes[i], pinAt));
                    // NOTE: A ground net or a supply net has a symbol at each pin, not a wire. A rail element on the pin is that symbol.
                    if (IsGround(e.Nodes[i]))
                    {
                        marks.Add(PinSymbol(body, bounds, "ground", false, x, y));
                    }
                    else if (rails.TryGetValue(e.Nodes[i], out var volts) && !railPins.Contains((Math.Round(x, 2) + 0.0, Math.Round(y, 2) + 0.0)))
                    {
                        var down = volts.StartsWith('-');
                        var mark = PinSymbol(body, bounds, "rail", down, x, y);
                        marks.Add(mark);
                        var top = down ? y + SymbolLength + LabelGap + FontSize : y - SymbolLength - LabelGap;
                        wanted.Add(new Wanted(new ElementLabel(volts, x, top), null, null, down ? (0, FontSize) : (0, -FontSize), mark));
                    }
                }
            }

            bounds.Add(part);
            drawn.Add(new DrawnPart(e.Reference, e.Kind, own));
            foreach (var label in Labels(e, p)) wanted.Add(new Wanted(label, null, null, Step(label, part), own));
        }

        foreach (var w in layout.Wires)
        {
            foreach (var pt in w.Points) bounds.Add((pt.X, pt.Y));
            body.Append("<polyline data-net=\"").Append(Escape(w.Net)).Append("\" points=\"")
                .Append(string.Join(' ', w.Points.Select(pt => $"{N(pt.X)},{N(pt.Y)}"))).Append("\"/>\n");
        }

        wanted.AddRange(NetNames(layout, named));
        PlaceText(ink, bounds, drawn.Select(d => d.Box).Concat(marks), layout.Wires, wanted);
        return new SchematicDrawing(Document(bounds, body, ink), drawn, ink.Boxes, pinned) { Wires = layout.Wires, Marks = marks };
    }

    // A piece of text to draw, and the way it moves to keep clear of a part or of the text before it.
    readonly record struct Wanted(ElementLabel Label, string? Class, string? Net, (double X, double Y) Step, SchematicBox? Owner = null);

    // A label beside a pin at the top or bottom (anchored at its end) moves left, away from the pin and its symbol, so it
    // stays at the edge of its part (#421). Another label above its part moves up, below it moves down, beside it moves right.
    static (double X, double Y) Step(ElementLabel label, Bounds part) =>
        label.End ? (-FontSize, 0) : label.Y <= part.MinY ? (0, -FontSize) : label.Y >= part.MaxY ? (0, FontSize) : (FontSize, 0);

    static SchematicBox Extent(ElementLabel label)
    {
        var (x0, y0, x1, y1) = label.Extent;
        return new SchematicBox(x0, y0, x1, y1);
    }

    // Draws each piece of text at its place, or moved by its own step until it clears every part, ground and supply symbol,
    // wire and the text before it.
    static void PlaceText(Ink ink, Bounds bounds, IEnumerable<SchematicBox> solid, IReadOnlyList<WireRoute> wires, List<Wanted> wanted)
    {
        var taken = solid.ToList();
        var segments = wires.SelectMany(w => w.Points.Zip(w.Points.Skip(1))).ToList();
        bool Clear(SchematicBox box) => !taken.Any(b => b.Overlaps(box)) && !segments.Any(s => Crosses(s.First, s.Second, box));
        foreach (var w in wanted)
        {
            var at = w.Label;
            for (var i = 0; i < 64 && !Clear(Extent(at)); i++) at = at with { X = at.X + w.Step.X, Y = at.Y + w.Step.Y };
            taken.Add(Extent(at));
            ink.Text(bounds, at.X, at.Y, at.Text, at.Start, at.End, w.Class, w.Net, w.Owner);
        }
    }

    // The text of a drawing: each <text> element, and the box of the text.
    sealed class Ink
    {
        readonly StringBuilder svg = new();

        public List<DrawnText> Boxes { get; } = [];

        public void Text(Bounds bounds, double x, double y, string text, bool start = false, bool end = false, string? className = null, string? net = null, SchematicBox? owner = null)
        {
            var width = text.Length * FontSize * 0.6;
            var (x0, x1) = start ? (x, x + width) : end ? (x - width, x) : (x - width / 2, x + width / 2);
            bounds.Add((x0, y - FontSize));
            bounds.Add((x1, y));
            Boxes.Add(new DrawnText(text, new SchematicBox(x0, y - FontSize, x1, y), owner));
            svg.Append("<text");
            if (className is not null) svg.Append(" class=\"").Append(className).Append('"');
            if (net is not null) svg.Append(" data-net=\"").Append(Escape(net)).Append('"');
            svg.Append(" x=\"").Append(N(x)).Append("\" y=\"").Append(N(y)).Append('"')
                .Append(start ? " text-anchor=\"start\"" : end ? " text-anchor=\"end\"" : "")
                .Append('>').Append(Escape(text)).Append("</text>\n");
        }

        public override string ToString() => svg.ToString();
    }

    // NOTE: A name typed on a net is in capitals, like +9V or VREF (SchematicEdits.NameNet). The nodes of a netlist such as
    // in, fb or n3 have small letters and no flag. A symbol labels ground and a rail.
    static bool Named(Dictionary<string, string> rails, string net) =>
        !IsGround(net) && !rails.ContainsKey(net) && net.Any(char.IsLetter) && !net.Any(char.IsLower) && !net.Contains('.');

    // A name flag on each drawn piece of a named net: the wires that touch, and the pins on them. A pin with no wire is a piece.
    // The flag is above the middle of the longest horizontal segment of the piece, else right of its longest segment.
    static List<Wanted> NetNames(LayoutDoc layout, List<(string Net, Point At)> pins)
    {
        var wanted = new List<Wanted>();
        foreach (var net in pins.Select(p => p.Net).Distinct(Names).Order(StringComparer.Ordinal))
        {
            var wires = layout.Wires.Where(w => Names.Equals(w.Net, net) && w.Points.Count > 1).ToList();
            var root = Enumerable.Range(0, wires.Count).ToArray();
            int Find(int i) => root[i] == i ? i : root[i] = Find(root[i]);
            for (var i = 0; i < wires.Count; i++)
            {
                for (var j = i + 1; j < wires.Count; j++)
                {
                    if (wires[i].Points.Any(q => Touches(wires[j], q)) || wires[j].Points.Any(q => Touches(wires[i], q))) root[Find(i)] = Find(j);
                }
            }
            foreach (var piece in Enumerable.Range(0, wires.Count).GroupBy(Find))
            {
                var (a, b) = piece.SelectMany(i => wires[i].Points.Zip(wires[i].Points.Skip(1)))
                    .OrderByDescending(s => s.First.Y == s.Second.Y).ThenByDescending(s => Math.Abs(s.First.X - s.Second.X) + Math.Abs(s.First.Y - s.Second.Y)).First();
                var (mx, my) = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                wanted.Add(a.Y == b.Y
                    ? new Wanted(new ElementLabel(net, mx, my - LabelGap), "net-name", net, (0, -FontSize))
                    : new Wanted(new ElementLabel(net, mx + LabelGap, my + FontSize / 2, Start: true), "net-name", net, (FontSize, 0)));
            }
            foreach (var (_, at) in pins.Where(p => Names.Equals(p.Net, net) && !wires.Any(w => Touches(w, p.At))).DistinctBy(p => p.At))
            {
                wanted.Add(new Wanted(new ElementLabel(net, at.X + LabelGap, at.Y - LabelGap, Start: true), "net-name", net, (FontSize, 0)));
            }
        }
        return wanted;
    }

    /// <summary>
    /// The node-voltage labels of a run, one for each net that has a voltage, beside the first anchor of the net. Ground has
    /// none. A label tries the places around its anchor in turn and takes the first that is clear of every part, ref and value
    /// label, ground and supply symbol and earlier voltage label, and of the wires if one place is (#446). If none is clear it
    /// stays at the first place.
    /// </summary>
    public static IReadOnlyList<VoltageLabel> VoltageLabels(SchematicDrawing drawing, IEnumerable<(string Net, Point At)> anchors, IReadOnlyDictionary<string, double> volts)
    {
        var taken = drawing.Parts.Select(p => p.Box).Concat(drawing.Text.Select(t => t.Box)).Concat(drawing.Marks).ToList();
        var segments = drawing.Wires.SelectMany(w => w.Points.Zip(w.Points.Skip(1))).ToList();
        var found = new List<VoltageLabel>();
        foreach (var g in anchors.Where(a => a.Net != "0" && volts.ContainsKey(a.Net)).GroupBy(a => a.Net))
        {
            var at = g.First().At;
            var text = Ssp.Web.Components.Eng.NodeVolts(volts[g.Key]);
            var width = text.Length * VoltageFont * 0.6;
            VoltageLabel Make((double X, double Y) o)
            {
                var x = at.X + o.X;
                var y = at.Y + o.Y;
                return new VoltageLabel(g.Key, text, x, y, new SchematicBox(x, y - VoltageFont, x + width, y));
            }
            // NOTE: Right and above is the first place. Then the other three corners, then further out, one font a step.
            var candidates = new List<(double X, double Y)>();
            for (var ring = 0; ring < 6; ring++)
            {
                var (dx, dy) = (6 + ring * 8, 8 + ring * 10);
                candidates.AddRange([(dx, -dy + 2), (dx, dy + 4), (-dx - width, -dy + 2), (-dx - width, dy + 4), (dx, 4), (-dx - width, 4)]);
            }
            bool Free(VoltageLabel l, bool wires) => !taken.Any(b => b.Overlaps(l.Box)) && (!wires || !segments.Any(s => Crosses(s.First, s.Second, l.Box)));
            var label = candidates.Select(Make).FirstOrDefault(l => Free(l, true)) ?? candidates.Select(Make).FirstOrDefault(l => Free(l, false)) ?? Make(candidates[0]);
            taken.Add(label.Box);
            found.Add(label);
        }
        return found;
    }

    const double VoltageFont = 10;

    // The ink of a jack symbol from its tip, with 2 units of space around it: the jack and its text, past the end of its lead.
    const double JackLead = 22, JackEnd = 48, JackTop = -24, JackBottom = 28;

    /// <summary>
    /// The markers of the input and the output net. A marker is at the first pin of its net, to the left, if it is clear there of
    /// every part, label, symbol, pin and wire. If not, it goes to the right, to another pin of the net, or up or down on a lead
    /// from the pin, by the shortest lead that is clear (#466). With no clear place it only keeps off the labels.
    /// </summary>
    public static IReadOnlyList<JackMarker> Jacks(SchematicDrawing drawing, IEnumerable<(string Net, Point At)> pins, string? input, string? output)
    {
        var all = pins.ToList();
        var text = drawing.Text.Select(t => t.Box).ToList();
        var taken = drawing.Parts.Select(p => p.Box).Concat(drawing.Marks).ToList();
        var wires = drawing.Wires.SelectMany(w => w.Points.Zip(w.Points.Skip(1)).Select(s => (w.Net, A: s.First, B: s.Second))).ToList();
        var leads = Enumerable.Range(0, 13).SelectMany(i => new[] { i * Symbols.Grid, -i * Symbols.Grid }).Distinct().ToList();
        var found = new List<JackMarker>();
        foreach (var (net, label) in new[] { (input, "IN"), (output, "OUT") })
        {
            // A lead of the net: from the pin to the tip, and from the tip to the jack.
            static (Point A, Point B)[] Lead(JackMarker j) => [(j.Pin, j.Tip), (j.Tip, new Point(j.Tip.X + (j.Right ? JackLead : -JackLead), j.Tip.Y))];
            static bool Hits(JackMarker j, SchematicBox box) => j.Body.Overlaps(box) || Lead(j).Any(l => Crosses(l.A, l.B, box));
            bool Readable(JackMarker j) => !text.Any(b => Hits(j, b));
            bool Clear(JackMarker j) => Readable(j) && !taken.Any(b => Hits(j, b))
                && !wires.Any(w => Crosses(w.A, w.B, j.Body) || (w.Net != net && Lead(j).Any(l => Meet(l.A, l.B, w.A, w.B))))
                && !all.Any(p => Meet(p.At, p.At, new Point(j.Body.X0, j.Body.Y0), new Point(j.Body.X1, j.Body.Y1)) || (p.Net != net && Lead(j).Any(l => Meet(l.A, l.B, p.At, p.At))));

            var places = leads.SelectMany(lead => all.Where(p => p.Net == net).SelectMany(p => new[] { false, true }.Select(right =>
            {
                var tip = new Point(p.At.X, p.At.Y + lead);
                var (x0, x1) = right ? (tip.X + JackLead, tip.X + JackEnd) : (tip.X - JackEnd, tip.X - JackLead);
                return new JackMarker(label, p.At, tip, right, new SchematicBox(x0, tip.Y + JackTop, x1, tip.Y + JackBottom));
            }))).ToList();
            if ((places.FirstOrDefault(Clear) ?? places.FirstOrDefault(Readable) ?? places.FirstOrDefault()) is not { } jack) continue;
            taken.Add(jack.Body);
            found.Add(jack);
        }
        return found;
    }

    /// <summary>The SVG of a jack marker, from its tip. A marker to the right is mirrored, but its text is not.</summary>
    public static string JackSvg(JackMarker jack)
    {
        var symbol = Inner(jack.Label == "IN" ? "jack-in" : "jack-out");
        if (jack.Right)
        {
            symbol = symbol.Replace("<path ", "<path transform=\"scale(-1 1)\" ", StringComparison.Ordinal).Replace("x=\"-36\"", "x=\"36\"", StringComparison.Ordinal);
        }
        return jack.Tip == jack.Pin ? symbol : $"<path d=\"M0 0V{N(jack.Pin.Y - jack.Tip.Y)}\"/>{symbol}";
    }

    // True if the boxes of two orthogonal segments share a point, edges included. A point is a segment of length 0.
    static bool Meet(Point a, Point b, Point c, Point d) =>
        Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) <= Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X))
        && Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) <= Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));

    // True if the orthogonal segment goes through the inside of the box. A segment along an edge does not.
    static bool Crosses(Point a, Point b, SchematicBox box)
    {
        var (x0, x1, y0, y1) = (Math.Min(a.X, b.X), Math.Max(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y));
        var across = x0 == x1 ? box.X0 < x0 && x0 < box.X1 : box.X0 < x1 && x0 < box.X1;
        var down = y0 == y1 ? box.Y0 < y0 && y0 < box.Y1 : box.Y0 < y1 && y0 < box.Y1;
        return across && down;
    }

    // True if the point is on a segment of the wire.
    static bool Touches(WireRoute w, Point p) => w.Points.Zip(w.Points.Skip(1)).Any(s =>
        Math.Abs((s.Second.X - s.First.X) * (p.Y - s.First.Y) - (s.Second.Y - s.First.Y) * (p.X - s.First.X)) < 0.01
        && p.X >= Math.Min(s.First.X, s.Second.X) - 0.01 && p.X <= Math.Max(s.First.X, s.Second.X) + 0.01
        && p.Y >= Math.Min(s.First.Y, s.Second.Y) - 0.01 && p.Y <= Math.Max(s.First.Y, s.Second.Y) + 0.01);

    /// <summary>One symbol at a placement, as an SVG document. Shows the symbol of each kind in each orientation.</summary>
    public static string SymbolSvg(string kind, PartPlacement placement)
    {
        var (inner, box) = Drawing(Symbols.For(kind));
        if (kind.StartsWith("switch-", StringComparison.Ordinal)) inner += Lever(kind, Switch.Positions(kind[^1] - '0')[0]);
        var bounds = Outline(placement, box);
        var body = new StringBuilder()
            .Append("<g data-kind=\"").Append(Escape(kind)).Append("\" transform=\"").Append(Transform(placement)).Append("\">")
            .Append(inner).Append("</g>\n");
        return Document(bounds, body, new Ink());
    }

    /// <summary>The drawing of a kind without its outer svg element, in symbol units.</summary>
    public static string Inner(string kind) => Drawing(Symbols.For(kind)).Inner;

    /// <summary>The schematic elements of a circuit, in reference order.</summary>
    public static IReadOnlyList<SchematicElement> Elements(LoadedCircuit circuit, PartMap? parts)
    {
        var components = circuit.Circuit.OfType<IComponent>().ToDictionary(c => c.Name, Names);
        var instances = circuit.Subcircuits.ToDictionary(x => x.Name, Names);
        var elements = new List<SchematicElement>();
        var done = new HashSet<string>(Names);

        foreach (var x in circuit.Subcircuits)
        {
            var members = components.Keys.Where(n => Names.Equals(n.Split('.')[0], x.Name)).ToList();
            done.UnionWith(members);
            // NOTE: An instance of an empty .subckt draws no components. Its own reference stands in as the single member, so the
            // layout lookups that fall back to Members[0] still find it instead of indexing an empty list (#305).
            var kind = SubcircuitKind(x);
            elements.Add(new SchematicElement(x.Name, kind, x.Pins, (kind == "transformer" ? Ratio(x.Name) : null) ?? x.Model, members.Count > 0 ? members : [x.Name]));
        }

        // The turns ratio of a transformer, Ns/Np, from its two inductors.
        string? Ratio(string name) =>
            components.GetValueOrDefault(name + ".L1") is Inductor { Parameters.Inductance: > 0 } p && components.GetValueOrDefault(name + ".L2") is Inductor s
                ? "n=" + Math.Sqrt(s.Parameters.Inductance / p.Parameters.Inductance).ToString("G4", CultureInfo.InvariantCulture) : null;

        // NOTE: Switch.cs names the throws of switch S as S_1 to S_n, each from the common to its throw. The nodes are the
        // common and then each throw. A switch with one throw has the two nodes of S_1.
        foreach (var s in circuit.Directives.Switches.DistinctBy(s => s.Part, Names))
        {
            var throws = Enumerable.Range(1, Switch.MaxThrows).Select(n => components.GetValueOrDefault($"{s.Part}_{n}") as Resistor)
                .TakeWhile(r => r is not null && !done.Contains(r.Name)).Select(r => r!).ToList();
            if (throws.Count == 0 || instances.ContainsKey(s.Part) || throws.Any(r => !Names.Equals(r.Nodes[0], throws[0].Nodes[0]))) continue;
            done.UnionWith(throws.Select(r => r.Name));
            elements.Add(new SchematicElement(s.Part, $"switch-{throws.Count}", [throws[0].Nodes[0], .. throws.Select(r => r.Nodes[1])],
                SwitchName(throws.Count), throws.Select(r => r.Name).ToList()));
        }

        // NOTE: Pot.cs names the two halves of pot P as P_1 (top to wiper) and P_2 (wiper to bottom).
        foreach (var upper in components.Values.OfType<Resistor>().Where(r => r.Name.EndsWith("_1", StringComparison.Ordinal)))
        {
            var name = upper.Name[..^2];
            if (done.Contains(upper.Name) || instances.ContainsKey(name)) continue;
            if (components.GetValueOrDefault(name + "_2") is not Resistor lower || !Names.Equals(upper.Nodes[1], lower.Nodes[0])) continue;
            done.Add(upper.Name);
            done.Add(lower.Name);
            var total = upper.Parameters.Resistance.Value + lower.Parameters.Resistance.Value;
            elements.Add(new SchematicElement(name, "pot", [upper.Nodes[0], upper.Nodes[1], lower.Nodes[1]], Plain(total), [upper.Name, lower.Name]));
        }

        foreach (var c in components.Values)
        {
            if (done.Contains(c.Name)) continue;
            var row = parts?.Parts.GetValueOrDefault(c.Name);
            if (Rail(c) is { } rail)
            {
                elements.Add(new SchematicElement(c.Name, "rail", [rail.Node], rail.Volts, [c.Name]));
                continue;
            }
            elements.Add(new SchematicElement(c.Name, Kind(c, row, circuit.Circuit), c.Nodes.ToList(), Value(c, row), [c.Name]));
        }

        return elements.OrderBy(e => e.Reference, Names).ThenBy(e => e.Reference, StringComparer.Ordinal).ToList();
    }

    /// <summary>The name of a switch with this many throws, for its label and the parts list: SPST, SPDT or SP3T.</summary>
    public static string SwitchName(int throws) => throws switch { 1 => "SPST", 2 => "SPDT", _ => $"SP{throws}T" };

    /// <summary>A value in plain units with an SI prefix: 100k, 10n, 1u, 4.7k. Three significant digits at most.</summary>
    public static string Plain(double value)
    {
        if (value == 0 || !double.IsFinite(value)) return value.ToString(CultureInfo.InvariantCulture);
        const string Prefixes = "pnum kMGT";
        var a = Math.Abs(value);
        var e = Math.Clamp((int)Math.Floor(Math.Log10(a) / 3) * 3, -12, 12);
        var m = a / Math.Pow(10, e);
        m = Math.Round(m, Math.Max(0, 2 - (int)Math.Floor(Math.Log10(m))));
        if (m >= 1000 && e < 12)
        {
            m /= 1000;
            e += 3;
        }
        var prefix = Prefixes[(e + 12) / 3];
        return (value < 0 ? "-" : "") + m.ToString("0.##", CultureInfo.InvariantCulture) + (prefix == ' ' ? "" : prefix.ToString());
    }

    /// <summary>
    /// The schematic position of each pin of a placed component, in node order. A component with a symbol uses the
    /// symbol pins. Other components use the pins of the fallback box.
    /// </summary>
    public static IReadOnlyList<Point> Pins(IComponent component, PartPlacement placement, PartRow? row)
    {
        var count = component.Nodes.Count;
        return LocalPins(Fits(Symbols.Find(Kind(component, row, null)), count), count)
            .Select(p => Place(placement, p.X, p.Y)).Select(p => new Point(Math.Round(p.X, 2) + 0.0, Math.Round(p.Y, 2) + 0.0)).ToList();
    }

    /// <summary>A pin that the editor lets a tap hit: its part, its pin index, its net and its schematic position.</summary>
    public readonly record struct OverlayPin(string Reference, int Pin, string Net, Point At);

    /// <summary>
    /// The pins that the editor draws and lets a tap hit, for the parts that the layout places. A hidden pin, such as the
    /// substrate of a transistor, is not one of them, because the schematic draws no lead on it (#439).
    /// </summary>
    public static IReadOnlyList<OverlayPin> OverlayPins(LoadedCircuit circuit, LayoutDoc layout, PartMap parts)
    {
        var placements = layout.Parts.ToDictionary(p => p.Reference, Names);
        var elements = Elements(circuit, parts);
        var levers = elements.Where(e => SchematicEdits.IsSwitch(e.Kind)).ToList();
        var pots = elements.Where(e => e.Kind == "pot").ToList();
        var inElement = levers.Concat(pots).SelectMany(e => e.Members).ToHashSet(Names);
        // NOTE: A supply source is drawn as a supply symbol at its first pin. Its second pin has no drawing, so it is no pin (#439).
        var rails = elements.Where(e => e.Kind == "rail").SelectMany(e => e.Members).ToHashSet(Names);
        var found = new List<OverlayPin>();
        foreach (var c in circuit.Circuit.OfType<IComponent>().OrderBy(c => c.Name, Names))
        {
            if (inElement.Contains(c.Name) || !placements.TryGetValue(c.Name, out var placement)) continue;
            var row = parts.Parts.GetValueOrDefault(c.Name);
            var symbol = Fits(Symbols.Find(Kind(c, row, null)), c.Nodes.Count);
            var at = Pins(c, placement, row);
            for (var i = 0; i < at.Count; i++)
            {
                if (symbol?.Pins[i].Hidden != true && !(i > 0 && rails.Contains(c.Name))) found.Add(new OverlayPin(c.Name, i, c.Nodes[i], at[i]));
            }
        }
        foreach (var e in levers)
        {
            if (!(placements.TryGetValue(e.Reference, out var placement) || placements.TryGetValue(e.Members[0], out placement))) continue;
            found.AddRange(Pins(e, placement).Select((p, i) => new OverlayPin(e.Reference, i, p.Net, p.At)));
        }
        foreach (var pot in pots)
        {
            if (!(placements.TryGetValue(pot.Reference, out var placement) || placements.TryGetValue(pot.Members[0], out placement))) continue;
            found.AddRange(PotPins(placement).Select((p, i) => new OverlayPin(pot.Reference, i, pot.Nodes[i], p)));
        }
        // NOTE: #456: a subcircuit instance, such as an op-amp, is placed by its own reference. Its pins are the nodes of its X line.
        foreach (var x in elements.Where(e => circuit.Subcircuits.Any(s => Names.Equals(s.Name, e.Reference))))
        {
            if (!placements.TryGetValue(x.Reference, out var placement)) continue;
            found.AddRange(Pins(x, placement).Select((p, i) => new OverlayPin(x.Reference, i, p.Net, p.At)));
        }
        return found;
    }

    /// <summary>A pin of a placed element: its net, its schematic position, and whether it is hidden (no lead, no ground symbol).</summary>
    public readonly record struct ElementPin(string Net, Point At, bool Hidden);

    /// <summary>The pins of a placed element, in node order. They are the symbol pins, or the pins of the fallback box.</summary>
    public static IReadOnlyList<ElementPin> Pins(SchematicElement element, PartPlacement placement)
    {
        var symbol = Fits(Symbols.Find(element.Kind), element.Nodes.Count);
        var local = LocalPins(symbol, element.Nodes.Count);
        return local.Select((p, i) =>
        {
            var (x, y) = Place(placement, p.X, p.Y);
            return new ElementPin(element.Nodes[i], new Point(Math.Round(x, 2) + 0.0, Math.Round(y, 2) + 0.0), symbol?.Pins[i].Hidden == true);
        }).ToList();
    }

    /// <summary>A label of a placed element: text at a point, anchored in the middle, at the start or at the end.</summary>
    public readonly record struct ElementLabel(string Text, double X, double Y, bool Start = false, bool End = false)
    {
        /// <summary>The rectangle of the text: left, top, right, bottom.</summary>
        public (double X0, double Y0, double X1, double Y1) Extent
        {
            get
            {
                var width = Text.Length * FontSize * 0.6;
                var x0 = Start ? X : End ? X - width : X - width / 2;
                return (x0, Y - FontSize, x0 + width, Y);
            }
        }
    }

    /// <summary>
    /// The labels of a placed element. A rail has its voltage at the end of the stem. A vertical part has its reference and
    /// value to its right. Other parts have the reference above and the value below, beside a pin at the top or bottom centre.
    /// </summary>
    public static IReadOnlyList<ElementLabel> Labels(SchematicElement e, PartPlacement p)
    {
        var (min, max) = Outline(e, p);
        if (e.Kind == "rail") return [new(e.Value, (min.X + max.X) / 2, p.Flip ? max.Y + LabelGap + FontSize : min.Y - LabelGap)];

        var labels = new List<ElementLabel>();
        if (Norm(p.Rotation) is 90 or 270)
        {
            var middle = (min.Y + max.Y) / 2;
            labels.Add(new(e.Reference, max.X + LabelGap, middle - LabelGap / 2, Start: true));
            if (e.Value.Length > 0) labels.Add(new(e.Value, max.X + LabelGap, middle + FontSize, Start: true));
            return labels;
        }

        // NOTE: A pin at the top or bottom centre has a lead and a symbol. The label goes beside them.
        var pins = Pins(e, p).Where(x => !x.Hidden).Select(x => x.At).ToList();
        var center = (min.X + max.X) / 2;
        double Beside(double edge) => pins.Where(x => Math.Abs(x.Y - edge) < 0.5 && Math.Abs(x.X - center) <= 20).Select(x => x.X - LabelGap).DefaultIfEmpty(double.NaN).First();
        var (top, bottom) = (Beside(min.Y), Beside(max.Y));
        labels.Add(new(e.Reference, double.IsNaN(top) ? center : top, min.Y - LabelGap, End: !double.IsNaN(top)));
        if (e.Value.Length > 0) labels.Add(new(e.Value, double.IsNaN(bottom) ? center : bottom, max.Y + LabelGap + FontSize, End: !double.IsNaN(bottom)));
        return labels;
    }

    /// <summary>The top-left and bottom-right corners of the drawing of a placed element, in schematic units.</summary>
    public static (Point Min, Point Max) Outline(SchematicElement element, PartPlacement placement)
    {
        var symbol = Fits(Symbols.Find(element.Kind), element.Nodes.Count);
        var outline = Outline(placement, symbol is null ? Fallback(element.Nodes.Count).Box : Drawing(symbol).Box);
        return (new Point(outline.MinX, outline.MinY), new Point(outline.MaxX, outline.MaxY));
    }

    /// <summary>The schematic position of each pin of a placed pot: top, wiper, bottom.</summary>
    public static IReadOnlyList<Point> PotPins(PartPlacement placement) =>
        Symbols.For("pot").Pins.Select(p => Place(placement, p.X, p.Y)).Select(p => new Point(Math.Round(p.X, 2) + 0.0, Math.Round(p.Y, 2) + 0.0)).ToList();

    /// <summary>The top-left and bottom-right corners of the drawing of a placed pot, in schematic units.</summary>
    public static (Point Min, Point Max) PotOutline(PartPlacement placement)
    {
        var outline = Outline(placement, Drawing(Symbols.For("pot")).Box);
        return (new Point(outline.MinX, outline.MinY), new Point(outline.MaxX, outline.MaxY));
    }

    /// <summary>The top-left and bottom-right corners of the drawing of a placed component, in schematic units.</summary>
    public static (Point Min, Point Max) Outline(IComponent component, PartPlacement placement, PartRow? row)
    {
        var symbol = Fits(Symbols.Find(Kind(component, row, null)), component.Nodes.Count);
        var outline = Outline(placement, symbol is null ? Fallback(component.Nodes.Count).Box : Drawing(symbol).Box);
        return (new Point(outline.MinX, outline.MinY), new Point(outline.MaxX, outline.MaxY));
    }

    static Bounds Outline(PartPlacement p, Box box)
    {
        var part = new Bounds();
        foreach (var (x, y) in new[] { (box.X, box.Y), (box.X + box.W, box.Y), (box.X, box.Y + box.H), (box.X + box.W, box.Y + box.H) })
        {
            part.Add(Place(p, x, y));
        }
        return part;
    }

    readonly record struct Box(double X, double Y, double W, double H);

    static Symbol? Fits(Symbol? symbol, int pins) => symbol is not null && symbol.Pins.Count == pins ? symbol : null;

    // The pins of a symbol, or of the fallback box when there is no symbol.
    static IReadOnlyList<(double X, double Y)> LocalPins(Symbol? symbol, int count) =>
        symbol is not null
            ? symbol.Pins.Select(p => ((double)p.X, (double)p.Y)).ToList()
            : Enumerable.Range(0, count).Select(i => (i % 2 == 0 ? 0.0 : 60.0, 2.0 * Symbols.Grid * (i / 2))).ToList();

    // The kind of a component. The part row kind comes first. Without the circuit, a BJT is npn, a JFET is njf and a MOSFET is nmos.
    static string? Kind(IComponent c, PartRow? row, Circuit? circuit)
    {
        // NOTE: #457: the MOSFET symbol hides the bulk pin. A bulk that is not on the source draws the box, so the drawing hides no net.
        if (c is Mosfet1 or Mosfet2 or Mosfet3 && !Names.Equals(c.Nodes[2], c.Nodes[3])) return null;
        if (row is not null && Fits(Symbols.Find(row.Kind), c.Nodes.Count) is not null) return row.Kind;
        return c switch
        {
            Resistor => "resistor",
            // NOTE: A netlist has no polarity flag. Pedal circuits use electrolytics from 1u up.
            Capacitor cap => cap.Parameters.Capacitance.Value >= 1e-6 ? "electrolytic" : "capacitor",
            Inductor => "inductor",
            Diode => "diode",
            BipolarJunctionTransistor q =>
                circuit is not null && q.Model is not null && circuit.TryGetEntity(q.Model, out var m) && m is BipolarJunctionTransistorModel bm && bm.Parameters.BipolarType < 0 ? "pnp" : "npn",
            JFET j =>
                circuit is not null && j.Model is not null && circuit.TryGetEntity(j.Model, out var m) && m is JFETModel jm && jm.Parameters.JFETType < 0 ? "pjf" : "njf",
            Mosfet1 or Mosfet2 or Mosfet3 =>
                circuit is not null && c.Model is not null && circuit.TryGetEntity(c.Model, out var m) && m
                    is Mosfet1Model { Parameters.MosfetType: < 0 } or Mosfet2Model { Parameters.MosfetType: < 0 } or Mosfet3Model { Parameters.MosfetType: < 0 } ? "pmos" : "nmos",
            VoltageSource v => v.Parameters.Waveform is not null || v.Parameters.AcMagnitude != 0 ? "source" : "battery",
            CurrentSource => "isource",
            _ => null,
        };
    }

    static string? SubcircuitKind(SubcircuitInstance x)
    {
        if (x.Pins.Count == 5 && OpampModels.Contains(x.Model)) return "opamp5";
        if (x.Pins.Count == 3 && TriodeModels.Contains(x.Model)) return "triode";
        return Fits(Symbols.Find(x.Model.ToLowerInvariant()), x.Pins.Count)?.Kind;
    }

    static string Value(IComponent c, PartRow? row) => c switch
    {
        Resistor r => Plain(r.Parameters.Resistance.Value),
        Capacitor cap => Plain(cap.Parameters.Capacitance.Value),
        Inductor l => Plain(l.Parameters.Inductance),
        VoltageSource v => Source(v.Parameters, "V"),
        CurrentSource i => Source(i.Parameters, "A"),
        _ => row?.Id ?? (c is Component k ? k.Model ?? "" : ""),
    };

    static string Source(SpiceSharp.Components.CommonBehaviors.IndependentSourceParameters p, string unit)
    {
        var parts = new List<string>();
        if (p.Waveform is not null) parts.Add(p.Waveform.GetType().Name.ToLowerInvariant());
        else if (p.DcValue.Value != 0 || p.AcMagnitude == 0) parts.Add(Plain(p.DcValue.Value) + unit);
        if (p.AcMagnitude != 0) parts.Add("AC " + Plain(p.AcMagnitude) + unit);
        return string.Join(' ', parts);
    }

    // A DC voltage source from ground to a supply node, such as VCC vcc 0 9. The value is the supply voltage, with its sign.
    static (string Node, string Volts)? Rail(IComponent c)
    {
        if (c is not VoltageSource v || v.Parameters.Waveform is not null || v.Parameters.AcMagnitude != 0) return null;
        var (plus, minus) = (c.Nodes[0], c.Nodes[1]);
        if (IsGround(plus) == IsGround(minus)) return null;
        var node = IsGround(minus) ? plus : minus;
        if (!RailPrefixes.Any(r => node.StartsWith(r, StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith(r, StringComparison.OrdinalIgnoreCase))) return null;
        var volts = IsGround(minus) ? v.Parameters.DcValue.Value : -v.Parameters.DcValue.Value;
        return (node, (volts > 0 ? "+" : "") + Plain(volts) + "V");
    }

    static bool IsGround(string node) => node == "0" || Names.Equals(node, "gnd");

    static string Transform(PartPlacement p)
    {
        var transform = $"translate({N(p.X)} {N(p.Y)})";
        if (Norm(p.Rotation) != 0) transform += $" rotate({N(-Norm(p.Rotation))})";
        if (p.Flip) transform += " scale(1 -1)";
        return transform;
    }

    // The declared names of the pins of a box that has no symbol, in definition order. The name of a pin sits above
    // its lead, at the edge of the box: a pin on the left is named to the left of the box and a pin on the right to
    // the right of it. The box is 20 wide, so two names on one row do not fit inside it. A pin the definition does
    // not name stays blank.
    static void PinNames(List<Wanted> wanted, PartPlacement placement, int pins, IReadOnlyList<string> names, SchematicBox owner)
    {
        var local = LocalPins(null, pins);
        for (var i = 0; i < local.Count && i < names.Count; i++)
        {
            var left = local[i].X == 0;
            var (x, y) = Place(placement, left ? 20 - LabelGap : 40 + LabelGap, local[i].Y - LabelGap);
            wanted.Add(new Wanted(new ElementLabel(names[i], x, y, Start: !left, End: left), "pin-name", null, (0, -FontSize), owner));
        }
    }

    // A ground symbol hangs below a pin. A rail symbol stands above it, or hangs below it when down.
    static SchematicBox PinSymbol(StringBuilder body, Bounds bounds, string kind, bool down, double x, double y)
    {
        var (inner, box) = Drawing(Symbols.For(kind));
        body.Append("<g transform=\"translate(").Append(N(x)).Append(' ').Append(N(y)).Append(')').Append(down ? " scale(1 -1)" : "").Append("\">").Append(inner).Append("</g>\n");
        var (y0, y1) = (down ? y - box.Y - box.H : y + box.Y, down ? y - box.Y : y + box.Y + box.H);
        bounds.Add((x + box.X, y0));
        bounds.Add((x + box.X + box.W, y1));
        return new SchematicBox(x + box.X, y0, x + box.X + box.W, y1);
    }

    static string Document(Bounds bounds, StringBuilder body, Ink ink)
    {
        var (minX, minY, width, height) = bounds.Empty
            ? (0.0, 0.0, 0.0, 0.0)
            : (bounds.MinX - Margin, bounds.MinY - Margin, bounds.MaxX - bounds.MinX + 2 * Margin, bounds.MaxY - bounds.MinY + 2 * Margin);

        return new StringBuilder()
            .Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"")
            .Append(N(minX)).Append(' ').Append(N(minY)).Append(' ').Append(N(width)).Append(' ').Append(N(height))
            .Append("\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\">\n")
            .Append(body)
            .Append("<g fill=\"currentColor\" stroke=\"none\" font-family=\"sans-serif\" font-size=\"10\" text-anchor=\"middle\">\n")
            .Append(ink.ToString())
            .Append("</g>\n</svg>\n")
            .ToString();
    }

    // The symbol content without its outer svg element, and its view box.
    static (string Inner, Box Box) Drawing(Symbol symbol)
    {
        var svg = symbol.Svg;
        var open = svg.IndexOf('>', StringComparison.Ordinal);
        var inner = svg[(open + 1)..svg.LastIndexOf("</svg>", StringComparison.Ordinal)];
        var viewBoxAt = svg.IndexOf("viewBox=\"", StringComparison.Ordinal) + "viewBox=\"".Length;
        var v = svg[viewBoxAt..svg.IndexOf('"', viewBoxAt)].Split(' ').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        return (inner, new Box(v[0], v[1], v[2], v[3]));
    }

    // A box with leads. Pins alternate left and right, two to a row, on the symbol grid.
    static (string Inner, Box Box) Fallback(int pins)
    {
        const int Step = 2 * Symbols.Grid;
        var rows = Math.Max(1, (pins + 1) / 2);
        var bottom = Step * (rows - 1) + Symbols.Grid;
        var d = new StringBuilder();
        for (var i = 0; i < pins; i++)
        {
            d.Append(i % 2 == 0 ? "M0 " : "M40 ").Append(Step * (i / 2)).Append("H").Append(i % 2 == 0 ? 20 : 60);
        }
        d.Append("M20 ").Append(-Symbols.Grid).Append("H40V").Append(bottom).Append("H20Z");
        return ($"<path d=\"{d}\"/>", new Box(0, -Symbols.Grid, 60, bottom + Symbols.Grid));
    }

    /// <summary>
    /// The schematic position of a point of a symbol. Same order as the transform attribute: flip about the x axis,
    /// rotate counter-clockwise on screen, then translate.
    /// </summary>
    public static (double X, double Y) Place(PartPlacement p, double x, double y)
    {
        if (p.Flip) y = -y;
        var r = -Norm(p.Rotation) * Math.PI / 180;
        return (p.X + x * Math.Cos(r) - y * Math.Sin(r), p.Y + x * Math.Sin(r) + y * Math.Cos(r));
    }

    sealed class Bounds
    {
        public double MinX { get; private set; } = double.PositiveInfinity;
        public double MinY { get; private set; } = double.PositiveInfinity;
        public double MaxX { get; private set; } = double.NegativeInfinity;
        public double MaxY { get; private set; } = double.NegativeInfinity;
        public bool Empty => double.IsPositiveInfinity(MinX);

        public void Add((double X, double Y) pt)
        {
            MinX = Math.Min(MinX, pt.X);
            MinY = Math.Min(MinY, pt.Y);
            MaxX = Math.Max(MaxX, pt.X);
            MaxY = Math.Max(MaxY, pt.Y);
        }

        public void Add(Bounds other)
        {
            if (other.Empty) return;
            Add((other.MinX, other.MinY));
            Add((other.MaxX, other.MaxY));
        }
    }

    static int Norm(int degrees) => (degrees % 360 + 360) % 360;

    static string N(double v) => (Math.Round(v, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);

    // The lever of a switch symbol, in the group of its symbol.
    static string Lever(string kind, int position) =>
        kind.StartsWith("switch-", StringComparison.Ordinal) ? $"<path class=\"lever\" d=\"{Symbols.Lever(kind, position)}\"/>" : "";

    static string Escape(string s) => SecurityElement.Escape(s);
}
