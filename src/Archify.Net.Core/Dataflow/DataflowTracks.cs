using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;
using FlowPairs = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>;
using FlowPath = Archify.Net.DataflowCompilation.RoutedPath;

namespace Archify.Net;

// dataflow-tracks.mjs at v3.5.0.
internal static class DataflowTracks
{
    static List<Segment> SegmentsOf(IReadOnlyList<Pt> points) => Geometry.PolylineSegments(points);

    public static double BypassRail(Pt start, Pt end, string side) =>
        side == "top" ? Math.Min(start.Y, end.Y) - 24 : Math.Max(start.Y, end.Y) + 24;

    public static bool SpansSibling(Box from, Box to, JsMap<string, Box> nodes)
    {
        var stage = from.Stage();
        if (stage != to.Stage()) return false;
        foreach (var node in nodes.Values)
            if (node.Stage() == stage && (node.Cy - from.Cy) * (node.Cy - to.Cy) < 0) return true;
        return false;
    }

    // A non-overlapping caption can still read as part of a neighbouring
    // branch. Ignore tight placements and subpixel differences at a tie.
    public static JsSet<JsonObject> DetachedFlowLabels(JsMap<JsonObject, RouteMetrics> routes, double minimumGap = Layout.LabelH / 2,
        double maxStraightGap = double.PositiveInfinity) =>
        DetachedFlowLabels(routes.Entries.Select(entry => (entry.Key, entry.Value.Rect, (IReadOnlyList<Pt>)entry.Value.Points)), minimumGap, maxStraightGap);

    public static JsSet<JsonObject> DetachedFlowLabels(IEnumerable<(JsonObject Flow, LabelRect? Rect, IReadOnlyList<Pt> Points)> routes,
        double minimumGap = Layout.LabelH / 2, double maxStraightGap = double.PositiveInfinity)
    {
        var detached = new JsSet<JsonObject>();
        var paths = routes.Select(route => (route.Flow, route.Rect, Segments: SegmentsOf(route.Points))).ToList();
        foreach (var (flow, label, segments) in paths)
        {
            if (label is null) continue;
            Rect rect = label;
            var gap = Js.MinOf(segments.Select(segment => Clearance(segment, rect, double.PositiveInfinity)));
            if (gap <= minimumGap) continue;
            if (segments.Count == 1 && gap > maxStraightGap)
            {
                detached.Add(flow);
                continue;
            }
            foreach (var peer in paths)
            {
                if (!ReferenceEquals(flow, peer.Flow) && peer.Segments.Any(segment => Clearance(segment, rect, gap) < gap - 1))
                {
                    detached.Add(flow);
                    break;
                }
            }
        }
        return detached;
    }

    // An otherwise straight read/write pair can grow a four-turn detour
    // just to leave room for two captions on the same side.
    public static FlowPairs CrowdedExchanges(DataflowDoc dataflow, JsMap<JsonObject, RouteMetrics> routes, JsSet<JsonObject> detached)
    {
        var pairs = new FlowPairs();
        foreach (var (flow, route) in routes.Entries)
        {
            if (string.IsNullOrEmpty(flow.Str("label")) || HasPinnedFlowGeometry(flow) || (route.Bends < 4 && !detached.Has(flow))) continue;
            var peer = dataflow.Flows.FirstOrDefault(other => other.From() == flow.To() && other.To() == flow.From()
                && !string.IsNullOrEmpty(other.Str("label")) && !HasPinnedFlowGeometry(other));
            if (peer is null) continue;
            var a = dataflow.Nodes.First(node => node.Id() == flow.From());
            var b = dataflow.Nodes.First(node => node.Id() == flow.To());
            if (a.Row() == b.Row() && Math.Abs(a.Stage() - b.Stage()) == 1)
            {
                pairs.Set(flow, peer);
                pairs.Set(peer, flow);
            }
        }
        return pairs;
    }

    // `new Map(nodes.map(node => [node.id, node]))`.
    internal static JsMap<string, JsonObject> ById(IEnumerable<JsonObject> nodes)
    {
        var map = new JsMap<string, JsonObject>();
        foreach (var node in nodes) map.Set(node.Id(), node);
        return map;
    }

