using System.Text.Json.Nodes;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;
using static Archify.Net.DataflowFields;

namespace Archify.Net;

// dataflow-routing.mjs at v3.5.0, createDataflowRouting. A probe build (a bypass candidate) seeds `pathCache` from the
// baseline's routes and skips the repair and reorder phases (`automaticShowcase && !probe`).
internal sealed partial class DataflowCompilation
{
    const double ENDPOINT_STUB = 24, RETURN_GAP = 20;
    // A straight read/write caption starts 5px from its shaft. Leave
    // another 4px beyond its mask for a branch on the same face.
    const double CAPTION_SPACE = 5 + Layout.LabelH + 4, PORT_SPACING = 18;
    static readonly string[] ReorderPinKeys = ["fromSide", "toSide", "labelAt", "labelDx", "labelDy", "labelSegment"];

    JsMap<JsonObject, RoutedPath> pathCache = new();
    JsMap<JsonObject, SpreadPorts> automaticPorts = new();
    readonly JsSet<JsonObject> resolvedCrossoverFlows = new();
    List<JsonObject> routable = [];

    readonly Channels trackSides = new();
    Channels? fanSides;
    bool refitting, separateTracks, hasDenseSplit;
    // A bypass leaves the card inset before it reaches the stage border.
    double gutterReach = ENDPOINT_STUB, inletPitch, returnHeight;
    readonly List<(List<PortItem> Items, Box Node, double Pitch)> returnFaces = [];
    readonly JsSet<string> bypassEnds = new();
    JsSet<JsonObject> earlyTurns = new();
    readonly JsMap<string, List<PortEnd>> portGroups = new();

    // A rail another flow occupies (dataflow-labels.mjs): `{ relation, points, clearance, overlap }`.
    sealed record OccupiedRail(JsonObject Relation, List<Pt> Points, double Clearance, double Overlap);

    double InletSpacing(string? id) => input.WideInlet?.Any(f => f.From() == id || f.To() == id) == true ? inletPitch : 0;

    // createDataflowRouting: its construction-time phases, in order.
    void CreateRouting()
    {
        refitting = HasLabelGutters();
        gutterReach = refitting ? Layout.CardInset + Layout.TrackGap : ENDPOINT_STUB;
        foreach (var (flow, track) in lanes?.Entries ?? []) trackSides.Set(flow, (track.FromSide, track.ToSide));
        if (lanes is null) foreach (var (flow, sides) in channels?.Entries ?? []) trackSides.Set(flow, sides);
        fanSides = input.AutomaticTracks && trackSides.Count == 0
            && authoredNodes.All(node => !node.ContainsKey("height") && !node.ContainsKey("yOffset"))
            ? IncomingFans.CenterFanStages(nodes, flows) : null;
        separateTracks = plan.Mode is "separate" or "compact";
        if (separateTracks) DataflowTracks.ReserveBypasses(flows, nodes, trackSides, flow => FlowSides(flow, null));
        if (outside?.Over is { } over) trackSides.Set(over, ("top", "top"));
        // The other diagonal now has the gutter to itself. Release its row
        // channel so an in-stage transfer can keep both centre ports.
        if (outside?.Inner is { } inner) trackSides.Delete(inner);
        if (outside?.Onward is { } onward) automaticSourceSides.Set(onward, outside.Sides!.Value.ToSide);
        if (turn is not null)
        {
            trackSides.Delete(turn.Out);
            trackSides.Delete(turn.Back);
        }
        // A row channel frees one receiver. The other still has two incoming
        // chevrons, so reserve their full pitch on both sides of the inlet.
        inletPitch = input.WideInlet is { } wide ? Js.MaxOf(wide.Select(f => PortPitch(FlowStrokeWidth(f), true))) : 0;
        returnHeight = 2 * (16 + CAPTION_SPACE + (returns is not null ? PORT_SPACING / 2 : 0));

        var denseFans = new JsMap<int, List<(Box Node, double Limit)>>();
        // Seven incoming arrows cannot fit on a 58px box after the corner gutters.
        // Use spare row space around its centre, so clear same-row outputs stay
        // straight. Explicit geometry and incident route/label pins stay authoritative.
        if (automaticShowcase) GrowCrowdedNodes(denseFans);
        // Share small increases across the grid. For taller cards, match the
        // spacing of equally busy splits and joins without growing other cards.
        if (refitting)
        {
            var cards = nodes.Values.ToList();
            if (cards.All(node => node.Height <= 64))
            {
                var height = Js.MaxOf(cards.Select(node => node.Height));
                foreach (var node in cards)
                {
                    node.Height = height;
                    node.Y = node.Cy - height / 2;
                }
            }
            else
            {
                foreach (var group in denseFans.Values)
                {
                    var target = Js.MaxOf(group.Select(item => item.Node.Height));
                    foreach (var (node, limit) in group)
                    {
                        var next = Math.Min(target, limit);
                        if (next <= node.Height) continue;
                        node.Height = next;
                        node.Y = node.Cy - next / 2;
                    }
                }
            }
        }
        if (input.Fans is not null) IncomingFans.ReserveVerticalGaps(nodes, flows);

        // A free side can be tried against the finished diagram. Preserve other
        // port slots and labels so an alternative cannot restart crowded routing. The baseline's
        // route records (and their points lists) are shared; the probe's own flow gets its proposal.
        if (probe is not null)
        {
            foreach (var (flow, route) in probe.Baseline.Routes!.Entries)
                pathCache.Set(flow, ReferenceEquals(flow, probe.Flow) ? Routed(probe.Points)
                    : probe.Proposal.Moves?.Get(flow) is { } moved ? Routed(moved) : route.Routed);
        }

        // The shared default of 14px packs two 10px arrowheads on top of each other.
        // Raise the ceiling so a side that has room spreads them; a short side still
        // clamps to usable/(n-1) and keeps the previous layout.
        automaticPorts = Geometry.AutomaticPortSpread(dataflow["flows"], nodes, maxSpacing: PORT_SPACING,
            sideFor: (flow, endpoint) => endpoint == "source" ? FlowSides(flow).FromSide : FlowSides(flow).ToSide,
            compareTies: input.CompareTies ?? StackOrder,
            // A returning branch can share a side with an incoming arrow.
            // Separate their dot and arrowhead without moving unrelated ports.
            spacingFor: outside is null && input.WideInlet is null ? null : (a, b) => Math.Max(
                ReferenceEquals(a, outside?.Flow) || ReferenceEquals(b, outside?.Flow) ? CAPTION_SPACE : PORT_SPACING,
                InletSpacing(a.From() == b.From() || a.From() == b.To() ? a.From() : a.To())),
            orderFor: PortOrder);
        // The default port order is by peer and then flow id on both faces.
        // Mirror one face on the two diagonals where this would cross the pair.
        if (turn?.Reverse == true && automaticPorts.Get(turn.Out) is { From: { } a } outPorts && automaticPorts.Get(turn.Back) is { To: { } b } backPorts)
            (outPorts.From, backPorts.To) = (a with { X = b.X }, b with { X = a.X });

        routable = flows.Where(flow => Has(flow.Str("from")) && Has(flow.Str("to"))).ToList();
        if (automaticShowcase && probe is null)
        {
            foreach (var flow in routable)
            {
                foreach (var field in new[] { "from", "to" })
                {
                    var sides = FlowSides(flow);
                    var side = field == "from" ? sides.FromSide : sides.ToSide;
                    var key = Key(flow.Str(field), side);
                    if (!portGroups.Has(key)) portGroups.Set(key, []);
                    portGroups.Get(key)!.Add(new(flow, field, side));
                }
            }
        }
        if (lanes is not null) OrderedLanes.AlignLanePorts(lanes, flows, nodes, automaticPorts, PORT_SPACING, plan.Mode == "centered" ? portGroups : null);
        if (channels?.Count > 1) DataflowTracks.SeparateChannelEnds(channels, nodes, automaticPorts, PORT_SPACING);
        CenterReturnFaces();
        if (probe is null && (separateTracks || verticalPairs is not null))
            earlyTurns = DataflowTracks.AlignReturnTracks(flows, nodes, automaticPorts, FlowSides, separateTracks, verticalPairs);

        // Only the final caption retry compares label ownership as well as
        // crossings. Wait for that check before reusing disjoint tracks.
        if (separateTracks && probe is null)
            DataflowTracks.SeparateElbows(routable, nodes, PathFor, pathCache, plan.SplitCorners ? 4 : 0, exchanges is not null, input.Fans is not null || plan.Mode == "compact");

        // Preset paths can cross unrelated flows. Prefer a short clear detour, but
        // give resolved crossings the same finite reading cost as Architecture rather
        // than forcing a perimeter excursion. Crossings with authored routes still
        // need a clear detour; only actual automatic/automatic crosses get halos.
        if (automaticShowcase && probe is null) RepairAutomaticRoutes();

        // Route detours can reverse the direction used to sort a shared node's ports.
        // Reorder the existing slots by the first turn of the settled route, only when
        // the whole automatic group becomes shorter without adding any intersection.
        if (automaticShowcase && probe is null)
        {
            ReorderAutomaticPorts();
            SeparateInletShafts();
        }
        if (input.Fans is not null && probe is null)
            IncomingFans.SpreadIncoming(input.Fans, new(routable, nodes, PathFor, pathCache, FlowSides, (flow, points) => IntrudesNode(flow, points), viewBox, Length));
    }

