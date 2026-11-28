using Ssp.Core.Layout;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using LayoutDoc = Ssp.Core.Layout.Layout;
using Point = Ssp.Core.Layout.Point;

namespace Ssp.Web.Schematic;

/// <summary>Makes a layout for a circuit that has none.</summary>
public static class AutoPlacer
{
    const int Grid = Symbols.Grid;

    // NOTE: A ground or rail symbol is 20 wide and 20 long. The renderer draws one at each pin on a ground or rail net.
    const int SymbolHalf = 10;
    const int SymbolLength = 20;

    // NOTE: A label needs room beside a part. The renderer puts the label of a vertical part to its right, and the labels of other parts above and below.
    const int LabelGap = 4;
    const double CharWidth = 6;
    const int RowLabel = 14;

    const int Margin = 2 * Grid;

    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    static readonly (int Rotation, bool Flip)[] Orientations =
        [(0, false), (0, true), (180, false), (180, true), (90, false), (90, true), (270, false), (270, true)];

    /// <summary>
    /// Places the elements of the schematic like a drawing of a pedal: the signal goes from left to right, a supply is
    /// at the top of its part and ground is at the bottom. A subcircuit instance is one element. A part is placed in
    /// the orientation that puts its supply pins up, its ground pins down and its input side left. The first part of
    /// the signal path is at the origin. Each next part has a pin on the net of a part that is already placed, and is
    /// moved only as far as it needs to be clear of the parts and symbols around it. A ground net or a supply net has
    /// no wires: the renderer draws a symbol at each of its pins. The other nets are wires with orthogonal segments
    /// that go around the parts. The layout is the same for the same netlist.
    /// </summary>
    /// <remarks>
    /// With a layout to keep, each part that has a placement in it keeps that placement, and only the other parts are
    /// placed. The wires are routed again. A netlist edit that adds a part keeps the hand layout of the parts before it.
    /// </remarks>
    public static LayoutDoc Place(LoadedCircuit circuit, Directives directives, PartMap? partMap = null, LayoutDoc? keep = null)
    {
        var all = SchematicRenderer.Elements(circuit, partMap);
        var rails = all.Where(e => e.Kind == "rail").ToList();
        // NOTE: An edit can merge the pins of two rails onto one node. The first rail in element order wins the polarity.
        var railNets = RailNets(rails);
        var ordered = Order(all.Where(e => e.Kind != "rail").ToList(), directives, railNets);
        var parts = ordered.Select(o => o.Element).ToList();
        var references = circuit.Circuit.Select(c => c.Name.Split('.')[0]).ToHashSet(Names);

        var onNet = new Dictionary<string, List<int>>(Names);
        for (var i = 0; i < parts.Count; i++)
        {
            foreach (var net in parts[i].Nodes.Distinct(Names))
            {
                if (!onNet.TryGetValue(net, out var list)) onNet[net] = list = [];
                list.Add(i);
            }
        }

        var sheet = new Sheet();
        var placements = new List<PartPlacement>();
        var railAt = new Dictionary<string, Point>(Names);
        var kept = (keep?.Parts ?? []).GroupBy(p => p.Reference, Names).ToDictionary(g => g.Key, g => g.First(), Names);
        // The left edge of the leftmost part placed so far. No part goes left of it, so the input stays on the left.
        var left = double.PositiveInfinity;

        void Put(SchematicElement e, PartPlacement placement)
        {
            placements.Add(placement);
            sheet.Add(e, placement, railNets);
            left = Math.Min(left, SchematicRenderer.Outline(e, placement).Min.X);
            foreach (var pin in SchematicRenderer.Pins(e, placement).Where(p => !p.Hidden && railNets.ContainsKey(p.Net)))
            {
                railAt.TryAdd(pin.Net, pin.At);
            }
        }

        // The left edge that a part keeps clear of: the left edge of the leftmost part, so the input stays on the left. The part
        // that ends the drawing keeps clear of every part, so the output is on the right.
        double Fence(bool last) => last ? sheet.Right : left;

        // NOTE: The kept parts go on the sheet first, so each new part keeps clear of all of them.
        var fresh = new List<int>();
        for (var index = 0; index < parts.Count; index++)
        {
            if (kept.TryGetValue(Reference(parts[index], references), out var placement)) Put(parts[index], placement);
            else fresh.Add(index);
        }
        var moved = fresh.Count == parts.Count;

        foreach (var index in fresh)
        {
            var e = parts[index];
            var reference = Reference(e, references);
            var (rotation, flip) = Orientation(e, reference, index, onNet, railNets);
            Put(e, Fit(sheet, e, new PartPlacement(reference, 0, 0, rotation, flip), railNets, Fence(ordered[index].Ends)));
        }

        // A rail element sits on the first pin of its net, so the pin has no second symbol.
        // NOTE: #421: with no part on the sheet the first spare rail goes at the origin.
        var spare = sheet.Placed ? sheet.Right + 2 * Grid : -4 * Grid;
        foreach (var rail in rails)
        {
            var reference = Reference(rail, references);
            if (kept.TryGetValue(reference, out var placement))
            {
                placements.Add(placement);
                continue;
            }
            var at = railAt.TryGetValue(rail.Nodes[0], out var found) ? found : new Point(spare += 4 * Grid, 0);
            placements.Add(new PartPlacement(reference, at.X, at.Y, 0, !railNets[rail.Nodes[0]]));
        }

        var wires = Wires(sheet, railNets);
        // NOTE: #421: with no part on the sheet (only rails) the sheet has no edges, so nothing moves.
        return Shift(placements, wires, moved && sheet.Placed ? sheet : null);
    }