    // When two clients share a store, sending one diagonal leg around the
    // corner can bisect the return leg. Turn both together and leave the
    // horizontal face for the same-row transfers. Try at most one free face.
    public static DiagonalTurn? DiagonalExchange(DataflowDoc dataflow, JsMap<JsonObject, RouteMetrics>? routes = null)
    {
        var (nodes, flows) = (dataflow.Nodes, dataflow.Flows);
        if (flows.Count > 48) return null;
        var boxes = ById(nodes);
        if (flows.Any(flow => !boxes.Has(flow.From()) || !boxes.Has(flow.To()))) return null;
        var free = flows.Where(flow => !HasPinnedFlowGeometry(flow)).ToList();
        foreach (var leaving in free)
        {
            JsonObject hub = boxes.Get(leaving.From())!, peer = boxes.Get(leaving.To())!;
            double hubRow = hub.Row(), hubStage = hub.Stage(), peerRow = peer.Row(), peerStage = peer.Stage();
            if (Math.Abs(peerRow - hubRow) != 1 || Math.Abs(peerStage - hubStage) != 1) continue;
            string hubId = hub.Id(), peerId = peer.Id();
            var back = free.FirstOrDefault(flow => flow.From() == peerId && flow.To() == hubId);
            if (back is null) continue;
            var straight = free.Count(flow =>
            {
                if (flow.From() != hubId && flow.To() != hubId) return false;
                var other = boxes.Get(flow.From() == hubId ? flow.To() : flow.From())!;
                return other.Row() == hubRow && other.Stage() == peerStage;
            });
            if (straight < 2) continue;
            // A fourth box can block both one-turn paths. Keep both directions
            // in the gap between the rows instead of sharing the same two bends.
            var parallel = nodes.Any(node => node.Stage() == hubStage && node.Row() == peerRow);
            var hubSide = peerRow > hubRow ? "bottom" : "top";
            var peerSide = parallel ? (hubSide == "top" ? "bottom" : "top") : (peerStage > hubStage ? "left" : "right");
            bool Busy(string id, string side) => routes is not null && flows.Any(flow => !ReferenceEquals(flow, leaving) && !ReferenceEquals(flow, back)
                && routes.Get(flow) is { } route
                && ((flow.From() == id && route.Sides.FromSide == side) || (flow.To() == id && route.Sides.ToSide == side)));
            if (Busy(hubId, hubSide) || (parallel && Busy(peerId, peerSide))) continue;
            var reverse = !parallel && (peerRow > hubRow) == (peerStage > hubStage);
            return new(leaving, back, hubSide, peerSide, reverse, parallel);
        }
        return null;
    }

    public static FlowPairs VerticalExchanges(DataflowDoc dataflow)
    {
        var pairs = new FlowPairs();
        if (dataflow.Flows.Count > 48) return pairs;
        var stages = new JsMap<string, double>();
        foreach (var node in dataflow.Nodes) stages.Set(node.Id(), node.Stage());
        var free = dataflow.Flows.Where(flow => !string.IsNullOrEmpty(flow.Str("label")) && !HasPinnedFlowGeometry(flow)
            && flow.From() != flow.To() && stages.Has(flow.From()) && stages.Has(flow.To()) && stages.Get(flow.From()) == stages.Get(flow.To())).ToList();
        foreach (var flow in free)
            if (free.FirstOrDefault(other => other.From() == flow.To() && other.To() == flow.From()) is { } peer) pairs.Set(flow, peer);
        return pairs;
    }

    // A third flow reaching past a read/write pair can displace both of
    // its ports. Try taking that flow around the outside of the column,
    // keeping its caption in the gap furthest from the two short arrows.
    // A null `Outside` is upstream's absent key: the port plan keeps its own.
    public static IEnumerable<(FlowPairs VerticalPairs, Bypass? Outside)> VerticalReturnPlans(DataflowDoc dataflow, JsMap<JsonObject, RouteMetrics> routes,
        FlowPairs? retryPairs, Bypass? outside)
    {
        var verticalPairs = retryPairs ?? VerticalExchanges(dataflow);
        if (verticalPairs.Count == 0) yield break;
        var boxes = ById(dataflow.Nodes);
        var occupied = new FlowPairs();   // node -> node
        foreach (var (flow, reverse) in verticalPairs.Entries)
        {
            JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            if (Math.Abs(a.Row() - b.Row()) != 1) continue;
            if (retryPairs is not null || routes.Get(flow)?.Bends >= 4 || routes.Get(reverse)?.Bends >= 4) occupied.Set(a, b);
        }
        if (occupied.Count == 0) yield break;
        if (outside is null)
        {
            bool SkipsPeer(JsonObject a, JsonObject b) => a.Stage() == b.Stage() && occupied.Has(a)
                && (occupied.Get(a)!.Row() - a.Row()) * (b.Row() - a.Row()) > 1;
            foreach (var flow in dataflow.Flows)
            {
                if (HasPinnedFlowGeometry(flow)) continue;
                JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
                if (!SkipsPeer(a, b) && !SkipsPeer(b, a)) continue;
                var pairedEnd = SkipsPeer(a, b) ? "from" : "to";
                foreach (var side in new[] { "left", "right" }) yield return (verticalPairs, new(flow, side) { PairedEnd = pairedEnd });
                break;
            }
        }
        if (retryPairs is null) yield return (verticalPairs, null);
    }