    // A branch passing a sibling needs the outer slot. Keep the main
    // branch inside at a tied port, mirroring the fork at the inlet.
    double StackOrder(JsonObject a, JsonObject b)
    {
        var hub = a.From() == b.From() ? a.From() : a.To() == b.To() ? a.To() : null;
        if (hub is null || !bypassEnds.Has(hub)) return 0;
        double main = (b.Emphasis() ? 1 : 0) - (a.Emphasis() ? 1 : 0);
        var inlet = nodes.Get(hub)!.Stage() == 0 && new[] { a, b }.All(f => nodes.Get(f.From())!.Stage() == nodes.Get(f.To())!.Stage());
        return inlet ? -main : main;
    }

    double? PortOrder(JsonObject flow, string end, string side)
    {
        if (lanes?.Get(flow) is { } lane) return end == "source" ? lane.Source : lane.Target;
        if (ReferenceEquals(outside?.Flow, flow) && outside!.Sides is not null && outside.Inner is null) return double.PositiveInfinity;
        if (!separateTracks || (side != "left" && side != "right")) return null;
        Box from = nodes.Get(flow.From())!, to = nodes.Get(flow.To())!;
        var (node, other) = end == "source" ? (from, to) : (to, from);
        // On a tie the nearer destination turns first. With default
        // rows, at most four stage steps cannot reverse the row order.
        return other.Cy + Sign(node.Cy - other.Cy) * Math.Abs(node.Stage() - other.Stage());
    }

    // Keep the pair within reach of the opposite face before mirroring it.
    // Only the outside branch needs the full caption gap.
    void CenterReturnFaces()
    {
        Pt? PointOf(PortItem item) => item.Incoming ? automaticPorts.Get(item.Flow!)?.To : automaticPorts.Get(item.Flow!)?.From;
        void Move(PortItem item, double y)
        {
            var ports = automaticPorts.Get(item.Flow!)!;
            if (item.Incoming) ports.To = ports.To!.Value with { Y = y };
            else ports.From = ports.From!.Value with { Y = y };
        }
        foreach (var (items, node, pitch) in returnFaces)
        {
            if (returns is not null)
            {
                // Align the paired ports even when both faces have extra branches.
                // Reserve at most one outside slot above and one below.
                if (!items.All(item => PointOf(item) is not null)) continue;
                var pair = items.Where(item => exchanges!.Has(item.Flow!)).ToList();
                Js.Sort(pair, (a, b) => PointOf(a)!.Value.Y - PointOf(b)!.Value.Y);
                var branches = items.Where(item => !exchanges!.Has(item.Flow!)).ToList();
                if (branches.Count == 2 && (PointOf(branches[0])!.Value.Y - node.Cy) * (PointOf(branches[1])!.Value.Y - node.Cy) >= 0) continue;
                foreach (var branch in branches)
                    Move(branch, node.Cy + (PointOf(branch)!.Value.Y < node.Cy ? -1 : 1) * (CAPTION_SPACE + PORT_SPACING / 2));
                Move(pair[0], node.Cy - PORT_SPACING / 2);
                Move(pair[1], node.Cy + PORT_SPACING / 2);
                continue;
            }
            foreach (var item in items)
                if (PointOf(item) is { } point)
                    Move(item, node.Cy + Sign(point.Y - node.Cy) * (exchanges!.Has(item.Flow!) ? Math.Min(PORT_SPACING, pitch) : CAPTION_SPACE));
        }
    }

