using System.Text.Json.Nodes;
using static Archify.Net.RoutingGeometry;

namespace Archify.Net;

// routing-readability.mjs at v3.5.0: improveReadability, a partial of Router so the closure's shared state is the router's.
// The repairAutomaticPorts passes (straightenParallelCorridors, the endpoint turn of improveComplexRoutes,
// uncrossEndpointPorts, simplifyResidualRoutes, separateNearbyLanes, separateParallelRuns) only run for automatic layout.
public sealed partial class Router
{
    // planningMetrics.residualCandidateCount: the router-wide budget of simplifyResidualRoutes.
    int residualCandidateCount;

    // A lane of straightenParallelCorridors: `{ conn, sides, points, labelAt }`.
    sealed class CorridorLane(JsonObject conn, List<Pt> points, Sides sides) : RouteEntry(conn, points)
    {
        public Sides Sides { get; } = sides;
        public Pt? LabelAt { get; set; }
    }

    // `rect ? { labelAt: [rect.lx, rect.ly] } : {}`.
    static Pt? LabelAtOf(LabelRect? rect) => rect is null ? null : new Pt(rect.Lx ?? double.NaN, rect.Ly ?? double.NaN);

    // `conn.labelAt` as a point (callers check it is an array).
    static Pt LabelAtPoint(JsonObject conn)
    {
        var at = (JsonArray)conn["labelAt"]!;
        static double Elem(JsonArray a, int i) => i < a.Count && a[i] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? v.D() : double.NaN;
        return new(Elem(at, 0), Elem(at, 1));
    }

    // Improve against the complete set of routes, not only earlier edges.
    // A greedy side change during the initial pass can steal a later edge's
    // corridor. This bounded sweep only changes one route at a time, keeping
    // every other route and label as an obstacle/reference.
    void ImproveReadability(List<RouteEntry> resolvedRoutes)
    {
        var scenePoints = resolvedRoutes.SelectMany(entry => entry.Points).ToList();
        foreach (var rect in components.Values.Select(box => (Rect)box)
            .Concat(frames.Select(frame => new Rect(frame.X, frame.Y, frame.Width, frame.Height)))
            .Concat(reservedLabels.Select(entry => (Rect)entry.Rect)))
        {
            scenePoints.Add(new(rect.X, rect.Y));
            scenePoints.Add(new(rect.X + rect.Width, rect.Y + rect.Height));
        }
        // A loop, not Math.min(...points): large scenes exceed the argument limit.
        double left = double.PositiveInfinity, right = double.NegativeInfinity, top = double.PositiveInfinity, bottom = double.NegativeInfinity;
        foreach (var (x, y) in scenePoints)
        {
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        bool WithinScene(Pt point) => point.X >= left && point.X <= right && point.Y >= top && point.Y <= bottom;
        var jointlyImproved = new JsSet<JsonObject>();
        bool LabelClears(LabelRect? rect, JsonObject owner, IEnumerable<RouteEntry> entries, List<ReservedLabel> labels, Func<Pt, bool>? inBounds = null)
        {
            inBounds ??= WithinScene;
            if (rect is null) return !owner["label"].Truthy();
            if (!inBounds(new(rect.X, rect.Y))
                || !inBounds(new(rect.X + rect.Width, rect.Y + rect.Height))
                || labels.Any(other => Geometry.RectsOverlap(rect, other.Rect, 2))) return false;
            return entries.All(entry => ReferenceEquals(entry.Conn, owner) || entry.Points.Skip(1).Select((end, index) => (end, index)).All(segment =>
                !Geometry.SegmentIntersectsRect(new(entry.Points[segment.index], segment.end), rect, LABEL_CLEARANCE)));
        }
        LabelRect? LabelRectFor(JsonObject conn, List<Pt> points, IEnumerable<List<Pt>> routes, IEnumerable<LabelRect> labels) =>
            labelRectFor?.Invoke(conn, points, routes.ToList(), labels.ToList());
        bool OverlapsComponent(LabelRect rect) => components.Values.Any(component => Geometry.RectsOverlap(rect, component, -2));
        // A type-owned corridor (an erd bundled trunk or dedicated lane) is the
        // route its renderer draws around; the generic sweep must not trade it
        // for a shorter lane and leave the bus without its branch.
        bool FollowsPreferredCorridor(RouteEntry entry)
        {
            if (preferredCandidates is null) return false;
            var sides = selectedSides.Get(entry.Conn);
            if (sides is null) return false;
            var interior = Interior(entry.Points);
            return (preferredCandidates(new(entry.Conn, Component(entry.Conn.Str("from")), Component(entry.Conn.Str("to")),
                entry.Points[0], entry.Points[^1], sides.FromSide, sides.ToSide)) ?? []).Any(candidate => SameJson(candidate, interior));
        }
        // JSON.stringify equality of two point lists: a non-finite number prints as null, -0 as 0.
        static bool SameJson(List<Pt> left, List<Pt> right)
        {
            static bool Same(double a, double b) => a == b || (!double.IsFinite(a) && !double.IsFinite(b));
            return left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First.X, pair.Second.X) && Same(pair.First.Y, pair.Second.Y));
        }
        var typeOwned = new JsSet<JsonObject>();
        foreach (var entry in resolvedRoutes) if (FollowsPreferredCorridor(entry)) typeOwned.Add(entry.Conn);
        // Every typeOwned test in the ported passes sits beside the authored-geometry pair (:57, :61, :259, :278, :349, :920, :965).
        bool Untouchable(JsonObject conn) => typeOwned.Has(conn) || HasAuthoredRouteGeometry(conn) || Geometry.HasAuthoredLabelPlacement(conn);
        // The lanes one port spacing beside every port that another route already has on the given sides.
        List<double> OccupiedCuts(JsonObject conn, Sides sides, IEnumerable<RouteEntry> others, int axis)
        {
            var cuts = new List<double>();
            foreach (var other in others)
            {
                var otherSides = selectedSides.Get(other.Conn)!;
                var spacing = PortSpacing(conn, other.Conn);
                foreach (var (id, side, point) in new[] { (other.Conn.Str("from"), otherSides.FromSide, other.Points[0]),
                    (other.Conn.Str("to"), otherSides.ToSide, other.Points[^1]) })
                {
                    if ((id != conn.Str("from") || side != sides.FromSide) && (id != conn.Str("to") || side != sides.ToSide)) continue;
                    cuts.Add(Coord(point, axis) - spacing);
                    cuts.Add(Coord(point, axis) + spacing);
                }
            }
            return cuts;
        }
        Func<JsonObject, Sides?> SidesWith(JsonObject conn, Sides sides) => relation => ReferenceEquals(relation, conn) ? sides : selectedSides.Get(relation);