    static bool Linked(IEnumerable<JsonObject> flows, string a, string b, bool directed = false) => flows.Any(flow =>
        (a == flow.From() && b == flow.To()) || (!directed && b == flow.From() && a == flow.To()));

    static JsonObject? OppositeDiagonal(Box a, Box b, IEnumerable<JsonObject> peers, JsMap<string, Box> boxes, IReadOnlyList<JsonObject> flows, bool directed)
    {
        double stage = b.Stage(), before = stage - Sign(stage - a.Stage());
        return peers.FirstOrDefault(other =>
        {
            Box c = boxes.Get(other.From())!, d = boxes.Get(other.To())!;
            return c.Stage() == before && d.Stage() == stage && c.Row() == b.Row() && d.Row() == a.Row()
                && Linked(flows, a.Id, d.Id, directed) && Linked(flows, c.Id, b.Id, directed);
        });
    }

    // Two inputs share a remote sink. The second input also reaches a
    // join directly, while the first reaches it through one or more relays.
    // Only follow forward edges inside the interval between the two cuts.
    public static bool RelayDiagonals(JsonObject over, JsonObject inner, JsMap<string, Box> boxes, IReadOnlyList<JsonObject> flows)
    {
        Box source = boxes.Get(over.From())!, sink = boxes.Get(over.To())!;
        double sourceStage = source.Stage(), sinkStage = sink.Stage();
        if (sinkStage <= sourceStage + 1 || over.From() == inner.From() || over.To() == inner.To()
            || boxes.Get(inner.From())!.Stage() != sourceStage || boxes.Get(inner.To())!.Stage() != sinkStage
            || flows.Any(f => f.From() == sink.Id) || !Linked(flows, inner.From(), sink.Id, true)) return false;
        // `for (const id of reached)` also visits what the loop adds.
        var reached = new List<string> { source.Id };
        for (var i = 0; i < reached.Count; i++)
        {
            var id = reached[i];
            foreach (var flow in flows)
            {
                if (flow.From() != id) continue;
                if (flow.To() == inner.To() && id != source.Id) return true;
                var stage = boxes.Get(flow.To())!.Stage();
                if (stage > boxes.Get(id)!.Stage() && stage < sinkStage && !reached.Contains(flow.To())) reached.Add(flow.To());
            }
        }
        return false;
    }

    public static JsonObject? FanDiagonal(JsonObject flow, IEnumerable<JsonObject> peers, JsMap<string, Box> boxes, IReadOnlyList<JsonObject> flows)
    {
        Box a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
        if (b.Stage() != a.Stage() + 1 || Math.Abs(a.Row() - b.Row()) != 1) return null;
        return OppositeDiagonal(a, b, peers, boxes, flows, true);
    }

    public static bool Elbow(IReadOnlyList<Pt> points) => points.Count == 4 && points[1].X == points[2].X;

    // A positive span is a shared shaft. At zero, two unrelated paths can
    // look joined at their corners without a proper crossing or shared run.
    public static double TurnOverlap(IReadOnlyList<Pt> a, IReadOnlyList<Pt> b, double clearance = 4)
    {
        if (!Elbow(a) || !Elbow(b) || Math.Abs(a[1].X - b[1].X) >= clearance) return double.NegativeInfinity;
        return Math.Min(Math.Max(a[1].Y, a[2].Y), Math.Max(b[1].Y, b[2].Y))
            - Math.Max(Math.Min(a[1].Y, a[2].Y), Math.Min(b[1].Y, b[2].Y));
    }