    // Grows crowded nodes (autoHeightInset).
    void GrowCrowdedNodes(JsMap<int, List<(Box Node, double Limit)>> denseFans)
    {
        // `{ ...node }` snapshots: neighbours are measured against the original bounds (and upstream's stored `cy`).
        var originalBoxes = nodes.Values.Select(node => (node.Id, node.X, node.Width, node.Cy, node.Height)).ToList();
        var rowBudget = Js.MinOf(Layout.RowTops.Skip(1).Select((y, index) => y - Layout.RowTops[index]), double.PositiveInfinity) - Layout.NodeGap;
        foreach (var authored in authoredNodes)
        {
            if (authored.ContainsKey("height") || authored.ContainsKey("yOffset")) continue;
            var node = NodeOf(authored.Str("id"))!;
            var incident = flows.Where(flow => flow.Str("from") == node.Id || flow.Str("to") == node.Id).ToList();
            if (incident.Any(HasPinnedFlowGeometry)) continue;
            var left = new List<PortItem>();
            var right = new List<PortItem>();
            List<PortItem>? SideItems(string side) => side == "left" ? left : side == "right" ? right : null;   // sides[side]?.push
            foreach (var flow in incident)
            {
                if (NodeOf(flow.Str("from")) is not { } from || NodeOf(flow.Str("to")) is not { } to) continue;
                if (input.AutomaticTracks && DataflowTracks.SpansSibling(from, to, nodes)) bypassEnds.Add(node.Id);
                // A finished-route bypass may redistribute ports on these boxes.
                // Use the original sides when measuring the boxes themselves.
                var (fromSide, toSide) = FlowSides(flow, null);
                if (flow.Str("from") == node.Id) SideItems(fromSide)?.Add(new(flow, false, FlowStrokeWidth(flow)));
                if (flow.Str("to") == node.Id) SideItems(toSide)?.Add(new(flow, true, FlowStrokeWidth(flow)));
            }
            // Four ports leave less than 10px between centres on a standard card.
            var face = left.Count > right.Count ? left : right;
            var isDenseFan = refitting && input.AutomaticTracks && face.Count >= 4 && face.All(item => item.Incoming == face[0].Incoming);
            List<PortItem>[] sides = [left, right];   // Object.values(sides)
            // Each outside branch on a read/write face needs a caption and two
            // clearances between its port and the nearer of the paired ports.
            var crowded = exchanges is not { Count: > 0 } ? [] : sides.Where(items =>
            {
                if (items.Count != 3 && !(returns is not null && items.Count == 4)) return false;
                var pair = items.Where(item => exchanges.Has(item.Flow!)).ToList();
                return pair.Count == 2 && ReferenceEquals(exchanges.Get(pair[0].Flow!), pair[1].Flow);
            }).ToList();
            // Five departures leave only 6.5px per interval. Expand outgoing-only
            // splits only inside a verified refit candidate so shared-worker grids
            // keep their passing baseline if shifted ports introduce a crossing.
            var splitHeight = Js.MaxOf(sides.Select(items => !items.Any(item => item.Incoming) && items.Count >= 5 ? PortSpan(items, Layout.TrackGap) : 0), 0);
            var desired = Js.MaxOf([2 * Layout.PortInset + InletSpacing(node.Id), input.WideSplits ? splitHeight : 0,
                .. sides.Select(items => items.Any(item => item.Incoming) ? PortSpan(items) : 0)], node.Height);
            var neighbours = originalBoxes.Where(other => other.Id != node.Id
                && other.X < node.X + node.Width + Layout.NodeGap && other.X + other.Width + Layout.NodeGap > node.X).ToList();
            var limit = Js.MinOf(neighbours.Select(other =>
            {
                var distance = Math.Abs(other.Cy - node.Cy);
                // Split spare space with another growing box, and also respect a
                // taller authored neighbour. Use original bounds for stable ordering.
                return Math.Min(distance - Layout.NodeGap, 2 * distance - other.Height - 2 * Layout.NodeGap);
            }), Math.Min(rowBudget, 2 * (node.Cy - Layout.DiagramAreaTop)));
            if (Math.Min(splitHeight, limit) > node.Height) hasDenseSplit = true;
            var height = Math.Min(crowded.Count > 0 ? Math.Max(desired, returnHeight) : desired, limit);
            if (height >= returnHeight)
                foreach (var items in crowded) returnFaces.Add((items, node, (node.Height - 32) / 2));
            if (height > node.Height)
            {
                var inset = (height - node.Height) / 2;
                autoHeightInset.Set(node.Id, inset);
                node.Y -= inset;
                node.Height = height;
            }
            if (isDenseFan)
            {
                if (!denseFans.Has(face.Count)) denseFans.Set(face.Count, []);
                denseFans.Get(face.Count)!.Add((node, limit));
            }
        }
    }


    bool SupportsAutomaticCrossover(JsonObject flow) => automaticShowcase && !flow["via"].Truthy()
        && (!flow["route"].Truthy() || flow.Str("route") == "auto")
        && !flow.ContainsKey("channelX") && !flow.ContainsKey("channelY");

    static readonly IReadOnlyDictionary<string, Pt> Outward = new Dictionary<string, Pt>(StringComparer.Ordinal)   // lookup only
    {
        ["left"] = new(-24, 0), ["right"] = new(24, 0), ["top"] = new(0, -24), ["bottom"] = new(0, 24),
    };

    List<Pt> OuterApproach(Pt start, Pt end, (string FromSide, string ToSide) sides, double gap)
    {
        var x = end.X + (sides.ToSide == "right" ? gutterReach : -gutterReach);
        var y = start.Y + (sides.FromSide == "top" ? -gap : gap);
        return [new(start.X, y), new(x, y), new(x, end.Y)];
    }

    // The detour of `outside.flow` around a stage, a column or the grid.
    List<Pt> OutsideVia(Box from, Box to, Pt start, Pt end)
    {
        if (outside!.Inner is not null)
        {
            var (fromSide, toSide) = outside.Sides!.Value;
            return fromSide == "left"
                ? Enumerable.Reverse(OuterApproach(end, start, (toSide, fromSide), RETURN_GAP)).ToList()
                : OuterApproach(start, end, (fromSide, toSide), RETURN_GAP);
        }
        if (outside.Sides is not null)
        {
            var y = Js.MaxOf(nodes.Values.Where(node => (from.Stage() - node.Stage()) * (to.Stage() - node.Stage()) <= 0)
                .Select(node => node.Y + node.Height)) + RETURN_GAP;
            // Keep perimeter skips compact. Only an interior skip has two gutters.
            var direction = Sign(to.Stage() - from.Stage());
            bool HasStage(double index) => index >= 0 && index < stages.Count && index == Math.Floor(index);
            var interior = HasStage(from.Stage() - direction) && HasStage(to.Stage() + direction);
            var side = (interior ? gutterReach : ENDPOINT_STUB) * direction;
            return [new(start.X - side, start.Y), new(start.X - side, y), new(end.X + side, y), new(end.X + side, end.Y)];
        }
        var reach = !refitting ? PORT_SPACING : outside.Internal ? Layout.PortInset : ENDPOINT_STUB;
        var rail = outside.Side == "left" ? Math.Min(start.X, end.X) - reach : Math.Max(start.X, end.X) + reach;
        return [new(rail, start.Y), new(rail, end.Y)];
    }

