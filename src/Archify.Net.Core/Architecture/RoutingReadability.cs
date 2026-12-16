using System.Text.Json.Nodes;
using static Archify.Net.RoutingGeometry;

namespace Archify.Net;

// routing-readability.mjs at v3.3.5: improveReadability, a partial of Router so the closure's shared state is the router's.
//
// ponytail: the repairAutomaticPorts passes are C13 (PORT-031): straightenParallelCorridors (:911), the endpoint
// turn of improveComplexRoutes (:296), and uncrossEndpointPorts / simplifyResidualRoutes / separateNearbyLanes /
// separateParallelRuns (:1027), the only callers of acceptSimplification. Their `typeOwned.has(conn)` disjuncts
// (:190, :416, :587, :665, :742, :831) come with them.
public sealed partial class Router
{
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
        bool LabelClears(LabelRect? rect, JsonObject owner, IEnumerable<RouteEntry> entries, List<ReservedLabel> labels)
        {
            if (rect is null) return !owner["label"].Truthy();
            if (!WithinScene(new(rect.X, rect.Y))
                || !WithinScene(new(rect.X + rect.Width, rect.Y + rect.Height))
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
                if (firstGeometry.Crowded || secondGeometry.Crowded) continue;
                var previousLabels = reservedLabels;
                var improved = false;
                reservedLabels = reservedLabels.Where(entry => !ReferenceEquals(entry.Conn, conn) && !ReferenceEquals(entry.Conn, second.Conn)).ToList();
                try
                {
                    List<double> Lanes(ConnGeometry geometry) => new[] { Coord(geometry.Start, axis), Coord(geometry.End, axis) }.Distinct().ToList();
                    RouteEntry Direct(JsonObject relation, ConnGeometry geometry, double lane) =>
                        new(relation, [WithCoordinate(geometry.Start, axis, lane), WithCoordinate(geometry.End, axis, lane)]);
                    Sides? PairSides(JsonObject relation) => ReferenceEquals(relation, conn) ? firstSides
                        : ReferenceEquals(relation, second.Conn) ? secondSides : selectedSides.Get(relation);
                    (RouteEntry First, RouteEntry Second, LabelRect? FirstRect, LabelRect? SecondRect)? best = null;
                    var bestCost = ReadabilityCost(conn, first.Points, [.. others, second])
                        + ReadabilityCost(second.Conn, second.Points, [.. others, first]);
                    foreach (var firstLane in Lanes(firstGeometry))
                    {
                        foreach (var secondLane in Lanes(secondGeometry))
                        {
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
                                return RouteIsClear(item.entry.Conn, item.entry.Points, geometry, [.. others, candidates[1 - item.index]]);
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

        // ponytail: straightenParallelCorridors runs only under repairAutomaticPorts (C13).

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
                    // ponytail: the turn from the existing channel into another target side
                    // (`onlyCrossings && repairAutomaticPorts && ...`, :296) is C13.
                    var routed = RoutedForGeometry(conn, others, geometry);
                    if (!routed.Points.All(WithinScene) || !RouteIsClear(conn, routed.Points, geometry, others)) continue;
                    if (onlyCrossings && CrossingCount(conn, routed.Points, others) >= crossingsBefore) continue;
                    var cost = ReadabilityCost(conn, routed.Points, others);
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
                foreach (var lane in new[] { Coord(start, axis), Coord(end, axis), (Coord(start, axis) + Coord(end, axis)) / 2, (low + high) / 2 }.Select(Clamp).Distinct())
                {
                    List<Pt> points = [WithCoordinate(start, axis, lane), WithCoordinate(end, axis, lane)];
                    if (!points.All(WithinScene)
                        || !EndpointSlotsClear([new RouteEntry(conn, points)], others, SidesWith(conn, sides))
                        || !RouteIsClear(conn, points, geometry, others)
                        || !RouteClearsReservedLabels(conn, points)
                        || CrossingCount(conn, points, others) > crossingsBefore) continue;
                    var rect = LabelRectFor(conn, points, [.. others.Select(other => other.Points), points], otherLabels.Select(label => label.Rect));
                    if (!LabelClears(rect, conn, others, otherLabels)) continue;
                    CachePath(conn, Rounded(points), sides);
                    entry.Points = points;
                    reservedLabels = [.. otherLabels, .. rect is null ? [] : new[] { new ReservedLabel(conn, rect) }];
                    break;
                }
            }
        }

        allowGridSearch = false;
        try
        {
            // ponytail: `if (repairAutomaticPorts) straightenParallelCorridors();` (:911) is C13.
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
                        var cost = ReadabilityCost(conn, routed.Points, others);
                        if (cost >= bestCost || !clear || !routed.Points.All(WithinScene)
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
                            var cost = ReadabilityCost(conn, points, others);
                            if (cost >= bestCost || points.Count != 3 || !points.All(WithinScene)
                                || !EndpointSlotsClear([new RouteEntry(conn, points)], others, SidesWith(conn, sides))
                                || !RouteIsClear(conn, points, geometry with { Start = start, End = end, Crowded = false }, others)
                                || CrossingCount(conn, points, others) > crossingsBefore) continue;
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
            // ponytail: `if (repairAutomaticPorts) { uncrossEndpointPorts(); simplifyResidualRoutes(); ... }` (:1027) is C13.
        }
        finally
        {
            allowGridSearch = true;
        }
    }
}
