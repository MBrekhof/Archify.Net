using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-routing.mjs at v3.3.5, createDataflowRouting. A probe build (a bypass candidate) seeds `pathCache` from the
// baseline's routes and skips the repair and reorder phases (`automaticShowcase && !probe`).
internal sealed partial class DataflowCompilation
{
    const double DETOUR_NODE_GAP = 12;
    const double ENDPOINT_STUB = 24;
    static readonly string[] ReorderPinKeys = ["fromSide", "toSide", "labelAt", "labelDx", "labelDy", "labelSegment"];

    JsMap<JsonObject, RoutedPath> pathCache = new();
    JsMap<JsonObject, SpreadPorts> automaticPorts = new();
    readonly JsSet<JsonObject> resolvedCrossoverFlows = new();
    List<JsonObject> routable = [];

    // A rail another flow occupies (dataflow-labels.mjs:366-376): `{ relation, points, clearance, overlap }`.
    sealed record OccupiedRail(JsonObject Relation, List<Pt> Points, double Clearance, double Overlap);

    // :7-533 createDataflowRouting: its construction-time phases, in order.
    void CreateRouting()
    {
        // Seven incoming arrows cannot fit on a 58px box after the corner gutters.
        // Use spare row space around its centre, so clear same-row outputs stay
        // straight. Explicit geometry and incident route/label pins stay authoritative.
        if (automaticShowcase) GrowCrowdedNodes();

        // :132-137 A free side can be tried against the finished diagram. Preserve other
        // port slots and labels so an alternative cannot restart crowded routing. The baseline's
        // route records (and their points lists) are shared; the probe's own flow gets its proposal.
        if (probe is not null)
        {
            foreach (var (flow, route) in probe.Baseline.Routes!.Entries)
                pathCache.Set(flow, ReferenceEquals(flow, probe.Flow) ? Routed(probe.Points) : route.Routed);
        }

        // :150-156 The shared default of 14px packs two 10px arrowheads on top of each other.
        // Raise the ceiling so a side that has room spreads them; a short side still
        // clamps to usable/(n-1) and keeps the previous layout.
        automaticPorts = Geometry.AutomaticPortSpread(dataflow["flows"], nodes, maxSpacing: 18,
            sideFor: (flow, endpoint) => endpoint == "source" ? FlowSides(flow).FromSide : FlowSides(flow).ToSide);

        routable = flows.Where(flow => Has(flow.Str("from")) && Has(flow.Str("to"))).ToList();

        // Preset paths can cross unrelated flows. Prefer a short clear detour, but
        // give resolved crossings the same finite reading cost as Architecture rather
        // than forcing a perimeter excursion. Crossings with authored routes still
        // need a clear detour; only actual automatic/automatic crosses get halos.
        if (automaticShowcase && probe is null) RepairAutomaticRoutes();

        // Route detours can reverse the direction used to sort a shared node's ports.
        // Reorder the existing slots by the first turn of the settled route, only when
        // the whole automatic group becomes shorter without adding any intersection.
        if (automaticShowcase && probe is null) ReorderAutomaticPorts();
    }