    // The rail nets, true for a positive one.
    static Dictionary<string, bool> RailNets(IEnumerable<SchematicElement> rails) =>
        rails.GroupBy(e => e.Nodes[0], Names).ToDictionary(g => g.Key, g => !g.First().Value.StartsWith('-'), Names);

    /// <summary>
    /// A wire of the net from a to b on a layout that is drawn already, as <see cref="Place"/> routes one: it keeps clear of the
    /// parts, their labels and symbols, the pins of other nets, and the wires of other nets. With no clear route it has one bend.
    /// </summary>
    internal static IReadOnlyList<Point> Route(LoadedCircuit circuit, PartMap? partMap, LayoutDoc layout, string net, Point a, Point b)
    {
        var all = SchematicRenderer.Elements(circuit, partMap);
        var railNets = RailNets(all.Where(e => e.Kind == "rail"));
        var references = circuit.Circuit.Select(c => c.Name.Split('.')[0]).ToHashSet(Names);
        var sheet = new Sheet();
        foreach (var e in all.Where(e => e.Kind != "rail"))
        {
            if (layout.Parts.FirstOrDefault(p => Names.Equals(p.Reference, Reference(e, references))) is { } placement) sheet.Add(e, placement, railNets);
        }
        var solid = sheet.Solid.Select(x => new Box(Math.Round(x.X0, 2), Math.Round(x.Y0, 2), Math.Round(x.X1, 2), Math.Round(x.Y1, 2))).ToList();
        var others = layout.Wires.Where(w => !Names.Equals(w.Net, net)).SelectMany(w => w.Points.Zip(w.Points.Skip(1))).ToList();
        return Router.Route(a, b, solid, sheet.Foreign(net), others) ?? Router.Corner(a, b);
    }

    /// <summary>
    /// The parts of the schematic and the nets of their pins. Two netlists with the same shape have the same drawing
    /// but for the labels: an edit of a value or a comment keeps the shape, and so it keeps the layout.
    /// </summary>
    public static string Shape(LoadedCircuit circuit) => string.Join('\n', SchematicRenderer.Elements(circuit, null)
        .Select(e => $"{e.Kind} {e.Reference} {string.Join(' ', e.Members)} : {string.Join(' ', e.Nodes)}{(e.Kind == "rail" && e.Value.StartsWith('-') ? " -" : "")}")
        .Order(StringComparer.Ordinal));

    // The reference of the placement of an element. A pot is placed by its first half, like the netlist names it.
    // NOTE: A subcircuit that the netlist does not define has no members. It is placed by its own reference.
    static string Reference(SchematicElement e, HashSet<string> references) =>
        references.Contains(e.Reference) || e.Members.Count == 0 ? e.Reference : e.Members.Order(Names).First();

    // The parts in the order of the signal path. A part with two pins goes before a part with more, so the divider is at the origin and the transistor is to its right.
    // The parts in the order of the signal path, each with its column: the count of parts between it and the input. The signal
    // goes from the input at the left to the output at the right, so a part of a later column is drawn right of the earlier ones.
    // The parts on the output net go last, and the one that ends the drawing goes last of all and to the right.
    static List<Ordered> Order(List<SchematicElement> parts, Directives directives, Dictionary<string, bool> railNets)
    {
        var onNet = new Dictionary<string, List<SchematicElement>>(Names);
        foreach (var e in parts)
        {
            foreach (var net in e.Nodes.Distinct(Names))
            {
                if (!onNet.TryGetValue(net, out var list)) onNet[net] = list = [];
                list.Add(e);
            }
        }

        bool Crossed(string net) => IsGround(net) || railNets.ContainsKey(net);

        var columns = new Dictionary<string, int>(Names);
        var seen = new HashSet<string>(Names);
        var source = parts.FirstOrDefault(e => e.Kind is "source" or "battery" && e.Nodes.Count == 2 && IsGround(e.Nodes[1]) != IsGround(e.Nodes[0]));
        var input = directives.Input
                    ?? (source is null ? null : IsGround(source.Nodes[0]) ? source.Nodes[1] : source.Nodes[0])
                    ?? onNet.Keys.Where(n => !Crossed(n)).Order(StringComparer.Ordinal).FirstOrDefault();
        var output = directives.Output;

        void Walk(string start, int first, string? stop)
        {
            if (!onNet.ContainsKey(start) || !seen.Add(start)) return;
            var queue = new Queue<(string Net, int Column)>([(start, first)]);
            while (queue.TryDequeue(out var item))
            {
                if (stop is not null && Names.Equals(item.Net, stop) && !Names.Equals(item.Net, start)) continue;
                foreach (var e in onNet[item.Net])
                {
                    if (!columns.TryAdd(e.Reference, item.Column)) continue;
                    foreach (var net in e.Nodes)
                    {
                        if (!Crossed(net) && seen.Add(net)) queue.Enqueue((net, item.Column + 1));
                    }
                }
            }
        }

        int Next() => columns.Count == 0 ? 0 : columns.Values.Max() + 1;

        if (input is not null) Walk(input, 0, output);
        if (output is not null)
        {
            seen.Remove(output);
            Walk(output, Next(), null);
        }
        var rest = Next();
        foreach (var e in parts) columns.TryAdd(e.Reference, rest);

        bool Leaves(SchematicElement e) => output is not null && e.Nodes.Any(n => Names.Equals(n, output));
        // The load on the output net ends the drawing: it has no other signal net.
        bool Ends(SchematicElement e) => Leaves(e) && e.Nodes.All(n => IsGround(n) || railNets.ContainsKey(n) || Names.Equals(n, output));

        var sorted = parts
            .OrderBy(e => Leaves(e) ? 1 : 0)
            .ThenBy(e => columns[e.Reference])
            .ThenBy(e => e.Nodes.Count > 2 ? 1 : 0)
            .ThenBy(e => e.Reference, Names)
            .ThenBy(e => e.Reference, StringComparer.Ordinal)
            .ToList();
        var end = sorted.LastOrDefault(Ends) ?? sorted.LastOrDefault(Leaves);
        if (end is not null) sorted = [.. sorted.Where(e => e.Reference != end.Reference), end];

        return sorted.Select(e => new Ordered(e, columns[e.Reference], e == end)).ToList();
    }