        void ImproveReciprocalPairs()
        {
            // A one-route sweep cannot repair reciprocal facing edges whose initial
            // spread groups differ. Try both direct lanes together after final side
            // geometry is known, leaving every other route and authored port in place.
            var paired = new JsSet<JsonObject>();
            foreach (var first in resolvedRoutes)
            {
                var conn = first.Conn;
                if (paired.Has(conn) || Untouchable(conn) || AuthoredSide(conn, "fromSide") || AuthoredSide(conn, "toSide")) continue;
                var second = resolvedRoutes.FirstOrDefault(entry => !ReferenceEquals(entry, first)
                    && entry.Conn.Str("from") == conn.Str("to") && entry.Conn.Str("to") == conn.Str("from")
                    && !Untouchable(entry.Conn) && !AuthoredSide(entry.Conn, "fromSide") && !AuthoredSide(entry.Conn, "toSide"));
                if (second is null) continue;
                paired.Add(conn);
                paired.Add(second.Conn);
                var firstSides = InferredConnectionSides(conn);
                var secondSides = InferredConnectionSides(second.Conn);
                var horizontal = firstSides.FromSide == "right" && firstSides.ToSide == "left"
                    && secondSides.FromSide == "left" && secondSides.ToSide == "right";
                var horizontalReverse = firstSides.FromSide == "left" && firstSides.ToSide == "right"
                    && secondSides.FromSide == "right" && secondSides.ToSide == "left";
                var vertical = firstSides.FromSide == "bottom" && firstSides.ToSide == "top"
                    && secondSides.FromSide == "top" && secondSides.ToSide == "bottom";
                var verticalReverse = firstSides.FromSide == "top" && firstSides.ToSide == "bottom"
                    && secondSides.FromSide == "bottom" && secondSides.ToSide == "top";
                if (!horizontal && !horizontalReverse && !vertical && !verticalReverse) continue;
                if (first.Points.Count <= 2 && second.Points.Count <= 2) continue;
                var axis = horizontal || horizontalReverse ? 1 : 0;
                var others = resolvedRoutes.Where(entry => !ReferenceEquals(entry, first) && !ReferenceEquals(entry, second)).ToList();
                var firstGeometry = ConnectionGeometry(conn, firstSides);
                var secondGeometry = ConnectionGeometry(second.Conn, secondSides);
                if (!alignFacingCorridors && (firstGeometry.Crowded || secondGeometry.Crowded)) continue;
                var (a, b) = (firstGeometry.From, firstGeometry.To);
                var low = (axis == 1 ? Math.Max(a.Y, b.Y) : Math.Max(a.X, b.X)) + AUTOMATIC_PORT_CORNER_GUTTER;
                var high = (axis == 1 ? Math.Min(a.Y + a.Height, b.Y + b.Height) : Math.Min(a.X + a.Width, b.X + b.Width)) - AUTOMATIC_PORT_CORNER_GUTTER;
                var minPairGap = PortSpacing(conn, second.Conn) - 0.0001;
                if (alignFacingCorridors && (high < low || high - low < minPairGap)) continue;
                var previousLabels = reservedLabels;
                var improved = false;
                reservedLabels = reservedLabels.Where(entry => !ReferenceEquals(entry.Conn, conn) && !ReferenceEquals(entry.Conn, second.Conn)).ToList();
                try
                {
                    List<double> Lanes(JsonObject relation, ConnGeometry geometry, Sides sides) => (alignFacingCorridors
                        ? new[] { Coord(geometry.Start, axis), Coord(geometry.End, axis), low, high, (low + high) / 2 }
                            .Concat(OccupiedCuts(relation, sides, others, axis).Where(lane => lane >= low && lane <= high))
                            .Select(value => Math.Min(high, Math.Max(low, value)))
                        : [Coord(geometry.Start, axis), Coord(geometry.End, axis)]).Distinct().ToList();
                    RouteEntry Direct(JsonObject relation, ConnGeometry geometry, double lane) =>
                        new(relation, [WithCoordinate(geometry.Start, axis, lane), WithCoordinate(geometry.End, axis, lane)]);
                    Sides? PairSides(JsonObject relation) => ReferenceEquals(relation, conn) ? firstSides
                        : ReferenceEquals(relation, second.Conn) ? secondSides : selectedSides.Get(relation);
                    (RouteEntry First, RouteEntry Second, LabelRect? FirstRect, LabelRect? SecondRect)? best = null;
                    var bestCost = ReadabilityCost(conn, first.Points, [.. others, second])
                        + ReadabilityCost(second.Conn, second.Points, [.. others, first]);
                    foreach (var firstLane in Lanes(conn, firstGeometry, firstSides))
                    {
                        foreach (var secondLane in Lanes(second.Conn, secondGeometry, secondSides))
                        {
                            if (alignFacingCorridors && Math.Abs(firstLane - secondLane) < minPairGap) continue;
                            var firstRoute = Direct(conn, firstGeometry, firstLane);
                            var secondRoute = Direct(second.Conn, secondGeometry, secondLane);
                            RouteEntry[] candidates = [firstRoute, secondRoute];
                            if (!candidates.All(entry => entry.Points.All(WithinScene))) continue;
                            if (!EndpointSlotsClear(candidates, others, PairSides)) continue;
                            if (!candidates.Select((entry, index) => (entry, index)).All(item =>
                            {
                                var geometry = ReferenceEquals(item.entry.Conn, conn) ? firstGeometry : secondGeometry;
                                if (!Geometry.PortHasCornerClearance(geometry.From, geometry.FromSide, item.entry.Points[0])
                                    || !Geometry.PortHasCornerClearance(geometry.To, geometry.ToSide, item.entry.Points[^1])) return false;
                                return RouteIsClear(item.entry.Conn, item.entry.Points, alignFacingCorridors ? geometry with { Crowded = false } : geometry,
                                    [.. others, candidates[1 - item.index]]);
                            })) continue;
                            var routes = others.Select(entry => entry.Points).Concat(candidates.Select(entry => entry.Points)).ToList();
                            var firstRect = LabelRectFor(conn, firstRoute.Points, routes, reservedLabels.Select(entry => entry.Rect));
                            if (!LabelClears(firstRect, conn, [.. others, secondRoute], reservedLabels)) continue;
                            var secondRect = LabelRectFor(second.Conn, secondRoute.Points, routes,
                                [.. reservedLabels.Select(entry => entry.Rect), .. firstRect is null ? [] : new[] { firstRect }]);
                            if (!LabelClears(secondRect, second.Conn, [.. others, firstRoute],
                                [.. reservedLabels, .. firstRect is null ? [] : new[] { new ReservedLabel(conn, firstRect) }])) continue;
                            var cost = ReadabilityCost(conn, firstRoute.Points, [.. others, secondRoute])
                                + ReadabilityCost(second.Conn, secondRoute.Points, [.. others, firstRoute]);
                            if (cost < bestCost)
                            {
                                best = (firstRoute, secondRoute, firstRect, secondRect);
                                bestCost = cost;
                            }
                        }
                    }
                    if (best is not { } chosen) continue;
                    CachePath(conn, Rounded(chosen.First.Points), firstSides);
                    CachePath(second.Conn, Rounded(chosen.Second.Points), secondSides);
                    first.Points = chosen.First.Points;
                    second.Points = chosen.Second.Points;
                    jointlyImproved.Add(conn);
                    jointlyImproved.Add(second.Conn);
                    improved = true;
                    reservedLabels = [
                        .. reservedLabels,
                        .. chosen.FirstRect is null ? [] : new[] { new ReservedLabel(conn, chosen.FirstRect) },
                        .. chosen.SecondRect is null ? [] : new[] { new ReservedLabel(second.Conn, chosen.SecondRect) },
                    ];
                }
                finally
                {
                    if (!improved) reservedLabels = previousLabels;
                }
            }
        }

        void StraightenParallelCorridors()
        {
            // Plan dense reciprocal lanes together. A reservation above the
            // middle lane otherwise blocks an outer lane before it is tried.
            var groups = new JsMap<string, List<RouteEntry>>();
            foreach (var entry in resolvedRoutes)
            {
                var ends = new List<string> { entry.Conn.Str("from") ?? "", entry.Conn.Str("to") ?? "" };
                Js.SortDefault(ends);
                var key = ends[0] + "\u0000" + ends[1];
                if (!groups.Has(key)) groups.Set(key, []);
                groups.Get(key)!.Add(entry);
            }
            // The outside masks can use up to 4px of intrinsic canvas padding
            // while keeping both endpoints of every route inside the scene.
            bool LabelInBounds(Pt point) => point.X >= Math.Max(0, left) && point.X <= right
                && point.Y >= Math.Max(0, top - LABEL_CLEARANCE)
                && point.Y <= bottom + Math.Min(readabilityBottomMargin, LABEL_CLEARANCE);
            foreach (var group in groups.Values)
            {
                if (group.Count < 3 || group.All(entry => entry.Conn.Str("from") == group[0].Conn.Str("from"))
                    || group.Any(entry => Untouchable(entry.Conn) || !AutoSides(entry.Conn))) continue;
                var raw = group.Select(entry =>
                {
                    var ports = automaticPorts.Get(entry.Conn);
                    return (entry.Conn, Sides: InferredConnectionSides(entry.Conn), Start: ports?.From, End: ports?.To);
                }).ToList();
                if (raw.Any(lane => lane.Start is not { } start || lane.End is not { } end || start.Y != end.Y
                    || !((lane.Sides.FromSide == "right" && lane.Sides.ToSide == "left")
                        || (lane.Sides.FromSide == "left" && lane.Sides.ToSide == "right")))) continue;
                var lanes = raw.Select(lane => new CorridorLane(lane.Conn, [lane.Start!.Value, lane.End!.Value], lane.Sides)).ToList();
                Js.Sort(lanes, (a, b) => a.Points[0].Y - b.Points[0].Y);
                // An interior mask is only needed when the usual beside-line
                // placement cannot clear both neighboring tracks.
                const double maskWithClearance = 14 + 2 * LABEL_CLEARANCE;
                var needsMask = false;
                for (var index = 0; index + 2 < lanes.Count && !needsMask; index++)
                {
                    var lane = lanes[index + 1];
                    needsMask = lane.Conn["label"].Truthy() && Math.Max(
                        lane.Points[0].Y - lanes[index].Points[0].Y,
                        lanes[index + 2].Points[0].Y - lane.Points[0].Y) < maskWithClearance;
                }
                if (!needsMask) continue;
                var members = new HashSet<JsonObject>(group.Select(entry => entry.Conn));
                var others = resolvedRoutes.Where(entry => !members.Contains(entry.Conn)).ToList();
                var labels = reservedLabels.Where(label => !members.Contains(label.Conn)).ToList();
                var byConnection = new JsMap<JsonObject, CorridorLane>();
                foreach (var lane in lanes) byConnection.Set(lane.Conn, lane);
                Sides? LaneSides(JsonObject conn) => byConnection.Get(conn)?.Sides ?? selectedSides.Get(conn);
                if (!EndpointSlotsClear(lanes, others, LaneSides)) continue;
                List<RouteEntry> routes = [.. others, .. lanes];
                var accepted = lanes.Select((lane, index) => (lane, index)).All(item =>
                {
                    var (lane, index) = item;
                    var conn = lane.Conn;
                    var (start, end) = (lane.Points[0], lane.Points[1]);
                    var from = Component(conn.Str("from"))!;
                    var to = Component(conn.Str("to"))!;
                    var neighbors = routes.Where(entry => !ReferenceEquals(entry, lane)).ToList();
                    if (!lane.Points.All(WithinScene) || !Geometry.PortHasCornerClearance(from, lane.Sides.FromSide, start)
                        || !Geometry.PortHasCornerClearance(to, lane.Sides.ToSide, end)
                        || !RouteIsClear(conn, lane.Points, new ConnGeometry(from, to, default, default, lane.Sides.FromSide, lane.Sides.ToSide), neighbors, labels)
                        || CrossingCount(conn, lane.Points, neighbors) > 0) return false;
                    if (!conn["label"].Truthy()) return true;
                    var baseline = start.Y + (index == 0 ? -10 : index == lanes.Count - 1 ? 16 : 3);
                    var rect = ConnectionLabelBoxAt(conn, new((start.X + end.X) / 2, baseline), spaciousLabels);
                    if (components.Values.Any(component => Geometry.RectsOverlap(rect, component, 2))
                        || !LabelClears(rect, conn, routes, labels, LabelInBounds)) return false;
                    lane.LabelAt = new(rect.Lx!.Value, rect.Ly!.Value);
                    labels.Add(new(conn, rect));
                    return true;
                });
                if (!accepted) continue;
                foreach (var entry in group)
                {
                    var lane = byConnection.Get(entry.Conn)!;
                    entry.Points = lane.Points;
                    CachePath(lane.Conn, Rounded(lane.Points, lane.LabelAt), lane.Sides);
                    jointlyImproved.Add(lane.Conn);
                }
                reservedLabels = labels;
            }
        }