    // A crossover halo extends 2px beyond the stroke along the entire
    // connector. Keep the other shaft clear even for wider strokes.
    public static double InletShaftClearance(JsonObject flow, IReadOnlyList<Pt> points, JsonObject other, IReadOnlyList<Pt> peer)
    {
        var clearance = Math.Max(6, (FlowStrokeWidth(flow) + FlowStrokeWidth(other)) / 2 + 2);
        return TurnOverlap(points, peer, clearance - 0.0001) > 0 ? clearance : 0;
    }

    // In a forward K2,2 either pair can become the diagonals after row
    // ordering. Consider the entire square, independent of the initial order.
    public static List<JsonObject>? CrossedFan(BypassCapture routing, DataflowDoc dataflow)
    {
        var (boxes, flows) = (routing.Boxes!, dataflow.Flows);
        // A third branch can cross one of the diagonals too. Only free an
        // edge when there is a single unambiguous pair to route around.
        var diagonals = routing.RoundedDiagonals.ToList();
        foreach (var (crossed, peers) in routing.CrossedFlows!.Entries)
            if (FanDiagonal(crossed, peers, boxes, flows) is not null) diagonals.Add(crossed);
        if (diagonals.Count != 2) return null;
        var (flow, other) = (diagonals[0], diagonals[1]);
        Box a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
        if (a.Stage() != 0 && b.Stage() == dataflow.Stages.Count - 1) return null;
        var fan = flows.Where(f => (f.From() == flow.From() || f.From() == other.From())
            && (f.To() == flow.To() || f.To() == other.To())).ToList();
        return fan.Count == 4 ? fan : null;
    }

    // At either end of the pipeline, take one diagonal around the free
    // outer face and reserve the gap for the other one.
    public static Bypass? TerminalChannel(BypassCapture routing, DataflowDoc dataflow)
    {
        var (boxes, routes, flows) = (routing.Boxes!, routing.Routes!, dataflow.Flows);
        if (routing.CrossedFlows!.Count != 2 || flows.Any(HasPinnedFlowGeometry)) return null;
        bool Busy(string id, string side) => routes.Entries.Any(entry =>
            (entry.Key.From() == id && entry.Value.Sides.FromSide == side) || (entry.Key.To() == id && entry.Value.Sides.ToSide == side));
        Bypass? initial = null;
        foreach (var (flow, peers) in routing.CrossedFlows.Entries)
        {
            Box a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            double aStage = a.Stage(), bStage = b.Stage(), aRow = a.Row(), bRow = b.Row();
            var span = bStage - aStage;
            if (Math.Abs(span) != 1 || Math.Abs(aRow - bRow) != 1) continue;
            var inner = OppositeDiagonal(a, b, peers, boxes, flows, true);
            if (inner is null) continue;
            if (aRow == 0 && bRow == 1 && bStage == (span > 0 ? dataflow.Stages.Count - 1 : 0))
            {
                var side = span > 0 ? "right" : "left";
                if (!Busy(a.Id, "top") && !Busy(b.Id, side)) return new(flow, Sides: ("top", side)) { Inner = inner };
            }
            if (aStage != 0 || Busy(a.Id, "left")) continue;
            var toSide = aRow > bRow ? "top" : "bottom";
            if (Busy(b.Id, toSide)) continue;
            // A branch continuing into the spare row can leave beside the
            // incoming arrow, saving the turn spent on the outside approach.
            var onward = flows.FirstOrDefault(other =>
            {
                if (other.From() != b.Id || routes.Get(other)?.Bends != 2) return false;
                var next = boxes.Get(other.To())!;
                return next.Stage() == bStage + 1 && next.Row() - bRow == bRow - aRow;
            });
            var option = new Bypass(flow, Sides: ("left", toSide)) { Inner = inner, Onward = onward };
            if (onward is not null) return option;
            if (initial is null || toSide == "top") initial = option;
        }
        return initial;
    }

    // `new Map(previous).set(flow, sides)`.
    static Channels WithChannel(Channels? previous, JsonObject flow, string fromSide, string toSide) =>
        (previous ?? new()).With(flow, (fromSide, toSide));