    // A part in the order it is placed: its column, and whether it ends the drawing at the right.
    readonly record struct Ordered(SchematicElement Element, int Column, bool Ends);

    // The orientation that puts supply pins up, ground pins down, the pins on the nets of earlier parts left and the others right.
    // The first orientation with the best score wins, so a symmetric part keeps its drawing.
    static (int Rotation, bool Flip) Orientation(SchematicElement e, string reference, int index, Dictionary<string, List<int>> onNet, Dictionary<string, bool> railNets)
    {
        var best = (Rotation: 0, Flip: false);
        var bestScore = double.NegativeInfinity;
        foreach (var (rotation, flip) in Orientations)
        {
            var pins = SchematicRenderer.Pins(e, new PartPlacement(reference, 0, 0, rotation, flip)).Where(p => !p.Hidden).ToList();
            var (cx, cy) = (pins.Average(p => p.At.X), pins.Average(p => p.At.Y));
            var score = 0.0;
            foreach (var pin in pins)
            {
                var (dx, dy) = (pin.At.X - cx, pin.At.Y - cy);
                if (IsGround(pin.Net)) score += 3 * dy;
                else if (railNets.TryGetValue(pin.Net, out var positive)) score += positive ? -3 * dy : 3 * dy;
                else
                {
                    var others = onNet[pin.Net];
                    score += (others.Any(o => o > index) ? dx : 0) - (others.Any(o => o < index) ? dx : 0);
                }
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = (rotation, flip);
            }
        }
        return best;
    }

    // The position of the part that is near a pin of a placed net, with no overlap and a clear route from each placed net.
    // It tries each pin that is on a placed net as the anchor, and keeps the cheapest: the move from the anchor plus the routes.
    // The first try wants every route to have one bend at most. The second try takes any route.
    static PartPlacement Fit(Sheet sheet, SchematicElement e, PartPlacement oriented, Dictionary<string, bool> railNets, double fence)
    {
        var pins = SchematicRenderer.Pins(e, oriented).Where(p => !p.Hidden).ToList();
        var wired = pins.Where(p => !IsGround(p.Net) && !railNets.ContainsKey(p.Net) && sheet.Anchor.ContainsKey(p.Net))
            .OrderBy(p => p.At.X).ThenBy(p => p.At.Y).ToList();
        if (!sheet.Placed || wired.Count == 0) return oriented with { X = sheet.Placed ? sheet.Right + 4 * Grid : 0, Y = 0 };

        var localLeft = SchematicRenderer.Outline(e, oriented).Min.X;

        var vertical = oriented.Rotation is 90 or 270;
        var offsets = Offsets.OrderBy(o => vertical ? 3 * Math.Abs(o.X) + Math.Abs(o.Y) : Math.Abs(o.X) + 3 * Math.Abs(o.Y))
            .ThenByDescending(o => o.Y).ThenByDescending(o => o.X).ToList();

        PartPlacement? clear = null;
        foreach (var simple in new[] { true, false })
        {
            PartPlacement? best = null;
            var bestCost = double.PositiveInfinity;
            foreach (var pin in wired)
            {
                var at = sheet.Anchor[pin.Net];
                foreach (var offset in offsets)
                {
                    var placement = oriented with { X = at.X - pin.At.X + offset.X, Y = at.Y - pin.At.Y + offset.Y };
                    // NOTE: A part of a later column starts right of the columns before it, so the signal keeps going to the right.
                    if (placement.X + localLeft < fence || sheet.Overlaps(e, placement, railNets)) continue;
                    clear ??= placement;
                    if (sheet.RouteCost(e, placement, railNets, simple) is not { } routes) continue;
                    var cost = Math.Abs(offset.X) + Math.Abs(offset.Y) + routes;
                    if (cost < bestCost) (best, bestCost) = (placement, cost);
                    break;
                }
            }
            if (best is not null) return best;
        }
        return clear ?? oriented with { X = sheet.Right + 4 * Grid, Y = 0 };
    }

    static readonly List<Point> Offsets = Enumerable.Range(-10, 41).SelectMany(x => Enumerable.Range(-20, 41).Select(y => new Point(x * Grid, y * Grid))).ToList();

    // Each net is a tree: the next pin joins by the cheapest route to a pin that is already joined.
    // NOTE: A net routed early did not see the nets after it. A net that meets a wire of another net is routed again with
    // every other wire in view, and the new route is kept if it meets fewer.
    static List<WireRoute> Wires(Sheet sheet, Dictionary<string, bool> railNets)
    {
        // NOTE: A rotation leaves noise such as 19.999999999999996 in a box. On the grid, a wire can run along the edge of a part.
        // The placer keeps the boxes as they are, so the places of the parts do not change.
        var solid = sheet.Solid.Select(b => new Box(Math.Round(b.X0, 2), Math.Round(b.Y0, 2), Math.Round(b.X1, 2), Math.Round(b.Y1, 2))).ToList();
        var nets = sheet.Pins.Where(p => !IsGround(p.Key) && !railNets.ContainsKey(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
        var blocks = new Router.Blocks(solid);
        var routed = new Dictionary<string, List<WireRoute>>(Names);
        List<(Point, Point)> Others(string net) =>
            routed.Where(r => !Names.Equals(r.Key, net)).SelectMany(r => r.Value).SelectMany(w => w.Points.Zip(w.Points.Skip(1))).ToList();

        foreach (var (net, all) in nets) routed[net] = Tree(sheet, solid, blocks, net, all, Others(net));
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var (net, all) in nets)
            {
                var others = Others(net);
                var now = Router.Meets(routed[net], others);
                if (now == 0) continue;
                var again = Tree(sheet, solid, blocks, net, all, others);
                if (Router.Meets(again, others) < now) routed[net] = again;
            }
        }
        return nets.SelectMany(n => routed[n.Key]).ToList();
    }