    // routeVia. A `flow.via` route is the authored points (their indices ride along for validation).
    List<Pt> RouteVia(JsonObject flow, Box from, Box to, Pt start, Pt end)
    {
        if (flow["via"].Truthy()) return flow["via"].AsArrayOrEmpty().Select(J.PtOf).ToList();
        if (lanes?.Get(flow) is { } lane) return OrderedLanes.LaneVia(lane, start, end, nodes, RETURN_GAP);
        if (probe is null && ReferenceEquals(outside?.Flow, flow)) return OutsideVia(from, to, start, end);
        if (trackSides.Has(flow))
        {
            var track = trackSides.Get(flow);
            if (track.ToSide is "left" or "right") return OuterApproach(start, end, track, ENDPOINT_STUB);
            var y = ReferenceEquals(outside?.Over, flow) ? Math.Min(start.Y, end.Y) - 18
                : channels?.Has(flow) == true ? (start.Y + end.Y) / 2
                : track.FromSide == track.ToSide ? DataflowTracks.BypassRail(start, end, track.FromSide)
                : end.Y - Sign(end.Y - start.Y) * 16;
            return [new(start.X, y), new(end.X, y)];
        }
        if (earlyTurns.Has(flow))
        {
            var x = start.X + Sign(end.X - start.X) * 16;
            return [new(x, start.Y), new(x, end.Y)];
        }
        var route = flow["route"].Truthy() ? flow.Str("route") : "auto";
        switch (route)
        {
            case "straight":
                return [];
            case "vertical-channel":
            {
                var x = flow.Num("channelX") ?? start.X + (end.X > start.X ? 44 : -44);
                return [new(x, start.Y), new(x, end.Y)];
            }
            case "bottom-channel":
            {
                var y = flow.Num("channelY") ?? Math.Max(from.Y + from.Height, to.Y + to.Height) + 26;
                return [new(start.X, y), new(end.X, y)];
            }
            case "top-channel":
            {
                var y = flow.Num("channelY") ?? Math.Min(from.Y, to.Y) - 24;
                return [new(start.X, y), new(end.X, y)];
            }
            default:
            {
                var (fromSide, toSide) = FlowSides(flow);
                var fromVertical = fromSide is "top" or "bottom";
                var toVertical = toSide is "top" or "bottom";
                var acrossDelta = fromVertical && toVertical ? Math.Abs(start.X - end.X) : Math.Abs(start.Y - end.Y);
                if (automaticShowcase && acrossDelta > 0.0001 && acrossDelta < 16)
                {
                    // Spread ports can differ by only 7px/14px. Reuse the bounded bridge
                    // rather than emit a midpoint turn below our own rhythm floor.
                    var bridge = Geometry.AutomaticPortRhythmBridge(start, end, fromSide, toSide,
                        accept: points => !nodes.Values.Any(node => node.Id != from.Id && node.Id != to.Id
                            && SegmentsOf(points).Any(segment => Geometry.SegmentIntersectsRect(segment, node, 2))));
                    if (bridge is not null) return bridge.GetRange(1, bridge.Count - 2);   // bridge.slice(1, -1)
                }
                if (fromVertical != toVertical)
                {
                    // Perpendicular sides meet at one corner when both endpoints face it;
                    // otherwise each leaves through a short stub before the corner.
                    Pt Stub(Pt point, string side) => Outward.TryGetValue(side, out var o) ? new(point.X + o.X, point.Y + o.Y) : new(double.NaN, double.NaN);
                    var startStub = Stub(start, fromSide);
                    var endStub = Stub(end, toSide);
                    List<List<Pt>> candidates =
                    [
                        [fromVertical ? new(start.X, end.Y) : new(end.X, start.Y)],
                        [startStub, new(startStub.X, endStub.Y), endStub],
                        [startStub, new(endStub.X, startStub.Y), endStub],
                    ];
                    var found = candidates.FirstOrDefault(candidate =>
                    {
                        var points = Geometry.NormalizeRoutePoints([start, .. candidate, end]);
                        return Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                            && !nodes.Values.Any(node => SegmentsOf(points).Where((segment, index) =>
                                Geometry.SegmentIntersectsRect(segment, node, 2)
                                && !((node.Id == from.Id && index == 0) || (node.Id == to.Id && index == points.Count - 2))).Any());
                    });
                    if (found is not null) return found;
                }
                if (automaticShowcase && fromVertical && toVertical)
                {
                    if (Math.Abs(start.X - end.X) < 0.0001) return [];
                    var midY = (start.Y + end.Y) / 2;
                    if (turn?.Parallel == true && (ReferenceEquals(flow, turn.Out) || ReferenceEquals(flow, turn.Back)))
                    {
                        // The two port pairs have the same left-to-right order.
                        // Turn the inside track first, mirrored on a rising pair.
                        var diagonal = Sign((end.Y - start.Y) * (end.X - start.X));
                        midY -= diagonal * Sign(start.X - from.Cx) * (Layout.LabelH / 2 + 2);
                    }
                    return [new(start.X, midY), new(end.X, midY)];
                }
                if (Math.Abs(start.Y - end.Y) < 4) return [];
                if (CaptionRail(flow, Math.Min(from.Stage(), to.Stage())) is { } captionRail
                    && captionRail > Math.Min(start.X, end.X) + 16 && captionRail < Math.Max(start.X, end.X) - 16)
                    return [new(captionRail, start.Y), new(captionRail, end.Y)];
                var midX = start.X + (end.X - start.X) / 2;
                // Across several stages the midpoint can fall inside a middle stage's
                // node; then turn in the clear inter-stage gap nearest to it.
                var gapXs = Enumerable.Range(0, Math.Max(0, stages.Count - 1)).Select(index => StageGap(index).Center)
                    .Where(x => x > Math.Min(start.X, end.X) && x < Math.Max(start.X, end.X)).ToList();
                Js.Sort(gapXs, (left, right) => Math.Abs(left - midX) - Math.Abs(right - midX));
                double? turnX = null;
                foreach (var x in (double[])[midX, .. gapXs])
                {
                    List<Pt> points = [start, new(x, start.Y), new(x, end.Y), end];
                    if (!nodes.Values.Any(node => node.Id != from.Id && node.Id != to.Id
                        && SegmentsOf(points).Any(segment => Geometry.SegmentIntersectsRect(segment, node, 2))))
                    {
                        turnX = x;
                        break;
                    }
                }
                var tx = turnX ?? midX;
                return [new(tx, start.Y), new(tx, end.Y)];
            }
        }
    }

    // `flowSides(flow, bypass = probe)`.
    (string FromSide, string ToSide) FlowSides(JsonObject flow) => FlowSides(flow, probe);

    (string FromSide, string ToSide) FlowSides(JsonObject flow, Probe? bypass)
    {
        if (bypass is not null && ReferenceEquals(bypass.Flow, flow)) return bypass.Proposal.Sides ?? (bypass.Side, bypass.Side);
        if (bypass is not null && bypass.Baseline.Routes!.Get(flow) is { } baselineRoute) return baselineRoute.Sides;
        if (ReferenceEquals(outside?.Flow, flow)) return outside!.Faces;
        if (ReferenceEquals(turn?.Out, flow)) return (turn!.HubSide, turn.PeerSide);
        if (ReferenceEquals(turn?.Back, flow)) return (turn!.PeerSide, turn.HubSide);
        if (trackSides.Has(flow)) return trackSides.Get(flow);
        if (fanSides?.Has(flow) == true) return fanSides.Get(flow);
        var from = NodeOf(flow.Str("from"))!;
        var to = NodeOf(flow.Str("to"))!;
        return (
            Geometry.ChosenSide(flow.Str("fromSide"), automaticSourceSides.Get(flow) is { Length: > 0 } side ? side : Geometry.LegacyDefaultFromSide(from, to)),
            Geometry.ChosenSide(flow.Str("toSide"), Geometry.LegacyDefaultToSide(from, to)));
    }

    List<Pt> PathPoints(JsonObject flow) => PathFor(flow).Points;

    // pathFor.
    RoutedPath PathFor(JsonObject flow)
    {
        if (pathCache.Get(flow) is { } cached) return cached;
        var from = NodeOf(flow.Str("from"))!;
        var to = NodeOf(flow.Str("to"))!;
        var ports = automaticPorts.Get(flow);
        var (fromSide, toSide) = FlowSides(flow);
        var start = ports?.From ?? Geometry.Anchor(from, fromSide);
        var end = ports?.To ?? Geometry.Anchor(to, toSide);
        if (automaticShowcase && !flow.ContainsKey("labelDx") && !flow.ContainsKey("labelDy") && !flow.ContainsKey("labelSegment"))
            (start, end) = AlignAutomaticPorts(flow, from, to, start, end, fromSide, toSide, ports);
        // Drop consecutive duplicate points so a purely vertical (or horizontal)
        // auto-route never emits a zero-length final segment — SVG derives
        // marker-end orientation from the last segment, and a degenerate segment
        // leaves the arrowhead angle undefined (see #169).
        var via = RouteVia(flow, from, to, start, end);
        var authoredVia = flow["via"].Truthy();
        List<(Pt Point, int Via)> rawPoints = [(start, -1), .. via.Select((point, index) => (point, authoredVia ? index : -1)), (end, -1)];
        var points = new List<Pt>();
        var viaIndex = new List<int>();
        foreach (var (p, tag) in rawPoints)
        {
            if (points.Count == 0 || Math.Abs(p.X - points[^1].X) > 0.0001 || Math.Abs(p.Y - points[^1].Y) > 0.0001)
            {
                points.Add(p);
                viaIndex.Add(tag);
            }
        }
        // Guard against an all-degenerate route (e.g. start === end): keep both
        // endpoints so the path is still well-formed even if the marker is hidden.
        if (points.Count < 2) { points.Add(end); viaIndex.Add(-1); }
        var routed = new RoutedPath(Geometry.PolylinePath(points), points, authoredVia ? viaIndex : null);
        pathCache.Set(flow, routed);
        return routed;
    }