    // When both inputs feed both outputs, swapping rows simply moves the
    // crossing. Keep the straight connections and move the longer diagonal
    // into the gap between the rows. A diagonal skipping a stage can instead
    // pass around the aligned destination and enter the other from outside.
    public static Channels? CrossingChannel(BypassCapture routing, Channels? previous)
    {
        if (routing.RowPlan is not { } rowPlan) return null;
        var boxes = routing.Boxes!;
        foreach (var (flow, peers) in rowPlan.CrossedFlows.Entries)
        {
            if (previous?.Has(flow) == true) continue;
            Box a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            double aRow = a.Row(), bRow = b.Row();
            var span = b.Stage() - a.Stage();
            var skip = Math.Abs(span) > 1;
            if (span == 0 || Math.Abs(aRow - bRow) != 1 || (!skip && routing.Routes!.Get(flow)!.Bends < 4)) continue;
            // A return loop has its own shorter bypass. For a skip both
            // producers must actually feed both destinations.
            if (OppositeDiagonal(a, b, peers, boxes, rowPlan.Flows, skip) is null) continue;
            if (skip) return WithChannel(previous, flow, aRow < bRow ? "top" : "bottom", span > 0 ? "right" : "left");
            return aRow < bRow ? WithChannel(previous, flow, "bottom", "top") : WithChannel(previous, flow, "top", "bottom");
        }
        return null;
    }

    // Free the horizontal faces displaced by a diagonal between busy rows.
    // First restore four-turn bridges, then make room for detached captions.
    public static Channels InterRowChannels(DataflowDoc dataflow, BypassCapture routing, JsSet<JsonObject>? detached = null, Channels? previous = null,
        bool stageOnly = false, IReadOnlyList<JsonObject>? inletPair = null)
    {
        var routes = routing.Routes!;
        var nodes = new JsMap<string, (double Stage, double Row)>();
        foreach (var node in dataflow.Nodes) nodes.Set(node.Id(), (node.Stage(), node.Row()));
        var horizontal = new JsMap<string, int>();
        var reserved = new HashSet<string>(StringComparer.Ordinal);
        string At(string id, (double Stage, double Row) node, (double Stage, double Row) other) =>
            Key(id, Js.Num(stageOnly ? other.Stage : Sign(other.Stage - node.Stage)));
        static string Gap((double Stage, double Row) a, (double Stage, double Row) b) =>
            Js.Num(Math.Min(a.Stage, b.Stage)) + "/" + Js.Num(Math.Min(a.Row, b.Row));
        foreach (var (flow, route) in routes.Entries)
        {
            var (a, b) = (nodes.Get(flow.From()), nodes.Get(flow.To()));
            if (previous?.Has(flow) == true)
            {
                reserved.Add(Gap(a, b));
                continue;
            }
            reserved.Add(Key(flow.From(), route.Sides.FromSide));
            reserved.Add(Key(flow.To(), route.Sides.ToSide));
            if (inletPair is not null || HasPinnedFlowGeometry(flow)) continue;
            if (a.Row != b.Row || a.Stage == b.Stage) continue;
            // A long bridge shares its facing ports with adjacent diagonals.
            // Only repair sibling crossings here. Other conflicts need the row search.
            if (Math.Abs(a.Stage - b.Stage) > 1 && (route.Bends < 4
                || routing.CrossedFlows!.Get(flow)?.All(peer => peer.From() == flow.From() || peer.To() == flow.To()) != true)) continue;
            if (detached is not null && !detached.Has(flow)) continue;
            foreach (var id in new[] { At(flow.From(), a, b), At(flow.To(), b, a) }) horizontal.Set(id, Math.Max(horizontal.Get(id), route.Bends));
        }
        var channels = previous?.Clone() ?? new Channels();
        // A crowded inlet needs a channel even when both through lines
        // are straight. Reserve the gap for one of its two diagonals.
        foreach (var flow in inletPair ?? routes.Keys)
        {
            if (HasPinnedFlowGeometry(flow)) continue;
            var (a, b) = (nodes.Get(flow.From()), nodes.Get(flow.To()));
            if (Math.Abs(a.Stage - b.Stage) != 1 || Math.Abs(a.Row - b.Row) != 1) continue;
            string source = At(flow.From(), a, b), target = At(flow.To(), b, a);
            bool hasSource = horizontal.Has(source), hasTarget = horizontal.Has(target);
            if (detached is not null)
            {
                if (!hasSource && !hasTarget) continue;
            }
            else if (inletPair is null && (!hasSource || !hasTarget || Math.Max(horizontal.Get(source), horizontal.Get(target)) < 4)) continue;
            var (fromSide, toSide) = a.Row < b.Row ? ("bottom", "top") : ("top", "bottom");
            string[] slots = [Gap(a, b), Key(flow.From(), fromSide), Key(flow.To(), toSide)];
            if (slots.Any(reserved.Contains)) continue;
            // Two branches of a fan may use opposite halves of the same free
            // face. A single gap between consecutive stages has only one rail.
            if (detached is not null) reserved.Add(slots[0]);
            else reserved.UnionWith(slots);
            channels.Set(flow, (fromSide, toSide));
        }
        return channels;
    }