    static List<WireRoute> Tree(Sheet sheet, List<Box> solid, Router.Blocks blocks, string net, List<Point> all, List<(Point, Point)> crossed)
    {
        var wires = new List<WireRoute>();
        var avoid = sheet.Foreign(net);
        // PERF: #454: the boxes, the pins and the wires do not change while the tree grows, so a route between two pins is found once.
        var known = new Dictionary<(Point, Point), IReadOnlyList<Point>?>();
        var joined = new List<Point> { all[0] };
        var rest = all.Skip(1).Distinct().Where(p => p != all[0]).ToList();
        while (rest.Count > 0)
        {
            var (from, to, route, cost) = (default(Point), default(Point), (IReadOnlyList<Point>?)null, double.PositiveInfinity);
            foreach (var a in joined)
            {
                foreach (var b in rest)
                {
                    if (!known.TryGetValue((a, b), out var r)) known[(a, b)] = r = Router.Route(a, b, solid, avoid, crossed, blocks: blocks);
                    var c = r is null ? 1e6 + Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) : Router.Cost(r);
                    if (c >= cost) continue;
                    (from, to, route, cost) = (a, b, r, c);
                }
            }
            wires.Add(new WireRoute(net, route ?? Router.Corner(from, to)));
            joined.Add(to);
            rest.Remove(to);
        }
        return wires;
    }

    // Moves everything so that the top left of the drawing is at (2 grid, 2 grid) and every coordinate is on the grid.
    // NOTE: With no sheet nothing moves: a kept part stays where the hand put it.
    static LayoutDoc Shift(List<PartPlacement> placements, List<WireRoute> wires, Sheet? sheet)
    {
        var dx = sheet is null ? 0 : Margin - Math.Floor(sheet.Left / Grid) * Grid;
        var dy = sheet is null ? 0 : Margin - Math.Floor(sheet.Top / Grid) * Grid;
        return new LayoutDoc(
            placements.Select(p => p with { X = p.X + dx, Y = p.Y + dy }).OrderBy(p => p.Reference, Names).ThenBy(p => p.Reference, StringComparer.Ordinal).ToList(),
            wires.Select(w => new WireRoute(w.Net, w.Points.Select(pt => new Point(pt.X + dx, pt.Y + dy)).ToList())).ToList());
    }

    static bool IsGround(string node) => node == "0" || Names.Equals(node, "gnd");

    /// <summary>A rectangle in schematic units. Boxes that only touch do not overlap.</summary>
    internal readonly record struct Box(double X0, double Y0, double X1, double Y1)
    {
        public bool Overlaps(Box o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;
    }

    // What is on the sheet so far: boxes for the placements, and the pins of each net in the order they were placed.
    sealed class Sheet
    {
        // The boxes that the parts keep clear, with room for the labels.
        readonly List<Box> room = [];

        public List<Box> Solid { get; } = [];

        public Dictionary<string, List<Point>> Pins { get; } = new(Names);

        public Dictionary<string, Point> Anchor { get; } = new(Names);

        public bool Placed { get; private set; }

        readonly List<(string Net, Point At)> everyPin = [];

        // PERF: #454: the boxes of Solid and the pins of everyPin by where they are, so a route looks only at those near it.
        readonly Cells index = new();

        /// <summary>The pins of the other nets.</summary>
        public List<Point> Foreign(string net) => everyPin.Where(p => !Names.Equals(p.Net, net)).Select(p => p.At).ToList();

        public double Left { get; private set; } = double.PositiveInfinity;

        public double Top { get; private set; } = double.PositiveInfinity;

        public double Right { get; private set; } = double.NegativeInfinity;

        public bool Overlaps(SchematicElement e, PartPlacement p, Dictionary<string, bool> railNets)
        {
            var (body, symbols) = Boxes(e, p, railNets);
            // NOTE: Two pins of different nets at one point look like one node.
            var touching = SchematicRenderer.Pins(e, p).Any(pin => !pin.Hidden && everyPin.Any(q => q.At == pin.At && !Names.Equals(q.Net, pin.Net)));
            // NOTE: Parts keep one grid apart, so a wire has room to leave a pin that sits between two of them.
            return touching || room.Any(r => Near(r, body) || symbols.Any(s => Near(r, s)));
        }

        // True if the two boxes are closer than one grid, so no wire can pass between them.
        static bool Near(Box a, Box b) =>
            a.X0 - Grid < b.X1 && b.X0 - Grid < a.X1 && a.Y0 - Grid < b.Y1 && b.Y0 - Grid < a.Y1;

        /// <summary>The total cost of the routes from the placed nets to the pins of the part, or null if a route is blocked. A simple route has one bend at most.</summary>
        public double? RouteCost(SchematicElement e, PartPlacement p, Dictionary<string, bool> railNets, bool simple)
        {
            var (_, symbols) = Boxes(e, p, railNets);
            // The boxes of the part, which are not on the sheet yet. A route keeps clear of them and of Solid.
            var own = symbols.Prepend(Plain(e, p)).Concat(TextBoxes(e, p)).ToList();
            var pins = SchematicRenderer.Pins(e, p).Where(x => !x.Hidden).ToList();
            var total = 0.0;
            foreach (var pin in pins.Where(x => !IsGround(x.Net) && !railNets.ContainsKey(x.Net)))
            {
                if (!Anchor.TryGetValue(pin.Net, out var at) || at == pin.At) continue;
                var net = pin.Net;
                // A segment is clear if it crosses no box and touches no pin of another net: the same test as Router.Route, with the sheet looked up in the index.
                bool Clear(Point a, Point b)
                {
                    foreach (var box in own)
                    {
                        if (Router.Crosses(a, b, box)) return false;
                    }
                    foreach (var x in pins)
                    {
                        if (Router.On(a, b, x.At) && !Names.Equals(x.Net, net)) return false;
                    }
                    return Open(a, b, net);
                }
                var route = Router.Simple(at, pin.At, Clear);
                if (route is null || simple && route.Count > 3) return null;
                total += Router.Cost(route);
            }
            return total;
        }

        // PERF: #454: the tries of one part test the same segments again and again, and the sheet does not change until the part is added.
        readonly Dictionary<(Point, Point, string), bool> open = [];

        // True if the segment crosses no box on the sheet and touches no pin of another net.
        bool Open(Point a, Point b, string net)
        {
            if (!open.TryGetValue((a, b, net), out var known)) open[(a, b, net)] = known = !index.Crosses(a, b) && !index.Touches(a, b, net);
            return known;
        }

        public void Add(SchematicElement e, PartPlacement p, Dictionary<string, bool> railNets)
        {
            open.Clear();
            var (body, symbols) = Boxes(e, p, railNets);
            room.Add(body);
            room.AddRange(symbols);
            var count = Solid.Count;
            Solid.Add(Plain(e, p));
            Solid.AddRange(symbols);
            Solid.AddRange(TextBoxes(e, p));
            for (var i = count; i < Solid.Count; i++) index.Add(Solid[i]);
            Placed = true;
            foreach (var box in symbols.Prepend(body))
            {
                Left = Math.Min(Left, box.X0);
                Top = Math.Min(Top, box.Y0);
                Right = Math.Max(Right, box.X1);
            }
            foreach (var pin in SchematicRenderer.Pins(e, p).Where(x => !x.Hidden))
            {
                everyPin.Add((pin.Net, pin.At));
                index.Add(pin.Net, pin.At);
            }
            // NOTE: A net with two pins of one part, such as the feedback of a follower, is anchored on the rightmost pin: the output.
            foreach (var pin in SchematicRenderer.Pins(e, p).Where(x => !x.Hidden && !IsGround(x.Net) && !railNets.ContainsKey(x.Net)).OrderByDescending(x => x.At.X))
            {
                if (!Pins.TryGetValue(pin.Net, out var list)) Pins[pin.Net] = list = [];
                list.Add(pin.At);
                Anchor.TryAdd(pin.Net, pin.At);
            }
        }

        // The rectangles of the text of the part. A wire does not cross them.
        static IEnumerable<Box> TextBoxes(SchematicElement e, PartPlacement p) =>
            SchematicRenderer.Labels(e, p).Select(l => l.Extent).Select(x => new Box(x.X0, x.Y0, x.X1, x.Y1));

        static Box Plain(SchematicElement e, PartPlacement p)
        {
            var (min, max) = SchematicRenderer.Outline(e, p);
            return new Box(min.X, min.Y, max.X, max.Y);
        }

        // The body with room for its labels, and the symbols that the renderer draws at its ground and rail pins.
        static (Box Body, List<Box> Symbols) Boxes(SchematicElement e, PartPlacement p, Dictionary<string, bool> railNets)
        {
            var box = Plain(e, p);
            var width = CharWidth * Math.Max(e.Reference.Length, e.Value.Length);
            var middle = (box.X0 + box.X1) / 2;
            var body = p.Rotation is 90 or 270
                ? box with { X1 = box.X1 + LabelGap + width }
                : new Box(Math.Min(box.X0, middle - width / 2), box.Y0 - RowLabel, Math.Max(box.X1, middle + width / 2), box.Y1 + RowLabel);
            var symbols = new List<Box>();
            foreach (var pin in SchematicRenderer.Pins(e, p).Where(x => !x.Hidden))
            {
                var (x, y) = (pin.At.X, pin.At.Y);
                if (IsGround(pin.Net)) symbols.Add(new Box(x - SymbolHalf, y, x + SymbolHalf, y + SymbolLength));
                else if (railNets.TryGetValue(pin.Net, out var positive))
                {
                    symbols.Add(positive ? new Box(x - SymbolHalf, y - SymbolLength - RowLabel, x + SymbolHalf, y) : new Box(x - SymbolHalf, y, x + SymbolHalf, y + SymbolLength + RowLabel));
                }
            }
            return (body, symbols);
        }
    }

    // The boxes and the pins on the sheet, in square cells, so a test of a segment looks only at the cells that it passes.
    // NOTE: A box is in each cell that it covers, edges included, and a pin is in the cell it is in. A segment that crosses a box
    // or touches a pin shares a point with it, and that point is in a cell of both, so the index finds what a scan of every box finds.
    sealed class Cells
    {
        const double Size = 4 * Grid;

        readonly Dictionary<(int, int), List<Box>> boxes = [];
        readonly Dictionary<(int, int), List<(string Net, Point At)>> pins = [];

        static int Cell(double v) => (int)Math.Floor(v / Size);

        public void Add(Box box)
        {
            for (var i = Cell(box.X0); i <= Cell(box.X1); i++)
            {
                for (var j = Cell(box.Y0); j <= Cell(box.Y1); j++)
                {
                    if (!boxes.TryGetValue((i, j), out var list)) boxes[(i, j)] = list = [];
                    list.Add(box);
                }
            }
        }

        public void Add(string net, Point at)
        {
            var key = (Cell(at.X), Cell(at.Y));
            if (!pins.TryGetValue(key, out var list)) pins[key] = list = [];
            list.Add((net, at));
        }

        /// <summary>True if the segment goes through the inside of a box.</summary>
        public bool Crosses(Point p, Point q)
        {
            for (var i = Cell(Math.Min(p.X, q.X)); i <= Cell(Math.Max(p.X, q.X)); i++)
            {
                for (var j = Cell(Math.Min(p.Y, q.Y)); j <= Cell(Math.Max(p.Y, q.Y)); j++)
                {
                    if (boxes.TryGetValue((i, j), out var list) && list.Any(box => Router.Crosses(p, q, box))) return true;
                }
            }
            return false;
        }

        /// <summary>True if the segment touches a pin of a net other than <paramref name="net"/>.</summary>
        public bool Touches(Point p, Point q, string net)
        {
            for (var i = Cell(Math.Min(p.X, q.X)); i <= Cell(Math.Max(p.X, q.X)); i++)
            {
                for (var j = Cell(Math.Min(p.Y, q.Y)); j <= Cell(Math.Max(p.Y, q.Y)); j++)
                {
                    if (pins.TryGetValue((i, j), out var list) && list.Any(x => !Names.Equals(x.Net, net) && Router.On(p, q, x.At))) return true;
                }
            }
            return false;
        }
    }

    // Orthogonal routes between two points that keep clear of the boxes.
    static class Router
    {
        const int Reach = 12 * Grid;
        const int BendCost = 2 * Grid;
        const int CrossCost = 40 * Grid;

        public static IReadOnlyList<Point> Corner(Point a, Point b) =>
            a.X == b.X || a.Y == b.Y ? [a, b] : [a, new Point(b.X, a.Y), b];

        /// <summary>The shortest route with the fewest bends, or null if every route crosses a box. A route may touch the edge of a box.</summary>
        /// <remarks>A route does not meet a segment of <paramref name="wires"/>, the wires of the other nets. The search may cross one, at a cost, but not run along it or bend on it.</remarks>
        public static IReadOnlyList<Point>? Route(Point a, Point b, IReadOnlyList<Box> solid, IReadOnlyList<Point> avoid, IReadOnlyList<(Point, Point)>? wires = null, bool search = true, Blocks? blocks = null)
        {
            wires ??= [];
            var best = Simple(a, b, (p, q) => !solid.Any(box => Crosses(p, q, box)) && !avoid.Any(pin => On(p, q, pin)) && !wires.Any(w => Meet((p, q), w)));
            return best ?? (search ? Search(a, b, solid, blocks ?? new Blocks(solid), avoid, wires) : null);
        }

        /// <summary>The cheapest of the routes with two bends at most whose segments are all clear, or null.</summary>
        /// <remarks>Of two clear routes with the same cost, the one that <see cref="Candidates"/> gives first wins.</remarks>
        // PERF: #454: the routes are tested from the cheapest, so the test stops at the first clear one. A tie keeps the order of
        // Candidates. A route is made only when it is tested.
        public static IReadOnlyList<Point>? Simple(Point a, Point b, Func<Point, Point, bool> clear)
        {
            var candidates = Candidates(a, b);
            Array.Sort(candidates, Cheaper.Instance);
            foreach (var candidate in candidates)
            {
                var path = candidate.Path(a, b);
                var ok = true;
                for (var i = 1; i < path.Length && ok; i++) ok = clear(path[i - 1], path[i]);
                if (ok) return path;
            }
            return null;
        }

        /// <summary>The steps of one grid that cross a box, for the search on the grid.</summary>
        /// <remarks>PERF: #454: a step looks up its cell, and does not test each box. A box marks the steps that <see cref="Crosses"/> is true for.</remarks>
        internal sealed class Blocks
        {
            readonly int left, top, width, height;
            // The step from the cell to the next cell right, and to the next cell down.
            readonly bool[] across = [], down = [];

            public Blocks(IReadOnlyList<Box> solid)
            {
                if (solid.Count == 0) return;
                left = (int)Math.Floor(solid.Min(b => b.X0) / Grid) - 2;
                top = (int)Math.Floor(solid.Min(b => b.Y0) / Grid) - 2;
                width = (int)Math.Ceiling(solid.Max(b => b.X1) / Grid) + 2 - left + 1;
                height = (int)Math.Ceiling(solid.Max(b => b.Y1) / Grid) + 2 - top + 1;
                (across, down) = (new bool[width * height], new bool[width * height]);
                foreach (var box in solid)
                {
                    var (i0, i1) = ((int)Math.Floor(box.X0 / Grid) - 1, (int)Math.Ceiling(box.X1 / Grid) + 1);
                    var (j0, j1) = ((int)Math.Floor(box.Y0 / Grid) - 1, (int)Math.Ceiling(box.Y1 / Grid) + 1);
                    for (var j = j0; j <= j1; j++)
                    {
                        for (var i = i0; i <= i1; i++)
                        {
                            var p = new Point((double)i * Grid, (double)j * Grid);
                            var at = (j - top) * width + i - left;
                            across[at] |= Crosses(p, new Point(p.X + Grid, p.Y), box);
                            down[at] |= Crosses(p, new Point(p.X, p.Y + Grid), box);
                        }
                    }
                }
            }

            /// <summary>True if the step of one grid from the cell (i, j) in the direction crosses a box.</summary>
            public bool Blocked(int i, int j, int dx, int dy)
            {
                // A step left or up is the step right or down from the cell before it.
                if (dx < 0) i--;
                if (dy < 0) j--;
                var (x, y) = (i - left, j - top);
                if (x < 0 || y < 0 || x >= width || y >= height) return false;
                return dx != 0 ? across[y * width + x] : down[y * width + x];
            }
        }

        // The cheapest route on the grid when no simple route is clear. The cost of a move is its length, and a bend costs more.
        // PERF: #454: the state of a search is in arrays, not dictionaries. The queue gets the same items in the same order, so the route is the same.
        static IReadOnlyList<Point>? Search(Point a, Point b, IReadOnlyList<Box> solid, Blocks blocks, IReadOnlyList<Point> avoid, IReadOnlyList<(Point, Point)> wires)
        {
            var x0 = Math.Floor(Math.Min(solid.Select(s => s.X0).Append(a.X).Min(), b.X) / Grid) * Grid - 4 * Grid;
            var y0 = Math.Floor(Math.Min(solid.Select(s => s.Y0).Append(a.Y).Min(), b.Y) / Grid) * Grid - 4 * Grid;
            var x1 = Math.Ceiling(Math.Max(solid.Select(s => s.X1).Append(a.X).Max(), b.X) / Grid) * Grid + 4 * Grid;
            var y1 = Math.Ceiling(Math.Max(solid.Select(s => s.Y1).Append(a.Y).Max(), b.Y) / Grid) * Grid + 4 * Grid;
            (int X, int Y)[] steps = [(1, 0), (0, 1), (-1, 0), (0, -1)];
            var start = ((int)Math.Round((a.X - x0) / Grid), (int)Math.Round((a.Y - y0) / Grid));
            var goal = ((int)Math.Round((b.X - x0) / Grid), (int)Math.Round((b.Y - y0) / Grid));
            var (w, h) = ((int)((x1 - x0) / Grid) + 1, (int)((y1 - y0) / Grid) + 1);
            var (gx, gy) = ((int)(x0 / Grid), (int)(y0 / Grid));
            Point At((int X, int Y) c) => new(x0 + c.X * Grid, y0 + c.Y * Grid);
            int Key(int x, int y, int d) => (y * w + x) * 4 + d;

            var cost = new double[w * h * 4];
            Array.Fill(cost, double.PositiveInfinity);
            var from = new int[w * h * 4];
            Array.Fill(from, -1);
            var queue = new PriorityQueue<int, double>();
            for (var d = 0; d < 4; d++)
            {
                cost[Key(start.Item1, start.Item2, d)] = 0;
                queue.Enqueue(Key(start.Item1, start.Item2, d), 0);
            }
            var pins = avoid.ToHashSet();
            // PERF: #454: each wire marks the cells that it is on, so a step does not test each wire.
            var onWire = new bool[w * h];
            foreach (var (p, q) in wires)
            {
                var (i0, i1) = (Math.Max(0, (int)Math.Floor((Math.Min(p.X, q.X) - x0) / Grid)), Math.Min(w - 1, (int)Math.Ceiling((Math.Max(p.X, q.X) - x0) / Grid)));
                var (j0, j1) = (Math.Max(0, (int)Math.Floor((Math.Min(p.Y, q.Y) - y0) / Grid)), Math.Min(h - 1, (int)Math.Ceiling((Math.Max(p.Y, q.Y) - y0) / Grid)));
                for (var j = j0; j <= j1; j++)
                {
                    for (var i = i0; i <= i1; i++) onWire[j * w + i] |= On(p, q, At((i, j)));
                }
            }
            bool OnWire((int X, int Y) c) => onWire[c.Y * w + c.X];
            while (queue.TryDequeue(out var key, out var spent))
            {
                if (spent > cost[key]) continue;
                var cur = (X: key / 4 % w, Y: key / 4 / w, Dir: key % 4);
                if ((cur.X, cur.Y) == goal)
                {
                    var cells = new List<Point> { At((cur.X, cur.Y)) };
                    while (from[key] >= 0)
                    {
                        key = from[key];
                        cells.Add(At((key / 4 % w, key / 4 / w)));
                    }
                    cells.Reverse();
                    return cells.Where((c, i) => i == 0 || i == cells.Count - 1 || (c.X - cells[i - 1].X) * (cells[i + 1].Y - c.Y) != (c.Y - cells[i - 1].Y) * (cells[i + 1].X - c.X)).ToList();
                }
                for (var d = 0; d < 4; d++)
                {
                    var next = (X: cur.X + steps[d].X, Y: cur.Y + steps[d].Y);
                    if (next.X < 0 || next.Y < 0 || next.X >= w || next.Y >= h) continue;
                    var (p, q) = (At((cur.X, cur.Y)), At(next));
                    var target = (next.X, next.Y) == goal;
                    if (!target && pins.Contains(q) || blocks.Blocked(gx + cur.X, gy + cur.Y, steps[d].X, steps[d].Y)) continue;
                    // NOTE: A route that crosses a wire goes straight over it. A bend on it, or a step along it, would join the two nets on the drawing.
                    var (here, there) = (OnWire((cur.X, cur.Y)), OnWire(next));
                    if (here && d != cur.Dir && (cur.X, cur.Y) != start || here && there && wires.Any(x => Meet((p, q), x) && Along((p, q), x))) continue;
                    var nextKey = Key(next.X, next.Y, d);
                    var total = spent + Grid + (d == cur.Dir ? 0 : BendCost) + (there ? CrossCost : 0);
                    if (cost[nextKey] <= total) continue;
                    cost[nextKey] = total;
                    from[nextKey] = key;
                    queue.Enqueue(nextKey, total);
                }
            }
            return null;
        }

        // A route from a to b: 0 straight, 1 along then across, 2 across then along, 3 across at X, 4 along at Y. Order is its place in the list.
        readonly record struct Candidate(int Kind, double At, double Cost, int Order)
        {
            public Point[] Path(Point a, Point b) => Kind switch
            {
                0 => [a, b],
                1 => [a, new Point(b.X, a.Y), b],
                2 => [a, new Point(a.X, b.Y), b],
                3 => Clean([a, new Point(At, a.Y), new Point(At, b.Y), b]),
                _ => Clean([a, new Point(a.X, At), new Point(b.X, At), b]),
            };
        }

        sealed class Cheaper : IComparer<Candidate>
        {
            public static readonly Cheaper Instance = new();

            public int Compare(Candidate p, Candidate q) => p.Cost != q.Cost ? p.Cost.CompareTo(q.Cost) : p.Order.CompareTo(q.Order);
        }

        // The routes with two bends at most, and those that go out up to Reach to get round a box.
        static Candidate[] Candidates(Point a, Point b)
        {
            var list = new List<Candidate>();
            // The cost of the route a, p, q, b with no point made: what Cost gives for the route after Clean. A point that repeats the
            // one before it adds a segment of length 0 and takes away a bend.
            void Add(int kind, double at, Point p, Point q, bool clean)
            {
                var length = 0.0;
                length += Math.Abs(a.X - p.X) + Math.Abs(a.Y - p.Y);
                length += Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);
                length += Math.Abs(q.X - b.X) + Math.Abs(q.Y - b.Y);
                var count = 4 - (clean ? (p == a ? 1 : 0) + (q == p ? 1 : 0) + (b == q ? 1 : 0) : 1);
                list.Add(new Candidate(kind, at, length + BendCost * (count - 2), list.Count));
            }
            if (a.X == b.X || a.Y == b.Y) list.Add(new Candidate(0, 0, Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + BendCost * 0, 0));
            // NOTE: Kinds 1 and 2 are not cleaned. Their middle point is given twice, so the zero segment adds 0 and the count is 3.
            Add(1, 0, new Point(b.X, a.Y), new Point(b.X, a.Y), false);
            Add(2, 0, new Point(a.X, b.Y), new Point(a.X, b.Y), false);
            var (x0, x1) = (Math.Min(a.X, b.X) - Reach, Math.Max(a.X, b.X) + Reach);
            var (y0, y1) = (Math.Min(a.Y, b.Y) - Reach, Math.Max(a.Y, b.Y) + Reach);
            for (var x = Math.Ceiling(x0 / Grid) * Grid; x <= x1; x += Grid) Add(3, x, new Point(x, a.Y), new Point(x, b.Y), true);
            for (var y = Math.Ceiling(y0 / Grid) * Grid; y <= y1; y += Grid) Add(4, y, new Point(a.X, y), new Point(b.X, y), true);
            return [.. list];
        }

        // Removes a point that repeats the one before it.
        static Point[] Clean(Point[] path) => path.Where((p, i) => i == 0 || p != path[i - 1]).ToArray();

        public static double Cost(IReadOnlyList<Point> path) =>
            path.Zip(path.Skip(1)).Sum(s => Math.Abs(s.First.X - s.Second.X) + Math.Abs(s.First.Y - s.Second.Y)) + BendCost * (path.Count - 2);

        /// <summary>The count of pairs of a segment of the wires and a segment of the other wires that share a point.</summary>
        public static int Meets(IEnumerable<WireRoute> wires, IReadOnlyList<(Point, Point)> others) =>
            wires.SelectMany(w => w.Points.Zip(w.Points.Skip(1))).Sum(s => others.Count(o => Meet(s, o)));

        // True if two orthogonal segments share a point.
        static bool Meet((Point, Point) s, (Point, Point) w) =>
            Math.Max(Math.Min(s.Item1.X, s.Item2.X), Math.Min(w.Item1.X, w.Item2.X)) <= Math.Min(Math.Max(s.Item1.X, s.Item2.X), Math.Max(w.Item1.X, w.Item2.X))
            && Math.Max(Math.Min(s.Item1.Y, s.Item2.Y), Math.Min(w.Item1.Y, w.Item2.Y)) <= Math.Min(Math.Max(s.Item1.Y, s.Item2.Y), Math.Max(w.Item1.Y, w.Item2.Y));

        // True if two segments run the same way.
        static bool Along((Point, Point) s, (Point, Point) w) => (s.Item1.Y == s.Item2.Y) == (w.Item1.Y == w.Item2.Y);

        // True if the pin is on the segment, ends included. A wire must not touch the pin of another net.
        internal static bool On(Point p, Point q, Point pin) =>
            Math.Min(p.X, q.X) <= pin.X && pin.X <= Math.Max(p.X, q.X) && Math.Min(p.Y, q.Y) <= pin.Y && pin.Y <= Math.Max(p.Y, q.Y);

        // True if the segment goes through the inside of the box. A segment along the edge, or ending on it, does not.
        internal static bool Crosses(Point p, Point q, Box box)
        {
            var (x0, x1, y0, y1) = (Math.Min(p.X, q.X), Math.Max(p.X, q.X), Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y));
            return p.Y == q.Y
                ? box.Y0 < p.Y && p.Y < box.Y1 && Math.Max(x0, box.X0) < Math.Min(x1, box.X1)
                : box.X0 < p.X && p.X < box.X1 && Math.Max(y0, box.Y0) < Math.Min(y1, box.Y1);
        }
    }
}