    // alignAutomaticFacingPorts inside pathFor.
    (Pt Start, Pt End) AlignAutomaticPorts(JsonObject flow, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, SpreadPorts? ports)
    {
        // Keep a long transfer in its sorted slot. Requiring 18px at
        // the unchanged end can force a bridge across its neighbours.
        var sortedSkip = separateTracks && Math.Abs(from.Stage() - to.Stage()) > 1 && !HasPinnedFlowGeometry(flow);
        var slotGap = sortedSkip ? 10 : refitting ? Layout.TrackGap : PORT_SPACING;
        // A wider receiving slot may sit beyond the usual bridge limit.
        // Let its free source align, keeping both corner and port checks.
        var maxDelta = ports?.To is not null && from.Row() == to.Row() && InletSpacing(to.Id) > PORT_SPACING ? inletPitch : 16;
        return Geometry.AlignAutomaticFacingPorts(flow, from, to, start, end, fromSide, toSide, ports, maxDelta: maxDelta, accept: points =>
        {
            if (nodes.Values.Any(node => node.Id != from.Id && node.Id != to.Id
                && Geometry.SegmentIntersectsRect(new(points[0], points[1]), node, 2))) return false;
            // A pinned route still occupies its endpoint. Check both ends: on a
            // short crowded side, keeping the bridge also preserves space for
            // labels between neighbouring branches.
            foreach (var (rect, side, point) in new[] { (from, fromSide, points[0]), (to, toSide, points[1]) })
            {
                foreach (var other in flows)
                {
                    if (ReferenceEquals(other, flow) || !Has(other.Str("from")) || !Has(other.Str("to"))) continue;
                    foreach (var field in new[] { "from", "to" })
                    {
                        if (other.Str(field) != rect.Id) continue;
                        var otherSides = FlowSides(other);
                        if ((field == "from" ? otherSides.FromSide : otherSides.ToSide) != side) continue;
                        var spread = automaticPorts.Get(other);
                        var occupied = (field == "from" ? spread?.From : spread?.To) ?? Geometry.Anchor(rect, side);
                        var unchanged = point == ports?.From || point == ports?.To;
                        var spacing = unchanged && !HasPinnedFlowGeometry(other) ? slotGap : PORT_SPACING;
                        if (Js.Hypot(point.X - occupied.X, point.Y - occupied.Y) < spacing - 0.0001) return false;
                    }
                }
            }
            return true;
        });
    }

    // related.
    static bool Related(JsonObject left, JsonObject right) =>
        new[] { left.Str("from"), left.Str("to") }.Any(id => id == right.Str("from") || id == right.Str("to"));

    // A forward-collinear via is interior to the drawn line. Keep the original
    // points for rendering and labelSegment, and merge only for route analysis.
    static List<Segment> CrossingSegments(IReadOnlyList<Pt> points) => SegmentsOf(Geometry.NormalizeRoutePoints(points));

    // intersectionCount over normalized routes.
    static int IntersectionCount(IReadOnlyList<Pt> points, IReadOnlyList<Pt> otherPoints)
    {
        var pts = Geometry.NormalizeRoutePoints(points);
        var otherPts = Geometry.NormalizeRoutePoints(otherPoints);
        var count = 0;
        for (var i = 0; i < pts.Count - 1; i += 1)
            for (var j = 0; j < otherPts.Count - 1; j += 1)
                if (Geometry.ProperSegmentIntersection(pts[i], pts[i + 1], otherPts[j], otherPts[j + 1]) is not null) count += 1;
        return count;
    }


    bool Crosses(JsonObject left, JsonObject right) => IntersectionCount(PathFor(left).Points, PathFor(right).Points) > 0;
    List<JsonObject> Unrelated(JsonObject flow) => routable.Where(other => !ReferenceEquals(other, flow) && !Related(flow, other)).ToList();
    static double Length(IReadOnlyList<Pt> points)
    {
        var sum = 0.0;
        for (var i = 0; i < points.Count - 1; i += 1)
        {
            sum += Math.Abs(points[i + 1].X - points[i].X);
            sum += Math.Abs(points[i + 1].Y - points[i].Y);
        }
        return sum;
    }

    // The grid adds 2px clearance and tries tracks 1px outside it.
    // Match its outer tracks to the handoff and return distances.
    double DetourX => refitting ? gutterReach - 3 : 12;
    double DetourY => refitting ? RETURN_GAP - 3 : 12;

    bool IntrudesNode(JsonObject flow, IReadOnlyList<Pt> points, bool movingTrack = false)
    {
        var trackGap = refitting || (input.AutomaticTracks && movingTrack) ? Layout.TrackGap - 0.0001 : 2;
        return nodes.Values.Any(node => SegmentsOf(points).Where((segment, index) =>
            Geometry.SegmentIntersectsRect(segment, node, node.Id == flow.Str("from") || node.Id == flow.Str("to") ? 2 : trackGap)
            && !((node.Id == flow.Str("from") && index == 0) || (node.Id == flow.Str("to") && index == points.Count - 2))).Any());
    }


    bool SharesCorridor(JsonObject flow, List<Pt> points, JsSet<JsonObject>? deferred = null) => Unrelated(flow).Any(other =>
    {
        var occupied = deferred is not null && deferred.Has(other)
            ? EndpointStubs(other).Select(stub => (List<Pt>)[stub.Start, stub.End]).ToList()
            : [PathFor(other).Points];
        return occupied.Any(otherPoints => Geometry.CollectAmbiguousCorridors(
            [new RoutedRelation(points, flow), new RoutedRelation(otherPoints, other)]).Count > 0);
    });


    List<Segment> EndpointStubs(JsonObject flow)
    {
        var points = PathFor(flow).Points;
        var (fromSide, toSide) = FlowSides(flow);
        static Pt Direction(string side) => side switch { "left" => new(-1, 0), "right" => new(1, 0), "top" => new(0, -1), _ => new(0, 1) };
        return new[] { (points[0], fromSide), (points[^1], toSide) }.Select(e =>
            new Segment(e.Item1, new(e.Item1.X + Direction(e.Item2).X * ENDPOINT_STUB, e.Item1.Y + Direction(e.Item2).Y * ENDPOINT_STUB))).ToList();
    }


    List<JsonObject> CrossingFlows(JsonObject flow, IReadOnlyList<Pt> points) =>
        Unrelated(flow).Where(other => IntersectionCount(points, PathFor(other).Points) > 0).ToList();
    double ReadingCost(JsonObject flow, IReadOnlyList<Pt> points) =>
        Length(points) + Math.Max(0, points.Count - 2) * 48 + CrossingFlows(flow, points).Count * 160;