    // Rails in adjacent gaps can meet tip to tip even when their endpoints
    // belong to different boxes in the same stage. Split those corners just
    // as the normal port spread splits two arrows on the same face.
    public static void SeparateChannelEnds(Channels channels, JsMap<string, Box> nodes, JsMap<JsonObject, SpreadPorts> ports, double spacing)
    {
        var ends = new JsMap<string, List<(JsonObject Flow, bool Source, Box Node, Box Other, string Side)>>();
        foreach (var (flow, (fromSide, toSide)) in channels.Entries)
        {
            Box a = nodes.Get(flow.From())!, b = nodes.Get(flow.To())!;
            foreach (var (source, node, other, side) in new[] { (true, a, b, fromSide), (false, b, a, toSide) })
            {
                if (side is "left" or "right") continue;
                var key = Js.Num(node.Stage()) + "/" + Js.Num(Math.Min(a.Row(), b.Row()));
                if (!ends.Has(key)) ends.Set(key, []);
                ends.Get(key)!.Add((flow, source, node, other, side));
            }
        }
        foreach (var group in ends.Values)
        {
            if (group.Count < 2) continue;
            foreach (var (flow, source, node, other, side) in group)
            {
                var pair = ports.Get(flow) ?? new SpreadPorts();
                if ((source ? pair.From : pair.To) is not null) continue;
                var point = Geometry.Anchor(node, side);
                point = point with { X = point.X + Sign(other.Cx - node.Cx) * spacing / 2 };
                if (source) pair.From = point; else pair.To = point;
                ports.Set(flow, pair);
            }
        }
    }

    // Free the horizontal ports needed by adjacent reads and writes. A blocked
    // long flow can use a clear rail above or below its row, leaving short flows
    // on the facing sides. Reserve these exits before spreading any ports.
    public static void ReserveBypasses(IReadOnlyList<JsonObject> flows, JsMap<string, Box> nodes, Channels sides, Func<JsonObject, (string FromSide, string ToSide)> flowSides)
    {
        bool Occupied(string id, string side) => flows.Any(flow =>
            (flow.From() == id && flowSides(flow).FromSide == side)
            || (flow.To() == id && flowSides(flow).ToSide == side));
        foreach (var flow in flows)
        {
            if (HasPinnedFlowGeometry(flow)) continue;
            Box? from = nodes.Get(flow.From()), to = nodes.Get(flow.To());
            if (from is null || to is null || from.Cy != to.Cy) continue;
            double fromStage = from.Stage(), toStage = to.Stage();
            if (Math.Abs(fromStage - toStage) < 2) continue;
            var across = nodes.Values.Where(n => n.Stage() >= Math.Min(fromStage, toStage) && n.Stage() <= Math.Max(fromStage, toStage)).ToList();
            if (!across.Any(n => n != from && n != to && n.Y <= from.Cy && n.Y + n.Height >= from.Cy)) continue;
            var options = new List<(string Side, double Cost)>();
            foreach (var option in new[] { "top", "bottom" })
            {
                var top = option == "top";
                Pt start = Geometry.Anchor(from, option), end = Geometry.Anchor(to, option);
                var y = BypassRail(start, end, option);
                var segments = SegmentsOf([start, new(start.X, y), new(end.X, y), end]);
                if (Occupied(from.Id, option) || Occupied(to.Id, option) || y < Layout.DiagramAreaTop
                    || across.Any(n => segments.Where((s, i) =>
                        !((n == from && i == 0) || (n == to && i == 2)) && Geometry.SegmentIntersectsRect(s, n, Layout.TrackGap)).Any())) continue;
                options.Add((option, across.Count(n => top ? n.Cy < from.Cy : n.Cy > from.Cy)));
            }
            Js.Sort(options, (a, b) => a.Cost - b.Cost);
            if (options.Count == 0) continue;
            var side = options[0].Side;
            sides.Set(flow, (side, side));
            // Fan out on the near side of this rail. The branch to the next
            // stage takes the inner slot and turns beyond the long connection.
            var nextStage = fromStage + Sign(toStage - fromStage);
            var nextRow = from.Row() + (side == "top" ? -1 : 1);
            var shorter = flows.FirstOrDefault(other => other.From() == flow.From() && !HasPinnedFlowGeometry(other)
                && nodes.Get(other.To()) is { } target && target.Stage() == nextStage && target.Row() == nextRow);
            var facing = side == "top" ? "bottom" : "top";
            if (shorter is not null && !Occupied(shorter.To(), facing)) sides.Set(shorter, (side, facing));
        }
    }