    // :13-49 grows crowded nodes (autoHeightInset).
    void GrowCrowdedNodes()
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
                if (!Has(flow.Str("from")) || !Has(flow.Str("to"))) continue;
                // A finished-route bypass may redistribute ports on these boxes.
                // Use the original sides when measuring the boxes themselves.
                var (fromSide, toSide) = FlowSides(flow, null);
                if (flow.Str("from") == node.Id) SideItems(fromSide)?.Add(new(null, false, FlowStrokeWidth(flow)));
                if (flow.Str("to") == node.Id) SideItems(toSide)?.Add(new(null, true, FlowStrokeWidth(flow)));
            }
            // Object.values(sides): left, then right.
            var desired = Js.MaxOf(new[] { left, right }.Where(items => items.Any(item => item.Incoming)).Select(items => PortSpan(items)), node.Height);
            var neighbours = originalBoxes.Where(other => other.Id != node.Id
                && other.X < node.X + node.Width + Layout.NodeGap && other.X + other.Width + Layout.NodeGap > node.X).ToList();
            var height = Js.MinOf(neighbours.Select(other =>
            {
                var distance = Math.Abs(other.Cy - node.Cy);
                // Split spare space with another growing box, and also respect a
                // taller authored neighbour. Use original bounds for stable ordering.
                return Math.Min(distance - Layout.NodeGap, 2 * distance - other.Height - 2 * Layout.NodeGap);
            }), Math.Min(Math.Min(desired, rowBudget), 2 * (node.Cy - Layout.DiagramAreaTop)));
            if (height > node.Height)
            {
                var inset = (height - node.Height) / 2;
                autoHeightInset.Set(node.Id, inset);
                node.Y -= inset;
                node.Height = height;
            }
        }
    }

    // :50-53
    bool SupportsAutomaticCrossover(JsonObject flow) => automaticShowcase && !flow["via"].Truthy()
        && (!flow["route"].Truthy() || flow.Str("route") == "auto")
        && !flow.ContainsKey("channelX") && !flow.ContainsKey("channelY");

    static readonly IReadOnlyDictionary<string, Pt> Outward = new Dictionary<string, Pt>(StringComparer.Ordinal)   // lookup only
    {
        ["left"] = new(-24, 0), ["right"] = new(24, 0), ["top"] = new(0, -24), ["bottom"] = new(0, 24),
    };

    // :55-130 routeVia. A `flow.via` route is the authored points (their indices ride along for validation).
    List<Pt> RouteVia(JsonObject flow, Box from, Box to, Pt start, Pt end)
    {
        if (flow["via"].Truthy()) return flow["via"].AsArrayOrEmpty().Select(J.PtOf).ToList();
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
                    return [new(start.X, midY), new(end.X, midY)];
                }
                if (Math.Abs(start.Y - end.Y) < 4) return [];
                var midX = start.X + (end.X - start.X) / 2;
                // Across several stages the midpoint can fall inside a middle stage's
                // node; then turn in the clear inter-stage gap nearest to it.
                var gapXs = Enumerable.Range(0, Math.Max(0, stages.Count - 1)).Select(index => (StageX(index) + StageX(index + 1)) / 2)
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

    // :139-148 `flowSides(flow, bypass = probe)`.
    (string FromSide, string ToSide) FlowSides(JsonObject flow) => FlowSides(flow, probe);

    (string FromSide, string ToSide) FlowSides(JsonObject flow, Probe? bypass)
    {
        if (bypass is not null && ReferenceEquals(bypass.Flow, flow)) return (bypass.Side, bypass.Side);
        if (bypass is not null && bypass.Baseline.Routes!.Get(flow) is { } baselineRoute) return baselineRoute.Sides;
        var from = NodeOf(flow.Str("from"))!;
        var to = NodeOf(flow.Str("to"))!;
        return (
            Geometry.ChosenSide(flow.Str("fromSide"), automaticSourceSides.Get(flow) is { Length: > 0 } side ? side : Geometry.LegacyDefaultFromSide(from, to)),
            Geometry.ChosenSide(flow.Str("toSide"), Geometry.LegacyDefaultToSide(from, to)));
    }

    List<Pt> PathPoints(JsonObject flow) => PathFor(flow).Points;

    // :158-210 pathFor.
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

    // :166-191 alignAutomaticFacingPorts inside pathFor.
    (Pt Start, Pt End) AlignAutomaticPorts(JsonObject flow, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, SpreadPorts? ports) =>
        Geometry.AlignAutomaticFacingPorts(flow, from, to, start, end, fromSide, toSide, ports, accept: points =>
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
                        if (Js.Hypot(point.X - occupied.X, point.Y - occupied.Y) < 18 - 0.0001) return false;
                    }
                }
            }
            return true;
        });

    // :214 related.
    static bool Related(JsonObject left, JsonObject right) =>
        new[] { left.Str("from"), left.Str("to") }.Any(id => id == right.Str("from") || id == right.Str("to"));

    // :215-217 A forward-collinear via is interior to the drawn line. Keep the original
    // points for rendering and labelSegment, and merge only for route analysis.
    static List<Segment> CrossingSegments(IReadOnlyList<Pt> points) => SegmentsOf(Geometry.NormalizeRoutePoints(points));

    // :218-228 intersectionCount over normalized routes.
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

    // :229-238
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

    // :241-246
    bool IntrudesNode(JsonObject flow, IReadOnlyList<Pt> points) => nodes.Values.Any(node => SegmentsOf(points).Where((segment, index) =>
        Geometry.SegmentIntersectsRect(segment, node, 2)
        && !((node.Id == flow.Str("from") && index == 0) || (node.Id == flow.Str("to") && index == points.Count - 2))).Any());

    // :247-256
    bool SharesCorridor(JsonObject flow, List<Pt> points, JsSet<JsonObject>? deferred = null) => Unrelated(flow).Any(other =>
    {
        var occupied = deferred is not null && deferred.Has(other)
            ? EndpointStubs(other).Select(stub => (List<Pt>)[stub.Start, stub.End]).ToList()
            : [PathFor(other).Points];
        return occupied.Any(otherPoints => Geometry.CollectAmbiguousCorridors(
            [new RoutedRelation(points, flow), new RoutedRelation(otherPoints, other)]).Count > 0);
    });

    // :257-264
    List<Segment> EndpointStubs(JsonObject flow)
    {
        var points = PathFor(flow).Points;
        var (fromSide, toSide) = FlowSides(flow);
        static Pt Direction(string side) => side switch { "left" => new(-1, 0), "right" => new(1, 0), "top" => new(0, -1), _ => new(0, 1) };
        return new[] { (points[0], fromSide), (points[^1], toSide) }.Select(e =>
            new Segment(e.Item1, new(e.Item1.X + Direction(e.Item2).X * ENDPOINT_STUB, e.Item1.Y + Direction(e.Item2).Y * ENDPOINT_STUB))).ToList();
    }

    // :265-270
    List<JsonObject> CrossingFlows(JsonObject flow, IReadOnlyList<Pt> points) =>
        Unrelated(flow).Where(other => IntersectionCount(points, PathFor(other).Points) > 0).ToList();
    double ReadingCost(JsonObject flow, IReadOnlyList<Pt> points) =>
        Length(points) + Math.Max(0, points.Count - 2) * 48 + CrossingFlows(flow, points).Count * 160;

    // :272-323 Check nearby simple corridors before accepting a grid detour. Coordinate
    // thinning can discard an open two-bend corridor beside an occupied one.
    // Bound these candidates; the grid still handles routes around obstacles.
    List<List<Pt>> CompactCorridors(JsonObject flow, IReadOnlyList<Frame> frames, double[]? railBounds = null, IReadOnlyList<OccupiedRail>? occupiedRails = null)
    {
        occupiedRails ??= [];
        var (fromSide, toSide) = FlowSides(flow);
        var axis = fromSide == "right" && toSide == "left" ? 0
            : fromSide == "left" && toSide == "right" ? 0
            : fromSide == "bottom" && toSide == "top" ? 1
            : fromSide == "top" && toSide == "bottom" ? 1 : -1;
        if (axis < 0) return [];
        var (start, end) = (PathFor(flow).Points[0], PathFor(flow).Points[^1]);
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

    // :329-448 the route repair (`automaticShowcase && !probe`).
    void RepairAutomaticRoutes()
    {
        // The stage bottoms are fitted below the final routes and labels later.
        // Reserve the fixed tops/sides now, extending sides past the search area.
        var routingBottom = Js.MaxOf([.. nodes.Values.Select(node => node.Y + node.Height), .. routable.SelectMany(flow => PathFor(flow).Points.Select(point => point.Y))],
            viewBox[1]) + DETOUR_NODE_GAP + ENDPOINT_STUB;
        var routingFrames = stages.Select((stage, index) => StageFrame(stage, index) with { Height = routingBottom - Layout.StageY }).ToList();
        var stageBorders = routingFrames.SelectMany(frame => Geometry.FrameBorderSegments(frame).Where(border => border.Side != "bottom")).ToList();

        // :338-378
        List<Pt>? GridDetour(JsonObject flow, bool allowAvoidedCrossings = false, JsSet<JsonObject>? deferred = null)
        {
            var points = PathFor(flow).Points;
            var (fromSide, toSide) = FlowSides(flow);
            var others = Unrelated(flow);
            // Keep a detour a readable gap away from the nodes it passes; only its
            // own endpoints are held to the grid's 2-unit clearance.
            var obstacles = nodes.Values.Select(node => node.Id == flow.Str("from") || node.Id == flow.Str("to") ? (Rect)node : new Rect(
                node.X - DETOUR_NODE_GAP, node.Y - DETOUR_NODE_GAP, node.Width + DETOUR_NODE_GAP * 2, node.Height + DETOUR_NODE_GAP * 2)).ToList();
            var options = new GridRouteOptions(Clearance: 2, MaximumObstacleCount: 80, EndpointStubPx: ENDPOINT_STUB, MaximumGridNodes: 4096,
                AvoidedSegments: others.SelectMany(other => deferred is not null && deferred.Has(other) ? EndpointStubs(other) : CrossingSegments(PathFor(other).Points)).ToList(),
                AllowAvoidedCrossings: allowAvoidedCrossings, MinimumAvoidedOverlapPx: 8, RouteSeparationPx: 8, MinimumSegmentPx: 16, BendPenaltyPx: 48);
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
        // :379-393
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

    // :450-456
    static bool FoldsBack(IReadOnlyList<Pt> points)
    {
        var segments = SegmentsOf(points);
        return segments.Where((segment, index) => segments.Skip(index + 2).Any(other => Geometry.SegmentIntersectsRect(segment, new Rect(
            Math.Min(other.Start.X, other.End.X), Math.Min(other.Start.Y, other.End.Y),
            Math.Abs(other.End.X - other.Start.X), Math.Abs(other.End.Y - other.Start.Y))))).Any();
    }

    // :461-526 slot reorder by the first turn of the settled route (`automaticShowcase && !probe`).
    void ReorderAutomaticPorts()
    {
        var portFrames = stages.Select(StageFrame).ToList();
        var groups = new JsMap<string, List<(JsonObject Flow, string Field, string Side)>>();
        foreach (var flow in routable)
        {
            foreach (var field in new[] { "from", "to" })
            {
                var sides = FlowSides(flow);
                var side = field == "from" ? sides.FromSide : sides.ToSide;
                var key = $"{flow.Str(field)}\0{side}";
                if (!groups.Has(key)) groups.Set(key, []);
                groups.Get(key)!.Add((flow, field, side));
            }
        }
        bool Pinned(JsonObject flow) => !SupportsAutomaticCrossover(flow) || ReorderPinKeys.Any(flow.ContainsKey);
        static Pt? PortOf(SpreadPorts? ports, string field) => field == "from" ? ports?.From : ports?.To;
        var probes = 0;
        foreach (var group in groups.Values)
        {
            if (probes >= 16) break;
            if (group.Count < 2 || group.Count > 8
                || group.Any(item => Pinned(item.Flow) || PortOf(automaticPorts.Get(item.Flow), item.Field) is null)) continue;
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
}