    // Check nearby simple corridors before accepting a grid detour. Coordinate
    // thinning can discard an open two-bend corridor beside an occupied one.
    // Bound these candidates; the grid still handles routes around obstacles.
    List<List<Pt>> CompactCorridors(JsonObject flow, IReadOnlyList<Frame> frames, double[]? railBounds = null, IReadOnlyList<OccupiedRail>? occupiedRails = null,
        Pt? movedEnd = null)
    {
        occupiedRails ??= [];
        var (fromSide, toSide) = FlowSides(flow);
        var axis = fromSide == "right" && toSide == "left" ? 0
            : fromSide == "left" && toSide == "right" ? 0
            : fromSide == "bottom" && toSide == "top" ? 1
            : fromSide == "top" && toSide == "bottom" ? 1 : -1;
        if (axis < 0) return [];
        var (start, end) = (PathFor(flow).Points[0], movedEnd ?? PathFor(flow).Points[^1]);
        var low = Math.Min(Ax(start, axis), Ax(end, axis)) + ENDPOINT_STUB;
        var high = Math.Max(Ax(start, axis), Ax(end, axis)) - ENDPOINT_STUB;
        if (low > high) return [];
        var middle = (low + high) / 2;
        var coordinates = new JsSet<double>();
        foreach (var value in (double[])[low, middle, high, .. railBounds ?? []]) coordinates.Add(value);
        foreach (var rail in occupiedRails)
        {
            var x = rail.Points[0].X;
            coordinates.Add(x - Math.Ceiling(rail.Clearance));
            coordinates.Add(x + Math.Ceiling(rail.Clearance));
        }
        var others = routable.Where(other => !ReferenceEquals(other, flow)).ToList();
        foreach (var other in others)
        {
            foreach (var segment in SegmentsOf(PathFor(other).Points))
            {
                if (Ax(segment.Start, axis) == Ax(segment.End, axis))
                {
                    coordinates.Add(Ax(segment.Start, axis) - 8);
                    coordinates.Add(Ax(segment.Start, axis) + 8);
                    if (railBounds is not null)
                    {
                        coordinates.Add(Ax(segment.Start, axis) - 24);
                        coordinates.Add(Ax(segment.Start, axis) + 24);
                    }
                }
            }
        }
        var values = coordinates.Where(value => value >= low && value <= high
            && (railBounds is null || (value >= railBounds[0] && value <= railBounds[1]))
            && occupiedRails.All(rail => Math.Abs(value - rail.Points[0].X) >= rail.Clearance)).ToList();
        Js.Sort(values, (a, b) => Js.Or(Math.Abs(a - middle) - Math.Abs(b - middle), railBounds is not null ? a - b : 0));
        return values.Take(16)
            .Select(value => Geometry.NormalizeRoutePoints([start, With(start, axis, value), With(end, axis, value), end]))
            .Where(points => Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                && !IntrudesNode(flow, points)
                && Geometry.CollectRouteRhythmIssues([new RoutedRelation(points)]).Count == 0
                && !Geometry.CollectBorderRuns([new RoutedRelation(points)], frames).Any(hit => railBounds is not null || hit.Side != "bottom")
                && CrossingFlows(flow, points).All(SupportsAutomaticCrossover)
                && !others.Any(other => Geometry.CollectAmbiguousCorridors(
                    [new RoutedRelation(points, flow), new RoutedRelation(PathFor(other).Points, other)],
                    includeSharedEndpoints: (_, _) => true).Count > 0))
            .ToList();
    }

    sealed record Detour(JsonObject Flow, RoutedPath Routed, double Cost);

    // The route repair (`automaticShowcase && !probe`).
    void RepairAutomaticRoutes()
    {
        // The stage bottoms are fitted below the final routes and labels later.
        // Reserve the fixed tops/sides now, extending sides past the search area.
        var routingBottom = Js.MaxOf([.. nodes.Values.Select(node => node.Y + node.Height), .. routable.SelectMany(flow => PathFor(flow).Points.Select(point => point.Y))],
            viewBox[1]) + DetourY + ENDPOINT_STUB;
        var routingFrames = stages.Select((stage, index) => StageFrame(stage, index) with { Height = routingBottom - Layout.StageY }).ToList();
        var stageBorders = routingFrames.SelectMany(frame => Geometry.FrameBorderSegments(frame).Where(border => border.Side != "bottom")).ToList();


        List<Pt>? GridDetour(JsonObject flow, bool allowAvoidedCrossings = false, JsSet<JsonObject>? deferred = null)
        {
            var points = PathFor(flow).Points;
            var (fromSide, toSide) = FlowSides(flow);
            var others = Unrelated(flow);
            var right = JointLabelRouting.ForwardStageLimit(flow, nodes, routingFrames);
            // Keep a detour a readable gap away from the nodes it passes; only its
            // own endpoints are held to the grid's 2-unit clearance.
            var obstacles = nodes.Values.Select(node => node.Id == flow.Str("from") || node.Id == flow.Str("to") ? (Rect)node : new Rect(
                node.X - DetourX, node.Y - DetourY, node.Width + DetourX * 2, node.Height + DetourY * 2)).ToList();
            var options = new GridRouteOptions(Clearance: 2, MaximumObstacleCount: 80, EndpointStubPx: fromSide is "left" or "right" ? gutterReach : ENDPOINT_STUB, MaximumGridNodes: 4096,
                AvoidedSegments: others.SelectMany(other => deferred is not null && deferred.Has(other) ? EndpointStubs(other) : CrossingSegments(PathFor(other).Points)).ToList(),
                AllowAvoidedCrossings: allowAvoidedCrossings, MinimumAvoidedOverlapPx: 8, RouteSeparationPx: 8, MinimumSegmentPx: 16, BendPenaltyPx: 48,
                Accept: path => path.All(p => p.X <= right));
            List<Pt> endpoints = [points[0], points[^1]];
            var detour = RouteQuality.ShortestOrthogonalGridRoute(points[0], points[^1], endpoints, obstacles, fromSide, toSide, options);
            // Frame constraints add coordinates to the grid. Keep an already-clear
            // route stable; only retry if this route actually borrows a frame side.
            if (detour is not null && Geometry.CollectBorderRuns([new RoutedRelation(detour.Points)], routingFrames).Any(hit => hit.Side != "bottom"))
                detour = RouteQuality.ShortestOrthogonalGridRoute(points[0], points[^1], endpoints, obstacles, fromSide, toSide, options with { BorderSegments = stageBorders });
            // The grid preserves both endpoint coordinates, even when their axes
            // are closer than its coalescing distance. Check the resulting route
            // before a cheaper micro jog can replace a readable port bridge.
            var normalized = detour is null ? null : Geometry.NormalizeRoutePoints(detour.Points);
            return normalized is not null && Geometry.CollectRouteRhythmIssues([new RoutedRelation(normalized)]).Count == 0 ? normalized : null;
        }

        Detour? DetourFor(JsonObject flow)
        {
            var points = PathFor(flow).Points;
            var normalized = GridDetour(flow);
            if (normalized is null) return null;
            // Reuse Architecture's finite reading cost: 48px per bend, 160px per
            // resolved crossing. A small clear detour still wins over a crossover.
            var currentCost = ReadingCost(flow, points);
            var detourCost = Length(normalized) + Math.Max(0, normalized.Count - 2) * 48;
            // A halo resolves an edge/edge crossing, never an edge through a node.
            // Keep the clear detour even when the obstructed preset costs less.
            var canResolve = SupportsAutomaticCrossover(flow) && CrossingFlows(flow, points).All(SupportsAutomaticCrossover)
                && !SharesCorridor(flow, points) && !IntrudesNode(flow, points);
            if (canResolve && detourCost >= currentCost) return null;
            return new(flow, Routed(normalized), detourCost - currentCost);
        }

        // A skipped stage/row or shared corridor can obstruct a preset without a
        // proper crossing. Repair those routes first; otherwise the crossing pass either
        // misses them or treats every neighbouring edge as an impenetrable wall.
        // Both bounded searches keep node clearance and separate corridors. Only
        // automatic/automatic crosses can use the shorter, halo-resolved option.
        // Repairing a later preset can free a corridor for an earlier one. An
        // already-obstructed automatic preset is not a settled corridor: two such
        // presets can cover each other's endpoint stubs. Defer those presets while
        // repairing one route, but reserve their endpoint stubs so they can still
        // leave and enter their nodes. Plan the others around that repaired route.
        // Supplied routes and routes already clear of nodes remain obstacles.
        // Node intrusions only decrease; stop as soon as no route improves. Final
        // validation still checks every route, including any unrepaired preset.
        for (var pass = 0; pass < routable.Count; pass += 1)
        {
            var repaired = false;
            foreach (var flow in routable)
            {
                if (!SupportsAutomaticCrossover(flow)) continue;
                var current = PathFor(flow).Points;
                if (!IntrudesNode(flow, current) && !SharesCorridor(flow, current)) continue;
                var (fromSide, toSide) = FlowSides(flow);
                List<List<Pt>> CandidatesFor(JsSet<JsonObject>? deferred) => new[] { GridDetour(flow, false, deferred), GridDetour(flow, true, deferred) }
                    .Where(points => points is not null
                        && Geometry.RouteHonorsEndpointSides(points, fromSide, toSide) && !IntrudesNode(flow, points)
                        && !SharesCorridor(flow, points, deferred) && CrossingFlows(flow, points).All(SupportsAutomaticCrossover))
                    .Select(points => points!).ToList();
                var candidates = CandidatesFor(null);
                if (candidates.Count == 0)
                {
                    var deferred = new JsSet<JsonObject>();
                    foreach (var other in Unrelated(flow).Where(other => SupportsAutomaticCrossover(other) && IntrudesNode(other, PathFor(other).Points))) deferred.Add(other);
                    if (deferred.Count > 0) candidates = CandidatesFor(deferred);
                }
                candidates.AddRange(CompactCorridors(flow, routingFrames));
                Js.Sort(candidates, (left, right) => ReadingCost(flow, left) - ReadingCost(flow, right));
                if (candidates.Count > 0 && PointsKey(candidates[0]) != PointsKey(current))
                {
                    pathCache.Set(flow, Routed(candidates[0]));
                    repaired = true;
                }
            }
            if (!repaired) break;
        }
        if (returns is not null)
            ReturnRouting.SplitVerticalReturns(returns, nodes, PathFor, pathCache, Length, (flow, points) => IntrudesNode(flow, points),
                (flow, points) => SharesCorridor(flow, points), (flow, points) => CrossingFlows(flow, points), SupportsAutomaticCrossover);
        // Resolve the most useful clear detour first. Remaining automatic crosses
        // get explicit halos; supplied geometry retains its crossing diagnostic.
        for (var pass = 0; pass < routable.Count; pass += 1)
        {
            var crossing = routable.Where(flow => SupportsAutomaticCrossover(flow) && Unrelated(flow).Any(other => Crosses(flow, other))).ToList();
            var options = crossing.Select(DetourFor).Where(option => option is not null).Select(option => option!).ToList();
            Js.Sort(options, (left, right) => left.Cost - right.Cost);
            var before = routable.Count(flow => Unrelated(flow).Any(other => Crosses(flow, other)));
            Detour? chosen = null;
            foreach (var option in options)
            {
                var previous = pathCache.Get(option.Flow)!;
                pathCache.Set(option.Flow, option.Routed);
                var after = routable.Count(other => Unrelated(other).Any(next => Crosses(other, next)));
                if (after < before) { chosen = option; break; }
                pathCache.Set(option.Flow, previous);
            }
            if (chosen is null) break;
        }
    }