    // Two nodes exchanging several flows need one shared set of tracks. When
    // only one face has other branches, its slots encode the required order.
    // Mirror the whole group and turn the extra branch before the captions.
    public static JsSet<JsonObject> AlignReturnTracks(IReadOnlyList<JsonObject> flows, JsMap<string, Box> nodes, JsMap<JsonObject, SpreadPorts> automaticPorts,
        Func<JsonObject, (string FromSide, string ToSide)> flowSides, bool horizontal, FlowPairs? verticalPairs)
    {
        var earlyTurns = new JsSet<JsonObject>();
        var groups = new JsMap<string, List<(JsonObject Flow, bool Source, Box Node, Box Peer, bool Vertical)>>();
        foreach (var flow in flows)
        {
            Box? from = nodes.Get(flow.From()), to = nodes.Get(flow.To());
            if (from is null || to is null) continue;
            var (fromSide, toSide) = flowSides(flow);
            foreach (var (node, side, source, peer) in new[] { (from, fromSide, true, to), (to, toSide, false, from) })
            {
                var vertical = side is "top" or "bottom";
                if (vertical ? verticalPairs is null : !horizontal) continue;
                var key = Key(node.Id, side);
                if (!groups.Has(key)) groups.Set(key, []);
                groups.Get(key)!.Add((flow, source, node, peer, vertical));
            }
        }
        foreach (var items in groups.Values)
        {
            if (items.Count < 2) continue;
            var (_, _, node, peer, vertical) = items[0];
            if (items.Any(item => item.Peer != peer || HasPinnedFlowGeometry(item.Flow))) continue;
            if (vertical)
            {
                if (items.Count != 2 || !ReferenceEquals(verticalPairs!.Get(items[0].Flow), items[1].Flow)
                    || node.Stage() != peer.Stage() || Math.Abs(node.Row() - peer.Row()) != 1) continue;
            }
            else if (Math.Abs(node.Stage() - peer.Stage()) != 1 || node.Cy != peer.Cy) continue;
            var face = vertical ? (peer.Cy < node.Cy ? "bottom" : "top") : (peer.Stage() < node.Stage() ? "right" : "left");
            var opposite = groups.Get(Key(peer.Id, face));
            if (opposite is null || opposite.Count <= items.Count || opposite.Any(item => HasPinnedFlowGeometry(item.Flow))) continue;
            var start = vertical ? node.X : node.Y;
            var end = start + (vertical ? node.Width : node.Height);
            var tracks = items.Select(item =>
            {
                var ports = automaticPorts.Get(item.Flow);
                return (item.Source ? ports?.To : ports?.From) is { } p ? (vertical ? p.X : p.Y) : double.NaN;
            }).ToList();
            if (tracks.Any(v => !double.IsFinite(v) || v < start + 16 || v > end - 16)) continue;
            for (var index = 0; index < items.Count; index++)
            {
                var ports = automaticPorts.Get(items[index].Flow)!;
                var point = (items[index].Source ? ports.From : ports.To)!.Value;
                point = vertical ? point with { X = tracks[index] } : point with { Y = tracks[index] };
                if (items[index].Source) ports.From = point; else ports.To = point;
            }
            if (vertical) continue;
            foreach (var item in opposite)
            {
                if (item.Source && item.Peer != node && item.Peer.Stage() == node.Stage()
                    && Math.Abs(item.Peer.Cy - node.Cy) >= 32) earlyTurns.Add(item.Flow);
            }
        }
        return earlyTurns;
    }