        List<ReservedLabel>? RelocatedLabelsFor(JsonObject conn, RoutedPath routed, List<RouteEntry> others)
        {
            // A provisional label may occupy an otherwise clear corridor. Move at
            // most one automatic label, on its existing route, and accept the pair
            // only when both labels fit without borrowing other labels' space.
            var displaced = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)
                && routed.Points.Skip(1).Select((end, index) => (end, index)).Any(segment =>
                    Geometry.SegmentIntersectsRect(new(routed.Points[segment.index], segment.end), label.Rect, LABEL_CLEARANCE))).ToList();
            if (displaced.Count != 1) return null;
            var owner = displaced[0].Conn;
            // The jointly placed lanes publish their label positions with the
            // routes. Keep that plan intact during this single-route repair.
            if (jointlyImproved.Has(owner) || Untouchable(owner)) return null;
            var labels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn) && !ReferenceEquals(label.Conn, owner)).ToList();
            List<RouteEntry> routes = [.. others, new(conn, routed.Points)];
            var moved = routes.First(entry => ReferenceEquals(entry.Conn, owner));
            foreach (var entry in new[] { moved, new RouteEntry(conn, routed.Points) })
            {
                var rect = LabelRectFor(entry.Conn, entry.Points, routes.Select(route => route.Points), labels.Select(label => label.Rect));
                if (!LabelClears(rect, entry.Conn, routes, labels) || (rect is not null && OverlapsComponent(rect))) return null;
                if (rect is not null) labels.Add(new(entry.Conn, rect));
            }
            return labels;
        }

        // Returns whether a route improved (the readabilityImprovedCount the bottom-margin pass compares).
        bool ImproveComplexRoutes(bool onlyCrossings = false)
        {
            var improvedAny = false;
            foreach (var entry in resolvedRoutes)
            {
                var conn = entry.Conn;
                if (jointlyImproved.Has(conn) || Untouchable(conn)) continue;
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                // Preserve uncomplicated routes and their established inferred sides.
                // Spend the comparison budget where the complete scene has a reading
                // cost: a crossover, more than two bends, or no room for its label.
                var crossingsBefore = CrossingCount(conn, entry.Points, others);
                var currentLabel = LabelRectFor(conn, entry.Points, others.Select(other => other.Points),
                    reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).Select(label => label.Rect));
                var labelBlocked = conn["label"].Truthy() && labelRectFor is not null && currentLabel is null;
                if (!labelBlocked && crossingsBefore == 0 && (onlyCrossings || entry.Points.Count <= 4)) continue;
                (RoutedPath Routed, Sides Sides, LabelRect? Rect)? best = null;
                var bestCost = labelBlocked ? double.PositiveInfinity : ReadabilityCost(conn, entry.Points, others);
                foreach (var sides in CandidateSidePairs(conn))
                {
                    var geometry = ConnectionGeometry(conn, sides);
                    var candidates = new List<RoutedPath> { RoutedForGeometry(conn, others, geometry) };
                    var previousSides = selectedSides.Get(conn)!;
                    if (onlyCrossings && repairAutomaticPorts && sides.FromSide == previousSides.FromSide && sides.ToSide != previousSides.ToSide)
                    {
                        // The existing route may already have a good channel before a
                        // detour. Keep its approach and test a turn from that channel
                        // into another target side without searching the grid again.
                        var axis = sides.ToSide is "top" or "bottom" ? 0 : 1;
                        var prefixLimit = Math.Min(4, entry.Points.Count - 3);
                        for (var index = 1; index < prefixLimit; index += 1)
                        {
                            var point = entry.Points[index];
                            var next = entry.Points[index + 1];
                            var direction = JsSign(Coord(next, axis) - Coord(point, axis));
                            if (direction == 0 || double.IsNaN(direction) || direction != JsSign(Coord(geometry.End, axis) - Coord(point, axis))) continue;
                            var turn = WithCoordinate(point, axis, Coord(geometry.End, axis));
                            candidates.Add(Rounded(Geometry.NormalizeRoutePoints([.. entry.Points.Take(index + 1), turn, geometry.End])));
                        }
                    }
                    foreach (var routed in candidates)
                    {
                        if (!routed.Points.All(WithinScene) || !RouteIsClear(conn, routed.Points, geometry, others)) continue;
                        if (onlyCrossings && CrossingCount(conn, routed.Points, others) >= crossingsBefore) continue;
                        var cost = ReadabilityCost(conn, routed.Points, others, bestCost);
                        if (cost < bestCost)
                        {
                            var ownLabels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                            var rect = LabelRectFor(conn, routed.Points, [.. others.Select(other => other.Points), routed.Points], ownLabels.Select(label => label.Rect));
                            // Include the reserved label in this pass's bounds. In
                            // particular, a shorter route must not widen and shrink the graph.
                            if (labelRectFor is not null && !LabelClears(rect, conn, others, ownLabels)) continue;
                            if (onlyCrossings && (!EndpointSlotsClear([new RouteEntry(conn, routed.Points)], others, SidesWith(conn, sides))
                                || (rect is not null && OverlapsComponent(rect)))) continue;
                            best = (routed, sides, rect);
                            bestCost = cost;
                        }
                    }
                }
                if (best is not { } chosen) continue;
                CachePath(conn, chosen.Routed, chosen.Sides);
                entry.Points = chosen.Routed.Points;
                improvedAny = true;
                reservedLabels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                if (chosen.Rect is not null) reservedLabels.Add(new(conn, chosen.Rect));
            }
            return improvedAny;
        }

        void StraightenFacingRoutes()
        {
            // A bent route between nodes that overlap across the gap separating
            // them can run straight through facing sides inside that overlap.
            // Authored sides must already face. Keep the other paths and slots
            // fixed while testing whether the labels fit with the straight lane.
            // Repeat until a pass straightens nothing: an outer route straightened
            // late in a pass can free the lane an inner route needs, so a single
            // pass leaves inner routes bent when they were evaluated first.
            for (var pass = 0; pass < resolvedRoutes.Count && StraightenOnce(); pass += 1) { }
        }

        bool StraightenOnce()
        {
            var straightened = false;
            foreach (var entry in resolvedRoutes)
            {
                var conn = entry.Conn;
                if (entry.Points.Count < 4 || jointlyImproved.Has(conn) || Untouchable(conn)) continue;
                var from = Component(conn.Str("from"))!;
                var to = Component(conn.Str("to"))!;
                if (FacingSidesOf(from, to) is not { } facing) continue;
                var axis = facing.Axis;
                var (fromOrigin, fromSize, toOrigin, toSize) = axis == 1
                    ? (from.Y, from.Height, to.Y, to.Height) : (from.X, from.Width, to.X, to.Width);
                var low = Math.Max(fromOrigin, toOrigin) + AUTOMATIC_PORT_CORNER_GUTTER;
                var high = Math.Min(fromOrigin + fromSize, toOrigin + toSize) - AUTOMATIC_PORT_CORNER_GUTTER;
                if (high < low
                    || (AuthoredSide(conn, "fromSide") && conn.Str("fromSide") != facing.FromSide)
                    || (AuthoredSide(conn, "toSide") && conn.Str("toSide") != facing.ToSide)) continue;
                var sides = new Sides(facing.FromSide, facing.ToSide);
                var geometry = ConnectionGeometry(conn, sides);
                var start = geometry.Start;
                var end = geometry.End;
                double Clamp(double value) => Math.Min(high, Math.Max(low, value));
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                var otherLabels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                var crossingsBefore = CrossingCount(conn, entry.Points, others);
                var mid = (low + high) / 2;
                var facingZ = alignFacingCorridors && entry.Points.Count == 4
                    && selectedSides.Get(conn) is { } currentSides && currentSides.FromSide == facing.FromSide && currentSides.ToSide == facing.ToSide;
                var lanes = new List<double> { Coord(start, axis), Coord(end, axis), (Coord(start, axis) + Coord(end, axis)) / 2, mid };
                if (facingZ)
                {
                    var cuts = OccupiedCuts(conn, sides, others, axis).Where(lane => lane > low && lane < high).ToList();
                    Js.Sort(cuts, (a, b) => FirstNonZero(Math.Abs(a - mid) - Math.Abs(b - mid), a - b));
                    lanes = [.. lanes, Coord(entry.Points[0], axis), Coord(entry.Points[^1], axis), low, high, .. cuts];
                    geometry = geometry with { Crowded = false };
                }
                foreach (var lane in lanes.Select(Clamp).Distinct())
                {
                    List<Pt> points = [WithCoordinate(start, axis, lane), WithCoordinate(end, axis, lane)];
                    if (!points.All(WithinScene)
                        || !Geometry.PortHasCornerClearance(from, sides.FromSide, points[0])
                        || !Geometry.PortHasCornerClearance(to, sides.ToSide, points[1])
                        || !EndpointSlotsClear([new RouteEntry(conn, points)], others, SidesWith(conn, sides))
                        || !RouteIsClear(conn, points, geometry, others)
                        || !RouteClearsReservedLabels(conn, points)
                        || CrossingCount(conn, points, others) > crossingsBefore) continue;
                    var rect = LabelRectFor(conn, points, [.. others.Select(other => other.Points), points], otherLabels.Select(label => label.Rect));
                    if (!LabelClears(rect, conn, others, otherLabels)) continue;
                    CachePath(conn, Rounded(points), sides);
                    entry.Points = points;
                    reservedLabels = [.. otherLabels, .. rect is null ? [] : new[] { new ReservedLabel(conn, rect) }];
                    straightened = true;
                    break;
                }
            }
            return straightened;
        }

        void SimplifyResidualRoutes()
        {
            // Try off-center ports and short orthogonal routes after the regular
            // planner has settled. Keep every other route and label in place.
            const int maximumCandidatesPerRoute = 4_096;
            const int maximumCandidates = 16_384;
            const double nearbyComponentMarginPx = 2.001;
            const double lengthTolerancePx = 0.0001;
            static bool IsHorizontal(string side) => side is "left" or "right";
            static int Direction(string side) => side is "right" or "bottom" ? 1 : -1;
            // The SVG origin is fixed. A label in blank space above or left of
            // the scene can still fit in the same viewBox.
            bool ResidualLabelInBounds(Pt point) => point.X >= 0 && point.X <= right && point.Y >= 0 && point.Y <= bottom;
            static bool HasPinnedLabel(RouteEntry entry) => entry.Conn["label"].Truthy() && entry.Conn["labelAt"] is JsonArray;
            // A detached pinned label can block the short path for another
            // relationship. Repair its own automatic arrow first when possible.
            List<RouteEntry> entries = [.. resolvedRoutes.Where(HasPinnedLabel), .. resolvedRoutes.Where(entry => !HasPinnedLabel(entry))];
            foreach (var entry in entries)
            {
                var conn = entry.Conn;
                var pinned = HasPinnedLabel(entry) ? ConnectionLabelBoxAt(conn, LabelAtPoint(conn)) : null;
                if (entry.Points.Count <= 4 || jointlyImproved.Has(conn) || typeOwned.Has(conn) || HasAuthoredRouteGeometry(conn)
                    || (Geometry.HasAuthoredLabelPlacement(conn) && pinned is null) || conn.Str("from") == conn.Str("to")) continue;
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                var previousCrossings = others.Select(other => CrossingPoints(entry.Points, other)).ToList();
                var crossingTotal = 0;
                foreach (var count in previousCrossings) crossingTotal += count;
                if (pinned is not null && (crossingTotal == 0 || RouteLabelDistance(entry.Points, pinned, 20) <= 20)) continue;
                var length = RouteLength(entry.Points) + (pinned is not null ? 3 * interiorSegmentPx : 0);
                var labels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                var routes = others.Select(other => other.Points).ToList();
                var fromBox = Component(conn.Str("from"))!;
                var toBox = Component(conn.Str("to"))!;
                // Any point on a path within this length must be reachable from
                // both endpoints. Take their outer extents and include clearance.
                var nearLeft = (fromBox.X + toBox.X - length) / 2 - nearbyComponentMarginPx;
                var nearRight = (fromBox.X + fromBox.Width + toBox.X + toBox.Width + length) / 2 + nearbyComponentMarginPx;
                var nearTop = (fromBox.Y + toBox.Y - length) / 2 - nearbyComponentMarginPx;
                var nearBottom = (fromBox.Y + fromBox.Height + toBox.Y + toBox.Height + length) / 2 + nearbyComponentMarginPx;
                var nearby = components.Values.Where(box =>
                    box.X <= nearRight && box.X + box.Width >= nearLeft && box.Y <= nearBottom && box.Y + box.Height >= nearTop).ToList();
                List<Rect> obstacles = [.. nearby.Select(box => (Rect)box), .. frames.Select(frame => new Rect(frame.X, frame.Y, frame.Width, frame.Height)),
                    .. labels.Select(label => (Rect)label.Rect)];
                var segments = routes.SelectMany(points => points.Skip(1).Select((end, index) => (Start: points[index], End: end))).ToList();
                var remaining = Math.Min(maximumCandidatesPerRoute, maximumCandidates - residualCandidateCount);
                if (remaining == 0) break;
                var ownedLabels = new List<(LabelRect Rect, double Distance)>();
                foreach (var label in labels)
                {
                    var distance = RouteLabelDistance(pathCache.Get(label.Conn)!.Points, label.Rect, 20);
                    if (distance <= 20 && RouteLabelDistance(entry.Points, label.Rect, distance) > distance) ownedLabels.Add((label.Rect, distance));
                }
                List<double> Slots(Box rect, string side, Pt preferred)
                {
                    var axis = IsHorizontal(side) ? 1 : 0;
                    var origin = axis != 0 ? rect.Y : rect.X;
                    var size = axis != 0 ? rect.Height : rect.Width;
                    var inset = Math.Min(AUTOMATIC_PORT_CORNER_GUTTER, size / 2);
                    var low = origin + inset;
                    var high = origin + size - inset;
                    var values = new List<double> { Coord(preferred, axis), low, high };
                    if (pinned is not null) { values.Add(low + PortSpacing(conn, conn)); values.Add(high - PortSpacing(conn, conn)); }
                    foreach (var (other, field, sideField) in incidentEndpoints.Get(rect.Id) ?? [])
                    {
                        if (ReferenceEquals(other, conn) || selectedSides.Get(other)!.Of(sideField) != side) continue;
                        var otherPoints = pathCache.Get(other)!.Points;
                        var port = field == "from" ? otherPoints[0] : otherPoints[^1];
                        var gap = PortSpacing(conn, other);
                        values.Add(Coord(port, axis) - gap);
                        values.Add(Coord(port, axis) + gap);
                    }
                    return values.Distinct().Where(value => value >= low && value <= high).ToList();
                }
                (List<Pt> Points, Sides Sides, LabelRect? Rect, double Length, double Drift, int Crossings, double LabelGap)? best = null;
                var exhausted = false;
                foreach (var sides in CandidateSidePairs(conn))
                {
                    var geometry = ConnectionGeometry(conn, sides);
                    var (from, to, start, end, fromSide, toSide, _) = geometry;
                    var sourceAxis = IsHorizontal(fromSide) ? 1 : 0;
                    var targetAxis = IsHorizontal(toSide) ? 1 : 0;
                    var starts = Slots(from, fromSide, start);
                    var ends = Slots(to, toSide, end);
                    if (sourceAxis == targetAxis)
                    {
                        starts.AddRange(ends.Where(value => Geometry.PortHasCornerClearance(from, fromSide, WithCoordinate(start, sourceAxis, value))).ToList());
                        ends.AddRange(starts.Where(value => Geometry.PortHasCornerClearance(to, toSide, WithCoordinate(end, targetAxis, value))).ToList());
                    }
                    var axis = 1 - sourceAxis;
                    var step = Direction(fromSide);
                    var lastStep = Direction(toSide);
                    var stub = Math.Max(interiorSegmentPx, microSegmentPx);
                    var startLimit = Coord(start, axis) + step * stub;
                    var endLimit = Coord(end, axis) + lastStep * stub;
                    var coordinates = new List<double> { (startLimit + endLimit) / 2, startLimit, endLimit };
                    coordinates.AddRange(entry.Points.Select(point => Coord(point, axis)));
                    if (pinned is not null)
                    {
                        var (origin, span) = axis != 0 ? (pinned.Y, pinned.Height) : (pinned.X, pinned.Width);
                        coordinates.Add(origin - 8);
                        coordinates.Add(origin + span + 8);
                    }
                    if (sourceAxis == targetAxis)
                    {
                        // A two-turn route spends its transverse span plus the two
                        // approach legs. Ignore cuts outside the union of feasible
                        // channels and outside the span of the endpoint ports.
                        var sourceLow = Js.MinOf(starts);
                        var sourceHigh = Js.MaxOf(starts);
                        var targetLow = Js.MinOf(ends);
                        var targetHigh = Js.MaxOf(ends);
                        var acrossLow = Math.Min(sourceLow, targetLow);
                        var acrossHigh = Math.Max(sourceHigh, targetHigh);
                        var alongBudget = length - Math.Max(Math.Max(0, sourceLow - targetHigh), targetLow - sourceHigh);
                        var fromAlong = Coord(start, axis);
                        var toAlong = Coord(end, axis);
                        var low = Math.Max(Math.Max((fromAlong + toAlong - alongBudget) / 2,
                            step > 0 ? startLimit : double.NegativeInfinity), lastStep > 0 ? endLimit : double.NegativeInfinity);
                        var high = Math.Min(Math.Min((fromAlong + toAlong + alongBudget) / 2,
                            step < 0 ? startLimit : double.PositiveInfinity), lastStep < 0 ? endLimit : double.PositiveInfinity);
                        var cuts = new List<double> { startLimit, endLimit, low, high };
                        void CollectCuts(Pt first, Pt second)
                        {
                            var (axisStart, axisEnd, acrossStart, acrossEnd) = axis != 0
                                ? (first.Y, second.Y, first.X, second.X) : (first.X, second.X, first.Y, second.Y);
                            if (Math.Max(acrossStart, acrossEnd) < acrossLow || Math.Min(acrossStart, acrossEnd) > acrossHigh
                                || Math.Max(axisStart, axisEnd) < low || Math.Min(axisStart, axisEnd) > high) return;
                            cuts.Add(axisStart);
                            cuts.Add(axisEnd);
                        }
                        foreach (var rect in obstacles) CollectCuts(new(rect.X, rect.Y), new(rect.X + rect.Width, rect.Y + rect.Height));
                        foreach (var (segmentStart, segmentEnd) in segments) CollectCuts(segmentStart, segmentEnd);
                        var ordered = cuts.Distinct().ToList();
                        Js.Sort(ordered, (a, b) => a - b);
                        coordinates.AddRange(ordered.Skip(1).Select((cut, index) => (ordered[index] + cut) / 2)
                            .Where(value => value >= low && value <= high).ToList());
                    }
                    var channels = coordinates.Distinct().Where(value =>
                        step * (value - startLimit) >= 0 && lastStep * (value - endLimit) >= 0).ToList();
                    Sides? ResidualSides(JsonObject relation) => ReferenceEquals(relation, conn) ? sides : selectedSides.Get(relation);
                    void Consider(List<Pt> points, double drift)
                    {
                        remaining -= 1;
                        residualCandidateCount += 1;
                        var span = RouteLength(points);
                        if (span > length + lengthTolerancePx || !points.All(WithinScene)) return;
                        var labelGap = pinned is not null
                            ? RouteLabelDistance(points, new Rect(pinned.Lx!.Value, pinned.Ly!.Value, 0, 0), double.PositiveInfinity) : 0;
                        var order = best is { } previous
                            ? FirstNonZero(points.Count - previous.Points.Count, labelGap - previous.LabelGap,
                                Math.Abs(span - previous.Length) > lengthTolerancePx ? span - previous.Length : drift - previous.Drift)
                            : -1;
                        if (best is { Crossings: 0 } && order >= 0) return;
                        if (!EndpointSlotsClear([new RouteEntry(conn, points)], others, ResidualSides)
                            || !RouteIsClear(conn, points, geometry with { Crowded = false }, others, reservedLabels, nearby)) return;
                        var crossings = 0;
                        for (var index = 0; index < others.Count; index++)
                        {
                            var before = previousCrossings[index];
                            var current = CrossingPoints(points, others[index], before + 1);
                            if (current > before) return;
                            crossings += current;
                        }
                        if (pinned is not null && crossings >= crossingTotal) return;
                        if (best is { } incumbent && FirstNonZero(crossings - incumbent.Crossings, order) >= 0) return;
                        var rect = pinned ?? LabelRectFor(conn, points, [.. routes, points], labels.Select(label => label.Rect));
                        if (!LabelClears(rect, conn, others, labels, ResidualLabelInBounds)
                            || (rect is not null && !LabelFollowsRoute(rect, points, others.Select(other => other.Points)))
                            || ownedLabels.Any(owned => RouteLabelDistance(points, owned.Rect, owned.Distance) <= owned.Distance)) return;
                        best = (points, sides, rect, span, drift, crossings, labelGap);
                    }
                    foreach (var fromValue in starts.Distinct())
                    {
                        foreach (var toValue in ends.Distinct())
                        {
                            if (remaining == 0) { exhausted = true; break; }
                            var source = WithCoordinate(start, sourceAxis, fromValue);
                            var target = WithCoordinate(end, targetAxis, toValue);
                            var drift = Math.Abs(Coord(start, sourceAxis) - fromValue) + Math.Abs(Coord(end, targetAxis) - toValue);
                            if (sourceAxis != targetAxis)
                            {
                                Consider([source, WithCoordinate(source, axis, Coord(target, axis)), target], drift);
                            }
                            else if (fromValue == toValue)
                            {
                                Consider([source, target], drift);
                            }
                            else
                            {
                                foreach (var channel in channels)
                                {
                                    if (remaining == 0) { exhausted = true; break; }
                                    Consider([source, WithCoordinate(source, axis, channel), WithCoordinate(target, axis, channel), target], drift);
                                }
                                if (exhausted) break;
                            }
                        }
                        if (exhausted) break;
                    }
                    if (exhausted) break;
                }
                if (best is not { } chosen) continue;
                var routed = Rounded(chosen.Points, LabelAtOf(chosen.Rect));
                if (acceptSimplification is not null && connections.Any(connection => connection["label"].Truthy())
                    && !acceptSimplification(other => pathCache.Get(other), other => ReferenceEquals(other, conn) ? routed : pathCache.Get(other))) continue;
                CachePath(conn, routed, chosen.Sides);
                entry.Points = chosen.Points;
                reservedLabels = [.. labels, .. chosen.Rect is null ? [] : new[] { new ReservedLabel(conn, chosen.Rect) }];
            }
        }

        void UncrossEndpointPorts()
        {
            const double combinedLengthTolerancePx = 0.0001;
            // Two elbows can cross because of the order of ports on a shared
            // endpoint side. Exchanging the occupied slots leaves the rest of each
            // path intact and needs no new obstacle or port search.
            var groups = new JsMap<string, List<(RouteEntry Entry, string Side, bool Incoming)>>();
            foreach (var entry in resolvedRoutes)
            {
                var conn = entry.Conn;
                if (entry.Points.Count < 3 || jointlyImproved.Has(conn) || Untouchable(conn) || !AutoSides(conn)) continue;
                var (fromSide, toSide) = selectedSides.Get(conn)!;
                foreach (var (id, side, incoming) in new[] { (conn.Str("from"), fromSide, false), (conn.Str("to"), toSide, true) })
                {
                    var key = $"{id}:{side}";
                    if (!groups.Has(key)) groups.Set(key, []);
                    groups.Get(key)!.Add((entry, side, incoming));
                }
            }
            // Read the elbow outward from the common endpoint, even for an
            // incoming route. The saved path still follows its original direction.
            static Pt EndpointPoint((RouteEntry Entry, string Side, bool Incoming) endpoint, int offset) =>
                endpoint.Entry.Points[endpoint.Incoming ? endpoint.Entry.Points.Count - 1 - offset : offset];
            foreach (var group in groups.Values)
            {
                for (var index = 0; index < group.Count; index++)
                {
                    var leftEndpoint = group[index];
                    foreach (var rightEndpoint in group.Skip(index + 1).ToList())
                    {
                        var (leftEntry, side, _) = leftEndpoint;
                        var rightEntry = rightEndpoint.Entry;
                        if (ReferenceEquals(leftEntry, rightEntry) || leftEntry.Points.Count < 3 || rightEntry.Points.Count < 3
                            || (countSharedEndpointCrossings && CrossingPoints(leftEntry.Points, rightEntry, 1) == 0)) continue;
                        var leftPort = EndpointPoint(leftEndpoint, 0);
                        var leftElbow = EndpointPoint(leftEndpoint, 1);
                        var rightPort = EndpointPoint(rightEndpoint, 0);
                        var rightElbow = EndpointPoint(rightEndpoint, 1);
                        if (Geometry.ProperSegmentIntersection(leftPort, leftElbow, rightElbow, EndpointPoint(rightEndpoint, 2)) is null
                            && Geometry.ProperSegmentIntersection(rightPort, rightElbow, leftElbow, EndpointPoint(leftEndpoint, 2)) is null) continue;
                        RouteEntry[] entries = [leftEntry, rightEntry];
                        var coordinate = side is "left" or "right" ? 1 : 0;
                        Pt[] swapped = [rightPort, leftPort];
                        var candidates = new[] { leftEndpoint, rightEndpoint }.Select((endpoint, entryIndex) =>
                        {
                            var points = endpoint.Entry.Points;
                            var portIndex = endpoint.Incoming ? points.Count - 1 : 0;
                            var elbowIndex = portIndex + (endpoint.Incoming ? -1 : 1);
                            var value = Coord(swapped[entryIndex], coordinate);
                            return new RouteEntry(endpoint.Entry.Conn, Geometry.NormalizeRoutePoints(points.Select((point, i) =>
                                i == portIndex || i == elbowIndex ? WithCoordinate(point, coordinate, value) : point)));
                        }).ToList();
                        if (CrossingPoints(candidates[0].Points, candidates[1], 1) != 0
                            || RouteLength(candidates[0].Points) + RouteLength(candidates[1].Points)
                                > RouteLength(leftEntry.Points) + RouteLength(rightEntry.Points) + combinedLengthTolerancePx) continue;
                        var others = resolvedRoutes.Where(entry => !entries.Contains(entry)).ToList();
                        var labels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, leftEntry.Conn) && !ReferenceEquals(label.Conn, rightEntry.Conn)).ToList();
                        if (!EndpointSlotsClear(candidates, others, conn => selectedSides.Get(conn))) continue;
                        List<RouteEntry> routes = [.. others, .. candidates];
                        var clear = candidates.Select((candidate, entryIndex) => (candidate, entryIndex)).All(item =>
                        {
                            var (conn, points) = (item.candidate.Conn, item.candidate.Points);
                            var geometry = ConnectionGeometry(conn, selectedSides.Get(conn)!);
                            if (!points.All(WithinScene)
                                || !RouteIsClear(conn, points, geometry with { Start = points[0], End = points[^1], Crowded = false },
                                    routes.Where(entry => !ReferenceEquals(entry.Conn, conn)).ToList(), labels)
                                || others.Any(entry => CrossingPoints(points, entry) > CrossingPoints(entries[item.entryIndex].Points, entry))) return false;
                            var rect = LabelRectFor(conn, points, routes.Select(entry => entry.Points), labels.Select(label => label.Rect));
                            if (!LabelClears(rect, conn, routes, labels) || (rect is not null && OverlapsComponent(rect))) return false;
                            if (rect is not null) labels.Add(new(conn, rect));
                            return true;
                        });
                        if (!clear) continue;
                        for (var entryIndex = 0; entryIndex < candidates.Count; entryIndex++)
                        {
                            var (conn, points) = (candidates[entryIndex].Conn, candidates[entryIndex].Points);
                            CachePath(conn, Rounded(points), selectedSides.Get(conn)!);
                            entries[entryIndex].Points = points;
                        }
                        reservedLabels = labels;
                    }
                }
            }
        }

        void SeparateNearbyLanes()
        {
            const double portGapTolerancePx = 0.0001;
            static double Approach(List<Pt> path) => RouteLength(path.Count > 2 ? path.GetRange(path.Count - 2, 2) : path);
            // Slide one leg between existing elbows or on an automatic port.
            // Keep the rest of the route and the ports on other routes stable.
            foreach (var entry in resolvedRoutes)
            {
                var conn = entry.Conn;
                var points = entry.Points;
                if (points.Count < 3 || Untouchable(conn) || conn.Str("from") == conn.Str("to")) continue;
                var sides = selectedSides.Get(conn)!;
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                var geometry = ConnectionGeometry(conn, sides);
                var labels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                var moves = new List<(int Index, int Across, double Value)>();
                foreach (var (end, index, at) in new[] { ("to", points.Count - 2, -1), ("from", 0, 0) })
                {
                    var side = sides.Of(end + "Side");
                    var axis = side is "top" or "bottom" ? 0 : 1;
                    bool LongDeparture(List<Pt> route) => Math.Abs(Coord(route[0], 1 - axis) - Coord(route[1], 1 - axis)) >= MIN_PARALLEL_DEPARTURE;
                    Pt At(List<Pt> route) => at == 0 ? route[0] : route[^1];
                    if (at == 0 && !LongDeparture(points)) continue;
                    var original = Coord(At(points), axis);
                    var neighbors = others.Where(other => other.Conn.Str(end) == conn.Str(end)
                        && selectedSides.Get(other.Conn)!.Of(end + "Side") == side
                        && (at == -1 || LongDeparture(other.Points))).Select(other => Coord(At(other.Points), axis)).ToList();
                    if (!neighbors.Any(value => Math.Abs(value - original) < READABLE_PORT_GAP)) continue;
                    var values = neighbors.SelectMany(value => new[] { value - READABLE_PORT_GAP, value + READABLE_PORT_GAP })
                        .Where(value => neighbors.All(other => Math.Abs(other - value) >= READABLE_PORT_GAP - portGapTolerancePx)).ToList();
                    Js.Sort(values, (a, b) => FirstNonZero(Math.Abs(a - original) - Math.Abs(b - original), a - b));
                    moves.AddRange(values.Select(value => (index, axis, value)));
                }
                foreach (var other in others)
                {
                    if (other.Conn.Str("from") != conn.Str("to") || other.Conn.Str("to") != conn.Str("from")) continue;
                    foreach (var run in CloseReciprocalLanes(points, other.Points))
                    {
                        if (run.Index == 0 || run.Index == points.Count - 2 || run.Separation == 0) continue;
                        moves.Add((run.Index, run.Across, Coord(points[run.Index], run.Across)
                            + JsSign(run.Separation) * (READABLE_PORT_GAP - Math.Abs(run.Separation))));
                    }
                }
                foreach (var (index, across, value) in moves)
                {
                    var next = Geometry.NormalizeRoutePoints(points.Select((point, i) => i == index || i == index + 1 ? WithCoordinate(point, across, value) : point));
                    // Widening the parallel legs must leave room for the marker.
                    if (Approach(next) < Math.Min(Approach(points), 16)
                        || RouteLength(next) > RouteLength(points) + 8 || !RouteMeetsCompositionFloors(next)
                        || !Geometry.PortHasCornerClearance(Component(conn.Str("from"))!, sides.FromSide, next[0])
                        || !Geometry.PortHasCornerClearance(Component(conn.Str("to"))!, sides.ToSide, next[^1])
                        || !next.All(WithinScene)
                        || !EndpointSlotsClear([new RouteEntry(conn, next)], others, other => selectedSides.Get(other))
                        || !RouteIsClear(conn, next, geometry with { Crowded = false }, others, labels)
                        || others.Any(other => CrossingPoints(next, other) > CrossingPoints(points, other))) continue;
                    var rect = LabelRectFor(conn, next, [.. others.Select(other => other.Points), next], labels.Select(label => label.Rect));
                    if (!LabelClears(rect, conn, others, labels)) continue;
                    var routed = Rounded(next, LabelAtOf(rect));
                    if (acceptSimplification is not null && !acceptSimplification(other => pathCache.Get(other),
                        other => ReferenceEquals(other, conn) ? routed : pathCache.Get(other))) continue;
                    entry.Points = next;
                    CachePath(conn, routed, sides);
                    reservedLabels = [.. labels, .. rect is null ? [] : new[] { new ReservedLabel(conn, rect) }];
                    break;
                }
            }
        }

        void SeparateParallelRuns()
        {
            const int probeBudget = 160;
            const int compositionBudget = 12;
            const int maxRunsPerRoute = 6;
            const int maxCompositionsPerRoute = 4;
            const double runLengthTolerancePx = 0.0001;
            static double Approach(List<Pt> path) => RouteLength(path.Count > 2 ? path.GetRange(path.Count - 2, 2) : path);
            (List<ParallelRun> Runs, List<ParallelRun> Borders, double Parallel, double Frame, double Debt) Measure(RouteEntry entry, IEnumerable<RouteEntry> others)
            {
                var runs = others.SelectMany(other => CloseParallelRuns(entry.Points, other.Points, ParallelGap(entry.Conn, other.Conn)).ToList()).ToList();
                var borders = frameBorders.SelectMany(border => CloseParallelRuns(entry.Points, [border.Start, border.End], READABLE_FRAME_GAP).ToList())
                    .Where(run => run.Overlap >= 24).ToList();
                double parallel = 0, frame = 0, debt = 0;
                foreach (var run in runs) parallel += run.Overlap;
                foreach (var run in borders) frame += run.Overlap;
                foreach (var run in runs) debt += run.Overlap * (1 - Math.Abs(run.Separation) / run.Gap);
                return (runs, borders, parallel, frame, debt);
            }
            var ranked = resolvedRoutes.Select(entry => (Entry: entry, Measure: Measure(entry, resolvedRoutes.Where(other => !ReferenceEquals(other, entry))))).ToList();
            Js.Sort(ranked, (a, b) => b.Measure.Debt + b.Measure.Frame - a.Measure.Debt - a.Measure.Frame);
            var probes = probeBudget;
            var compositions = compositionBudget;
            foreach (var (entry, measured) in ranked)
            {
                if (probes == 0 || (!NonZero(measured.Parallel) && !NonZero(measured.Frame))) break;
                var conn = entry.Conn;
                var points = entry.Points;
                if (Untouchable(conn) || conn.Str("from") == conn.Str("to") || !AutoSides(conn)) continue;
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                var before = Measure(entry, others);
                if (!NonZero(before.Parallel) && !NonZero(before.Frame)) continue;
                var oldSides = selectedSides.Get(conn)!;
                var from = Component(conn.Str("from"))!;
                var to = Component(conn.Str("to"))!;
                var labels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                var previousCrossings = others.Select(other => CrossingPoints(points, other)).ToList();
                var budget = Budget(points);
                var length = RouteLength(points);
                var maxLength = length + Math.Min(NonZero(before.Frame) ? 40 : 24, length * 0.2);
                var moves = new List<(List<Pt> Points, Sides Sides)>();
                List<ParallelRun> longest = [.. before.Runs, .. before.Borders];
                Js.Sort(longest, (a, b) => b.Overlap - a.Overlap);
                foreach (var (index, across, separation, _, _, gap, _) in longest.Take(maxRunsPerRoute))
                {
                    var peer = Coord(points[index], across) - separation;
                    foreach (var direction in separation < 0 ? new[] { -1, 1 } : new[] { 1, -1 })
                    {
                        var lane = peer + direction * gap;
                        moves.Add((Geometry.NormalizeRoutePoints(points.Select((point, i) => i == index || i == index + 1 ? WithCoordinate(point, across, lane) : point)), oldSides));
                    }
                }
                // Staggered reciprocal elbows may leave no usable room in their
                // shared corridor. Try a different face with at most one turn.
                static List<Pt> AlternatePorts(Box box, string side, Pt point, Pt previous, string pinnedSide)
                {
                    if (side == pinnedSide) return [previous];
                    var axis = side is "top" or "bottom" ? 0 : 1;
                    var low = (axis != 0 ? box.Y : box.X) + 16;
                    var high = (axis != 0 ? box.Y + box.Height : box.X + box.Width) - 16;
                    return [WithCoordinate(point, axis, Math.Max(low, Math.Min(high, Coord(previous, axis)))), point];
                }
                foreach (var sides in CandidateSidePairs(conn))
                {
                    var geometry = ConnectionGeometry(conn, sides);
                    var starts = AlternatePorts(from, sides.FromSide, geometry.Start, points[0], oldSides.FromSide);
                    var ends = AlternatePorts(to, sides.ToSide, geometry.End, points[^1], oldSides.ToSide);
                    foreach (var first in starts)
                        foreach (var last in ends)
                            foreach (var elbow in new[] { new Pt(first.X, last.Y), new Pt(last.X, first.Y) })
                                moves.Add((Geometry.NormalizeRoutePoints([first, elbow, last]), sides));
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var feasible = new List<(RoutedPath Routed, Sides Sides, LabelRect? Rect, double Gain, double Length)>();
                foreach (var (next, sides) in moves)
                {
                    var key = PointsKey(next);
                    if (seen.Contains(key) || next.Count < 2 || !next.All(WithinScene)
                        || RouteLength(next) > maxLength || next.Count > Math.Max(4, points.Count)
                        || Approach(next) < Math.Min(Approach(points), 16)) continue;
                    seen.Add(key);
                    var after = Measure(new RouteEntry(conn, next), others);
                    if (after.Parallel > before.Parallel + runLengthTolerancePx || after.Frame > before.Frame + runLengthTolerancePx
                        || after.Debt > before.Debt + runLengthTolerancePx
                        || (after.Debt >= before.Debt - runLengthTolerancePx
                            && after.Frame >= before.Frame - runLengthTolerancePx)) continue;
                    var nextBudget = Budget(next);
                    if (nextBudget.RoutesOverSuggestedStretch > budget.RoutesOverSuggestedStretch) continue;
                    if (probes == 0) break;
                    probes -= 1;
                    if (!Geometry.PortHasCornerClearance(from, sides.FromSide, next[0]) || !Geometry.PortHasCornerClearance(to, sides.ToSide, next[^1])
                        || !EndpointSlotsClear([new RouteEntry(conn, next)], others, other => ReferenceEquals(other, conn) ? sides : selectedSides.Get(other))
                        || !RouteIsClear(conn, next, new ConnGeometry(from, to, default, default, sides.FromSide, sides.ToSide), others, [])
                        || others.Select((other, index) => (other, index)).Any(item =>
                            CrossingPoints(next, item.other, previousCrossings[item.index] + 1) > previousCrossings[item.index])) continue;
                    var gain = before.Debt + before.Frame - after.Debt - after.Frame;
                    var rect = LabelRectFor(conn, next, [.. others.Select(other => other.Points), next], labels.Select(label => label.Rect));
                    var hint = LabelClears(rect, conn, others, labels) ? rect : null;
                    feasible.Add((Rounded(next, LabelAtOf(hint)), sides, hint, gain, RouteLength(next)));
                }
                // Provisional labels can block the best lane on paper. Check the
                // final composition, including label ownership, before committing.
                Js.Sort(feasible, (a, b) => FirstNonZero(b.Gain - a.Gain, a.Length - b.Length));
                (RoutedPath Routed, Sides Sides, LabelRect? Rect, double Gain, double Length)? chosen = null;
                foreach (var candidate in feasible.Take(maxCompositionsPerRoute))
                {
                    if (compositions == 0) continue;
                    compositions -= 1;
                    if (acceptSimplification is not null && !acceptSimplification(other => pathCache.Get(other),
                        other => ReferenceEquals(other, conn) ? candidate.Routed : pathCache.Get(other))) continue;
                    chosen = candidate;
                    break;
                }
                if (chosen is not { } selected) continue;
                entry.Points = selected.Routed.Points;
                CachePath(conn, selected.Routed, selected.Sides);
                reservedLabels = [.. labels, .. selected.Rect is null ? [] : new[] { new ReservedLabel(conn, selected.Rect) }];
            }

            // Both facing shafts can use their spare corner clearance when neither
            // one can reach the target while the other stays in its original slot.
            var movable = resolvedRoutes.Where(entry => entry.Points.Count == 2 && !typeOwned.Has(entry.Conn)
                && entry.Conn.Str("from") != entry.Conn.Str("to") && !HasAuthoredRouteGeometry(entry.Conn)
                && !Geometry.HasAuthoredLabelPlacement(entry.Conn) && AutoSides(entry.Conn)).ToList();
            (double Low, double High)? Limits(RouteEntry entry, int axis)
            {
                var (fromSide, toSide) = selectedSides.Get(entry.Conn)!;
                string[] expected = axis != 0 ? ["left", "right"] : ["top", "bottom"];
                if (!expected.Contains(fromSide) || !expected.Contains(toSide) || fromSide == toSide) return null;
                var edges = new[] { entry.Conn.Str("from"), entry.Conn.Str("to") }.Select(id =>
                {
                    var box = Component(id)!;
                    var (start, extent) = axis != 0 ? (box.Y, box.Height) : (box.X, box.Width);
                    var inset = Math.Min(16, extent / 2);
                    return (Low: start + inset, High: start + extent - inset);
                }).ToList();
                return (Math.Max(edges[0].Low, edges[1].Low), Math.Min(edges[0].High, edges[1].High));
            }
            for (var index = 0; index < movable.Count; index++)
            {
                var first = movable[index];
                foreach (var second in movable.Skip(index + 1).ToList())
                {
                    if (probes == 0 || compositions == 0) return;
                    if (!ReciprocalPair(first.Conn, second.Conn)) continue;
                    var gap = ParallelGap(first.Conn, second.Conn);
                    var runs = CloseParallelRuns(first.Points, second.Points, gap).Take(1).ToList();
                    if (runs.Count == 0 || !NonZero(runs[0].Separation)) continue;
                    var run = runs[0];
                    var axis = run.Across;
                    RouteEntry[] pair = run.Separation < 0 ? [first, second] : [second, first];
                    var lowLimits = Limits(pair[0], axis);
                    var highLimits = Limits(pair[1], axis);
                    if (lowLimits is not { } low || highLimits is not { } high) continue;
                    var min = Math.Max(low.Low, high.Low - gap);
                    var max = Math.Min(low.High, high.High - gap);
                    if (min > max) continue;
                    var (a, b) = (Coord(pair[0].Points[0], axis), Coord(pair[1].Points[0], axis));
                    double Clamp(double lane) => Math.Min(max, Math.Max(min, lane));
                    var members = new HashSet<JsonObject>(pair.Select(entry => entry.Conn));
                    var others = resolvedRoutes.Where(entry => !members.Contains(entry.Conn)).ToList();
                    var labels = reservedLabels.Where(label => !members.Contains(label.Conn)).ToList();
                    foreach (var lane in new[] { Clamp((a + b - gap) / 2), Clamp(a), Clamp(b - gap), min, max }.Distinct())
                    {
                        if (probes == 0 || compositions == 0) return;
                        probes -= 1;
                        var candidates = pair.Select((entry, offset) => new RouteEntry(entry.Conn,
                            entry.Points.Select(point => WithCoordinate(point, axis, lane + offset * gap)).ToList())).ToList();
                        if (!EndpointSlotsClear(candidates, others, conn => selectedSides.Get(conn))) continue;
                        if (!candidates.Select((candidate, i) => (candidate, i)).All(item =>
                        {
                            var (candidate, i) = item;
                            List<RouteEntry> peers = [.. others, candidates[1 - i]];
                            var previous = Measure(pair[i], [.. others, pair[1 - i]]);
                            var next = Measure(candidate, peers);
                            return candidate.Points.All(WithinScene) && next.Frame <= previous.Frame + runLengthTolerancePx
                                && next.Parallel <= previous.Parallel + runLengthTolerancePx && next.Debt < previous.Debt
                                && RouteIsClear(candidate.Conn, candidate.Points, ConnectionGeometry(candidate.Conn, selectedSides.Get(candidate.Conn)!), peers, [])
                                && others.All(other => CrossingPoints(candidate.Points, other) <= CrossingPoints(pair[i].Points, other));
                        })) continue;
                        var nextLabels = labels.ToList();
                        List<RouteEntry> routes = [.. others, .. candidates];
                        var alternatives = new JsMap<JsonObject, RoutedPath>();
                        foreach (var candidate in candidates)
                        {
                            var rect = LabelRectFor(candidate.Conn, candidate.Points, routes.Select(route => route.Points), nextLabels.Select(label => label.Rect));
                            var hint = LabelClears(rect, candidate.Conn, routes, nextLabels) ? rect : null;
                            if (hint is not null) nextLabels.Add(new(candidate.Conn, hint));
                            alternatives.Set(candidate.Conn, Rounded(candidate.Points, LabelAtOf(hint)));
                        }
                        compositions -= 1;
                        if (acceptSimplification is not null && !acceptSimplification(conn => pathCache.Get(conn),
                            conn => alternatives.Get(conn) ?? pathCache.Get(conn))) continue;
                        foreach (var entry in pair)
                        {
                            var routed = alternatives.Get(entry.Conn)!;
                            entry.Points = routed.Points;
                            CachePath(entry.Conn, routed, selectedSides.Get(entry.Conn)!);
                        }
                        reservedLabels = nextLabels;
                        break;
                    }
                }
            }
        }

        allowGridSearch = false;
        try
        {
            if (repairAutomaticPorts) StraightenParallelCorridors();
            ImproveReciprocalPairs();
            ImproveComplexRoutes();
            StraightenFacingRoutes();
            // Finish the established route/straightening plan first. Moving a
            // label earlier could prevent a later edge from taking its straight
            // corridor, even though the local candidate was cheaper.
            foreach (var entry in resolvedRoutes)
            {
                var conn = entry.Conn;
                if (jointlyImproved.Has(conn) || Untouchable(conn)) continue;
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                if (entry.Points.Count <= 4 && CrossingCount(conn, entry.Points, others) == 0) continue;
                (RoutedPath Routed, Sides Sides, List<ReservedLabel> Labels)? best = null;
                var bestCost = ReadabilityCost(conn, entry.Points, others);
                if (labelRectFor is not null && reservedLabels.Any(label => !ReferenceEquals(label.Conn, conn)))
                {
                    // One additional side sweep, with no grid search or cascading
                    // relayout. Temporary reservations can be ignored only after a
                    // replacement placement is verified against the complete scene.
                    foreach (var sides in CandidateSidePairs(conn))
                    {
                        var geometry = ConnectionGeometry(conn, sides);
                        RoutedPath routed;
                        bool clear;
                        honourReservedLabels = false;
                        try
                        {
                            routed = RoutedForGeometry(conn, others, geometry);
                            clear = RouteIsClear(conn, routed.Points, geometry, others);
                        }
                        finally
                        {
                            honourReservedLabels = true;
                        }
                        if (!clear || !routed.Points.All(WithinScene)) continue;
                        var cost = ReadabilityCost(conn, routed.Points, others, bestCost);
                        if (cost >= bestCost
                            || CrossingCount(conn, routed.Points, others) > CrossingCount(conn, entry.Points, others)
                            || !EndpointSlotsClear([new RouteEntry(conn, routed.Points)], others, SidesWith(conn, sides))) continue;
                        var labels = RelocatedLabelsFor(conn, routed, others);
                        if (labels is null) continue;
                        best = (routed, sides, labels);
                        bestCost = cost;
                    }
                }
                if (best is not { } chosen) continue;
                CachePath(conn, chosen.Routed, chosen.Sides);
                entry.Points = chosen.Routed.Points;
                reservedLabels = chosen.Labels;
            }
            // A side's midpoint may be blocked even when a corner port has a
            // clear one-bend route. Probe bent automatic routes, keeping
            // all other paths/labels fixed and the existing corner inset intact.
            // Eight perpendicular side pairs, at most three slots per endpoint:
            // 72 cheap candidates per route, without another grid search.
            static bool Horizontal(string side) => side is "left" or "right";
            static List<Pt> Slots(Box rect, string side, Pt preferred)
            {
                var axis = Horizontal(side) ? 1 : 0;
                var origin = Horizontal(side) ? rect.Y : rect.X;
                var size = Horizontal(side) ? rect.Height : rect.Width;
                var inset = Math.Min(AUTOMATIC_PORT_CORNER_GUTTER, size / 2);
                return new[] { Coord(preferred, axis), origin + inset, origin + size - inset }.Distinct()
                    .Select(value => WithCoordinate(preferred, axis, value))
                    .Where(point => Geometry.PortHasCornerClearance(rect, side, point)).ToList();
            }
            foreach (var entry in resolvedRoutes)
            {
                var conn = entry.Conn;
                if (entry.Points.Count < 4 || jointlyImproved.Has(conn) || Untouchable(conn)) continue;
                var others = resolvedRoutes.Where(other => !ReferenceEquals(other, entry)).ToList();
                var labels = reservedLabels.Where(label => !ReferenceEquals(label.Conn, conn)).ToList();
                var crossingsBefore = CrossingCount(conn, entry.Points, others);
                (RoutedPath Routed, Sides Sides, LabelRect? Rect)? best = null;
                var bestCost = ReadabilityCost(conn, entry.Points, others);
                foreach (var sides in CandidateSidePairs(conn))
                {
                    if (Horizontal(sides.FromSide) == Horizontal(sides.ToSide)) continue;
                    var geometry = ConnectionGeometry(conn, sides);
                    foreach (var start in Slots(geometry.From, sides.FromSide, geometry.Start))
                    {
                        foreach (var end in Slots(geometry.To, sides.ToSide, geometry.End))
                        {
                            var corner = Horizontal(sides.FromSide) ? new Pt(end.X, start.Y) : new Pt(start.X, end.Y);
                            var points = Geometry.NormalizeRoutePoints([start, corner, end]);
                            if (points.Count != 3 || !points.All(WithinScene)
                                || !RouteIsClear(conn, points, geometry with { Start = start, End = end, Crowded = false }, others)
                                || !EndpointSlotsClear([new RouteEntry(conn, points)], others, SidesWith(conn, sides))) continue;
                            var cost = ReadabilityCost(conn, points, others, bestCost);
                            if (cost >= bestCost || CrossingCount(conn, points, others) > crossingsBefore) continue;
                            var rect = LabelRectFor(conn, points, [.. others.Select(other => other.Points), points], labels.Select(label => label.Rect));
                            if (!LabelClears(rect, conn, others, labels) || (rect is not null && OverlapsComponent(rect))) continue;
                            best = (Rounded(points), sides, rect);
                            bestCost = cost;
                        }
                    }
                }
                if (best is not { } chosen) continue;
                CachePath(conn, chosen.Routed, chosen.Sides);
                entry.Points = chosen.Routed.Points;
                reservedLabels = [.. labels, .. chosen.Rect is null ? [] : new[] { new ReservedLabel(conn, chosen.Rect) }];
            }
            // Complete the original bounded plan first. Only a remaining crossing
            // can justify using an extra lower corridor; an already clear scene
            // must not grow merely because its labels could move into that space.
            if (readabilityBottomMargin > 0)
            {
                bottom += readabilityBottomMargin;
                // Rerouting a crossing can free a straight corridor that was
                // occupied when the earlier pass examined it.
                if (ImproveComplexRoutes(true)) StraightenFacingRoutes();
            }
            if (repairAutomaticPorts)
            {
                UncrossEndpointPorts();
                SimplifyResidualRoutes();
                if (spreadLanes) SeparateNearbyLanes();
                if (separateRuns) SeparateParallelRuns();
            }
        }
        finally
        {
            allowGridSearch = true;
        }
    }
}