    static bool FoldsBack(IReadOnlyList<Pt> points)
    {
        var segments = SegmentsOf(points);
        return segments.Where((segment, index) => segments.Skip(index + 2).Any(other => Geometry.SegmentIntersectsRect(segment, new Rect(
            Math.Min(other.Start.X, other.End.X), Math.Min(other.Start.Y, other.End.Y),
            Math.Abs(other.End.X - other.Start.X), Math.Abs(other.End.Y - other.Start.Y))))).Any();
    }

    bool ReorderPinned(JsonObject flow) => !SupportsAutomaticCrossover(flow) || ReorderPinKeys.Any(flow.ContainsKey);

    // Slot reorder by the first turn of the settled route (`automaticShowcase && !probe`).
    void ReorderAutomaticPorts()
    {
        var portFrames = stages.Select(StageFrame).ToList();

        static Pt? PortOf(SpreadPorts? ports, string field) => field == "from" ? ports?.From : ports?.To;
        var probes = 0;
        foreach (var group in portGroups.Values)
        {
            if (probes >= 16) break;
            if (group.Count < 2 || group.Count > 8
                || group.Any(item => ReorderPinned(item.Flow) || PortOf(automaticPorts.Get(item.Flow), item.Field) is null)) continue;
            var axis = group[0].Side is "left" or "right" ? 1 : 0;
            var currentRoutes = group.Select(item => (item.Flow, item.Field, Current: Geometry.NormalizeRoutePoints(PathFor(item.Flow).Points))).ToList();
            if (currentRoutes.Any(item => item.Current.Count < 2
                || item.Current.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y)))) continue;
            var items = currentRoutes.Select(item =>
            {
                var outward = item.Field == "from" ? item.Current : Enumerable.Reverse(item.Current).ToList();
                var coordinate = Ax(outward[0], axis);
                var turn = outward.Where(point => Math.Abs(Ax(point, axis) - coordinate) > 0.0001).Select(point => (double?)Ax(point, axis)).FirstOrDefault() ?? coordinate;
                return (item.Flow, item.Field, item.Current, Outward: outward, Coordinate: coordinate, Turn: turn);
            }).ToList();
            var slots = items.Select(item => item.Coordinate).ToList();
            Js.Sort(slots, (a, b) => a - b);
            var ordered = items.ToList();
            Js.Sort(ordered, (a, b) => Js.Or(a.Turn - b.Turn, a.Coordinate - b.Coordinate));   // `a.turn - b.turn || …`
            if (ordered.Select((item, index) => item.Coordinate == slots[index]).All(same => same)) continue;
            probes++;
            var proposal = new JsMap<JsonObject, List<Pt>>();
            var straightened = false;
            for (var index = 0; index < ordered.Count; index++)
            {
                var item = ordered[index];
                var outward = item.Outward.ToList();
                outward[0] = With(outward[0], axis, slots[index]);
                if (outward.Count > 2) outward[1] = With(outward[1], axis, slots[index]);
                var points = item.Field == "from" ? outward : Enumerable.Reverse(outward).ToList();
                var (fromSide, toSide) = FlowSides(item.Flow);
                List<Pt> direct = [points[0], points[^1]];
                if (Geometry.RouteHonorsEndpointSides(direct, fromSide, toSide)
                    && (direct[0].X == direct[1].X || direct[0].Y == direct[1].Y)) points = direct;
                points = Geometry.NormalizeRoutePoints(points);
                if (points.Count == 2 && item.Current.Count > 2) straightened = true;
                proposal.Set(item.Flow, points);
            }
            if (!straightened || items.Any(item =>
            {
                var (flow, current) = (item.Flow, item.Current);
                var points = proposal.Get(flow)!;
                var (fromSide, toSide) = FlowSides(flow);
                return points.Count > current.Count || Length(points) > Length(current) + 0.0001 || FoldsBack(points)
                    || !Geometry.RouteHonorsEndpointSides(points, fromSide, toSide) || IntrudesNode(flow, points)
                    || Geometry.CollectRouteRhythmIssues([new RoutedRelation(points)]).Count > 0
                    || Geometry.CollectBorderRuns([new RoutedRelation(points)], portFrames).Count > 0
                    || points.Any(p => p.X < 0 || p.Y < 0 || p.X > viewBox[0] || p.Y > PlacementBottom)
                    || routable.Any(other => !ReferenceEquals(other, flow) && (
                        IntersectionCount(points, proposal.Get(other) ?? PathFor(other).Points)
                            > IntersectionCount(current, PathFor(other).Points)
                        || Geometry.CollectAmbiguousCorridors(
                            [new RoutedRelation(points, flow), new RoutedRelation(proposal.Get(other) ?? PathFor(other).Points, other)],
                            includeSharedEndpoints: (_, _) => true).Count > 0));
            })) continue;
            foreach (var item in items)
            {
                var points = proposal.Get(item.Flow)!;
                pathCache.Set(item.Flow, Routed(points));
                var ports = automaticPorts.Get(item.Flow)!;
                if (item.Field == "from") ports.From = points[0];
                else ports.To = points[^1];
            }
        }
    }

    static double[] ShaftBounds(double stage)
    {
        var gap = StageGap(stage);
        return [gap.Left + Layout.LabelInset, gap.Right - Layout.LabelInset];
    }

    Pt? OuterTip(JsonObject flow, Pt end, double direction)
    {
        var target = nodes.Get(flow.To())!;
        var y = target.Cy + direction * Math.Min(PORT_SPACING, target.Height / 2 - Layout.PortInset);
        var group = portGroups.Get(Key(flow.To(), FlowSides(flow).ToSide))!;
        if (group.Any(item => !ReferenceEquals(item.Flow, flow)
            && Math.Abs(PathFor(item.Flow).Points[item.Field == "from" ? 0 : ^1].Y - y) < 10)) return null;
        return new(end.X, y);
    }

    void SeparateShaft(JsonObject flow, List<Pt> current, double[] railBounds, IReadOnlyList<OccupiedRail>? occupiedRails, Pt end, JsonObject? opposite = null)
    {
        var x = current[1].X;
        // The same inlet crossing may move from a rounded corner to a
        // straight segment. Every other pair keeps its crossing budget.
        var corridors = CompactCorridors(flow, stages.Select(StageFrame).ToList(), railBounds, occupiedRails, end);
        Js.Sort(corridors, (a, b) => Math.Abs(b[1].X - x) - Math.Abs(a[1].X - x));
        var points = corridors.FirstOrDefault(path => routable.All(other =>
        {
            if (ReferenceEquals(other, flow)) return true;
            var peer = PathFor(other).Points;
            return IntersectionCount(path, peer) <= (ReferenceEquals(other, opposite) ? 1 : IntersectionCount(current, peer));
        }));
        if (points is not null) pathCache.Set(flow, Routed(points));
    }

    void SeparateInletShafts()
    {
        // Opposing inlet diagonals enter different cards. Separate their
        // vertical shafts in the gutter before positioning the captions.
        if (input.AutomaticTracks)
        {
            foreach (var flow in routable)
            {
                var current = PathFor(flow).Points;
                if (nodes.Get(flow.From())!.Stage() != 0 || !DataflowTracks.Elbow(current)) continue;
                if (DataflowTracks.FanDiagonal(flow, routable, nodes, routable) is not { } other) continue;
                var peer = PathFor(other).Points;
                var clearance = DataflowTracks.InletShaftClearance(flow, current, other, peer);
                if (clearance == 0) continue;
                // Move only as far as needed, preserving the caption order.
                // If this side is blocked, the other elbow gets the same chance.
                var bounds = ShaftBounds(0);
                var direction = Js.Or(Sign(current[1].X - peer[1].X), Sign(current[1].Y - current[2].Y));
                var x = peer[1].X + direction * clearance;
                if (x < bounds[0] || x > bounds[1]) continue;
                var end = current[^1];
                // Wide strokes can trade the shared shaft for a horizontal run
                // at the turn. Spread the free tip before that run reaches 8px.
                if (clearance >= 8 && end.Y == peer[0].Y)
                {
                    if (OuterTip(flow, end, Sign(end.Y - nodes.Get(flow.To())!.Cy)) is not { } tip) continue;
                    end = tip;
                }
                SeparateShaft(flow, current, [x, x], null, end, other);
            }
        }

        // The adjacent elbow pass can miss a bypass or a constrained
        // inlet. Check the settled shafts before captions take the gap.
        var fixedBounds = new JsSet<string>();
        foreach (var node in authoredNodes) if (node.ContainsKey("height") || node.ContainsKey("yOffset")) fixedBounds.Add(node.Id());
        foreach (var group in portGroups.Values)
        {
            var side = group[0].Side;
            if (group.Count < 2 || (side != "left" && side != "right")) continue;
            var inputs = group.Where(item => item.Field == "to").Select(item => item.Flow).ToList();
            if (inputs.Count < 2) continue;
            var target = nodes.Get(inputs[0].To())!;
            var unbundled = new JsSet<JsonObject>();
            foreach (var flow in inputs)
                if (ReorderPinned(flow) || fixedBounds.Has(flow.From()) || fixedBounds.Has(flow.To())
                    || Math.Abs(nodes.Get(flow.From())!.Stage() - target.Stage()) != 1) unbundled.Add(flow);
            if (unbundled.Count == 0) continue;
            var railBounds = ShaftBounds(side == "left" ? target.Stage() - 1 : target.Stage());
            foreach (var flow in inputs)
            {
                var current = PathFor(flow).Points;
                if (!DataflowTracks.Elbow(current) || ReorderPinned(flow)) continue;
                var (x, y1, y2) = (current[1].X, current[1].Y, current[2].Y);
                var occupiedRails = inputs.Where(other => !ReferenceEquals(other, flow)).SelectMany(other => SegmentsOf(PathFor(other).Points)
                    .Where(s => s.Start.X == s.End.X && Math.Min(s.Start.Y, s.End.Y) < Math.Max(y1, y2) && Math.Max(s.Start.Y, s.End.Y) > Math.Min(y1, y2))
                    .Select(s => new OccupiedRail(other, [s.Start, s.End], 10, 0))).ToList();
                if (!occupiedRails.Any(rail => (unbundled.Has(flow) || unbundled.Has(rail.Relation)) && Math.Abs(x - rail.Points[0].X) < rail.Clearance)) continue;
                // A supplied channel keeps the midpoint and skips port spread.
                // Move only the free tip, respecting the same 16px corner gutter.
                var end = current[^1];
                if (inputs.FirstOrDefault(other => ReorderPinned(other) && PathFor(other).Points[^1].Y == end.Y) is { } pinned)
                {
                    if (OuterTip(flow, end, Sign(y1 - PathFor(pinned).Points[0].Y)) is not { } tip) continue;
                    end = tip;
                }
                SeparateShaft(flow, current, railBounds, occupiedRails, end);
            }
        }
    }
}