    sealed record Track(JsonObject Flow, List<Pt> Points, Box West, Box East, double Left, double Right, double Rank, double Stage, double Low, double High);

    // A pair above a gap can use the same tracks as a second pair below it.
    // Group by connected vertical spans, including the required corner gap.
    static List<List<Track>> ElbowBands(List<Track> bundle, double clearance)
    {
        var bands = new List<List<Track>>();
        var bottom = double.NegativeInfinity;
        Js.Sort(bundle, (a, b) => a.Low - b.Low);
        foreach (var entry in bundle)
        {
            if (entry.Low >= bottom + clearance) bands.Add([]);
            bands[^1].Add(entry);
            bottom = Math.Max(bottom, entry.High);
        }
        return bands;
    }

    // Order overlapping elbows from left to right, independent of arrow
    // direction. Rising tracks turn in top-to-bottom order, falling tracks
    // in the reverse order. Reserve at least 8px inside both frame borders.
    public static void SeparateElbows(IReadOnlyList<JsonObject> routable, JsMap<string, Box> nodes, Func<JsonObject, FlowPath> pathFor,
        JsMap<JsonObject, FlowPath> pathCache, double clearance = 0, bool splitBands = false, bool compact = false)
    {
        var bundles = new JsMap<double, List<Track>>();
        foreach (var flow in routable)
        {
            if (HasPinnedFlowGeometry(flow)) continue;
            Box from = nodes.Get(flow.From())!, to = nodes.Get(flow.To())!;
            if (Math.Abs(from.Stage() - to.Stage()) != 1) continue;
            var points = pathFor(flow).Points;
            if (!Elbow(points)) continue;
            var forward = from.Stage() < to.Stage();
            var (west, east) = forward ? (from, to) : (to, from);
            var (left, right) = forward ? (points[0].Y, points[3].Y) : (points[3].Y, points[0].Y);
            var direction = Sign(left - right);
            var stage = west.Stage();
            var key = stage * 2 + (direction > 0 ? 1 : 0);
            if (!bundles.Has(key)) bundles.Set(key, []);
            bundles.Get(key)!.Add(new(flow, points, west, east, left, right, left * direction, stage, Math.Min(left, right), Math.Max(left, right)));
        }
        foreach (var bundle in bundles.Values)
        {
            if (splitBands)
            {
                foreach (var band in ElbowBands(bundle, clearance)) Spread(band);
            }
            else Spread(bundle.Where(a => bundle.Any(b => !ReferenceEquals(b, a) && Math.Min(a.High, b.High) > Math.Max(a.Low, b.Low) - clearance)).ToList());
        }

        void Spread(List<Track> busy)
        {
            if (busy.Count is < 2 or > 4) return;
            var (left, right, mid) = StageGap(busy[0].Stage);
            var center = compact ? Js.Round(mid) : mid;
            Js.Sort(busy, (a, b) => a.Rank - b.Rank);
            // A third elbow can meet the fan at the same height from the
            // opposite column. Reserve an outside track for it so the two
            // rounded ends stay separate and cross only on straight segments.
            if (busy.Count == 2)
            {
                var (a, b) = (busy[0], busy[1]);
                if (bundles.Get(a.Stage * 2 + (a.Left < a.Right ? 1 : 0)) is { Count: 1 } opposite)
                {
                    var other = opposite[0];
                    if (other.Left == a.Right && a.West == b.West && other.East == b.East
                        && Linked(routable, other.West.Id, a.East.Id)) busy.Insert(0, other);
                    else if (other.Right == b.Left && a.East == b.East && other.West == a.West
                        && Linked(routable, b.West.Id, other.East.Id)) busy.Add(other);
                }
            }
            var pitch = Math.Min(compact ? 8 : 14, (right - left - 16) / (busy.Count - 1));
            for (var i = 0; i < busy.Count; i++)
            {
                var (flow, track) = (busy[i].Flow, busy[i].Points);
                Pt start = track[0], end = track[3];
                var x = CaptionRail(flow, busy[0].Stage) ?? center + (i - (busy.Count - 1) / 2.0) * pitch;
                if (Math.Min(Math.Abs(x - start.X), Math.Abs(x - end.X)) < 16) continue;
                pathCache.Set(flow, Routed([start, new(x, start.Y), new(x, end.Y), end]));
            }
        }
    }
}
