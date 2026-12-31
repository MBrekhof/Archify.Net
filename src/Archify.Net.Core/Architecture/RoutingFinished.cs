using System.Text.Json.Nodes;
using static Archify.Net.RoutingGeometry;

namespace Archify.Net;

// routing-finished.mjs at v3.5.0 (createFinishedRouteRepairs), a partial of Router.
public sealed partial class Router
{
    const double shortJogPx = 28;
    const double pathLengthTolerancePx = 0.0001;

    readonly record struct Jog(int Offset, int Axis);

    static List<Jog> Jogs(List<Pt> points)
    {
        var jogs = new List<Jog>();
        for (var offset = 0; offset + 3 < points.Count; offset++)
        {
            var (a, b, c, d) = (points[offset], points[offset + 1], points[offset + 2], points[offset + 3]);
            var axis = a.X == b.X ? 1 : 0;
            if (Coord(b, axis) == Coord(c, axis) && Coord(c, 1 - axis) == Coord(d, 1 - axis)
                && (Coord(b, axis) - Coord(a, axis)) * (Coord(d, axis) - Coord(c, axis)) > 0
                && Math.Abs(Coord(c, 1 - axis) - Coord(b, 1 - axis)) < shortJogPx) jogs.Add(new(offset, axis));
        }
        return jogs;
    }

    // `JSON.stringify(points)` as a Set key.
    internal static string PointsKey(List<Pt> points) =>
        Js.Stringify(new JsonArray([.. points.Select(point => (JsonNode?)new JsonArray(point.X, point.Y))]));

    static bool InViewBox(Pt point, IReadOnlyList<double> viewBox) =>
        point.X >= 0 && point.Y >= 0 && point.X <= viewBox[0] && point.Y <= viewBox[1];

    static RouteBudget Budget(List<Pt> points) => Geometry.RouteBudgetMetrics([new RoutedRelation(points)]);

    static bool AutoSides(JsonObject conn) => !AuthoredSide(conn, "fromSide") && !AuthoredSide(conn, "toSide");

    // Work on the finished plan. Changing a port during the greedy pass can
    // steal a later route's corridor or change an authored route's fallback.
    public void SimplifyFinishedRoutes(IReadOnlyList<double> viewBox, IReadOnlyList<BorderSegment> borders, FinishedRouteAccept accept,
        JsMap<JsonObject, LabelRect>? detachedLabels = null, Func<JsonObject, List<Pt>, bool>? shouldConsider = null, bool repeat = false)
    {
        var entries = RoutedEntries();
        // A long vertical bypass that continues beyond the side wall needs
        // room for its caption. Keep the ordinary gap for internal lanes.
        List<ParallelRun> FrameRuns(List<Pt> points, bool widenExits = false)
        {
            var runs = new List<ParallelRun>();
            foreach (var (side, start, end) in borders)
            {
                var gap = widenExits && side is "left" or "right" ? 2 * READABLE_FRAME_GAP : 8;
                foreach (var run in CloseParallelRuns(points, [start, end], gap))
                {
                    if (gap > 8 && run.Overlap >= 2 * gap
                        && Math.Abs(points[run.Index].Y - points[run.Index + 1].Y) > run.Overlap + READABLE_FRAME_GAP) runs.Add(run with { Side = side });
                    // A narrow run still qualifies for the original two-sided repair.
                    if (run.Overlap >= 8 && Math.Abs(run.Separation) < 8) runs.Add(run with { Gap = 8 });
                }
            }
            return runs;
        }
        const int compositionBudget = 48;
        const int maxCompositionsPerRoute = 8;
        var compositions = compositionBudget;
        for (var pass = 0; pass < (repeat ? 2 : 1) && compositions != 0; pass += 1)
        {
            var changed = false;
            foreach (var entry in entries)
            {
                var conn = entry.Conn;
                var points = entry.Points;
                if (compositions == 0) break;
                if (pass > 0 && points.Count <= 2) continue;
                if (!(shouldConsider?.Invoke(conn, points) ?? true) || conn.Str("from") == conn.Str("to") || HasAuthoredRouteGeometry(conn)
                    || Geometry.HasAuthoredLabelPlacement(conn) || !AutoSides(conn)) continue;
                var runs = FrameRuns(points, conn["label"].Truthy());
                var detached = points.Count == 2 ? detachedLabels?.Get(conn) : null;
                if (detachedLabels is not null ? detached is null : points.Count <= 2 && runs.Count == 0) continue;
                var wiggles = Jogs(points);
                var oldSides = selectedSides.Get(conn)!;
                var from = Component(conn.Str("from"))!;
                var to = Component(conn.Str("to"))!;
                var candidates = new List<(List<Pt> Points, Sides Sides)>();
                void Add(List<Pt> raw, Sides? sides = null) => candidates.Add((Geometry.NormalizeRoutePoints(raw), sides ?? oldSides));
                var facing = FacingPortCorridor(from, to);
                var others = entries.Where(other => !ReferenceEquals(other, entry)).ToList();
                if (facing is not null)
                {
                    var (fromSide, toSide, axis, low, high, _) = facing;
                    if (low <= high)
                    {
                        var start = Geometry.Anchor(from, fromSide);
                        var end = Geometry.Anchor(to, toSide);
                        var mid = (low + high) / 2;
                        var lanes = new List<double> { mid, Coord(start, axis), Coord(end, axis), Coord(points[0], axis), Coord(points[^1], axis),
                            (low + mid) / 2, (mid + high) / 2, low, high };
                        // Include the edges of occupied slots and card shadows. A clear
                        // lane can sit between a spread port and the edge of the overlap.
                        var cuts = new List<double>();
                        foreach (var other in others)
                        {
                            var sides = selectedSides.Get(other.Conn)!;
                            foreach (var (id, side, point) in new[] { (other.Conn.Str("from"), sides.FromSide, other.Points[0]),
                                (other.Conn.Str("to"), sides.ToSide, other.Points[^1]) })
                            {
                                if ((id == conn.Str("from") && side == fromSide) || (id == conn.Str("to") && side == toSide))
                                {
                                    var spacing = PortSpacing(conn, other.Conn);
                                    cuts.Add(Coord(point, axis) - spacing);
                                    cuts.Add(Coord(point, axis) + spacing);
                                }
                            }
                        }
                        var min = Math.Min(Coord(start, 1 - axis), Coord(end, 1 - axis));
                        var max = Math.Max(Coord(start, 1 - axis), Coord(end, 1 - axis));
                        foreach (var box in components.Values)
                        {
                            if (ReferenceEquals(box, from) || ReferenceEquals(box, to)) continue;
                            var (boxStart, size, edge, span) = axis != 0
                                ? (box.X, box.Width, box.Y, box.Height) : (box.Y, box.Height, box.X, box.Width);
                            if (boxStart <= max + 2 && boxStart + size >= min - 2) { cuts.Add(edge - 3); cuts.Add(edge + span + 3); }
                        }
                        var inside = cuts.Where(lane => lane > low && lane < high).ToList();
                        Js.Sort(inside, (a, b) => FirstNonZero(Math.Abs(a - mid) - Math.Abs(b - mid), a - b));
                        lanes.AddRange(inside.Take(12));
                        if (detached is not null)
                        {
                            var center = axis != 0 ? detached.Y + detached.Height / 2 : detached.X + detached.Width / 2;
                            Js.Sort(lanes, (a, b) => Math.Abs(a - center) - Math.Abs(b - center));
                        }
                        foreach (var lane in lanes.Select(value => Math.Max(low, Math.Min(high, value))).Distinct())
                            Add([WithCoordinate(start, axis, lane), WithCoordinate(end, axis, lane)], new(fromSide, toSide));
                    }
                }
                foreach (var (offset, axis) in wiggles)
                {
                    var (a, d) = (points[offset], points[offset + 3]);
                    foreach (var lane in new[] { Coord(a, 1 - axis), Coord(d, 1 - axis) })
                        Add([.. points.Take(offset), WithCoordinate(a, 1 - axis, lane), WithCoordinate(d, 1 - axis, lane), .. points.Skip(offset + 4)]);
                }
                foreach (var (index, across, separation, _, _, gap, side) in runs)
                {
                    var border = Coord(points[index], across) - separation;
                    foreach (var lane in side is not null ? new[] { side == "left" ? border - gap : border + gap }
                        : [border - READABLE_FRAME_GAP, border + READABLE_FRAME_GAP, border - gap, border + gap])
                        Add(points.Select((point, i) => i == index || i == index + 1 ? WithCoordinate(point, across, lane) : point).ToList());
                }
                if (points.Count >= 4)
                {
                    // The earlier elbow sweep uses provisional label reservations. Retry
                    // the natural elbows against the final masks and occupied ports.
                    foreach (var axis in new[] { 0, 1 })
                    {
                        var fromSide = axis != 0 ? (to.Cy < from.Cy ? "top" : "bottom") : (to.Cx < from.Cx ? "left" : "right");
                        var toSide = axis != 0 ? (to.Cx < from.Cx ? "right" : "left") : (to.Cy < from.Cy ? "bottom" : "top");
                        var start = Geometry.Anchor(from, fromSide);
                        var end = Geometry.Anchor(to, toSide);
                        static List<Pt> Ports(Pt point, Box box, string side, int across, Pt previous, string oldSide)
                        {
                            var (low, high) = PortLaneLimits(box, across);
                            List<double> values = [Coord(point, across), .. side == oldSide ? new[] { Coord(previous, across) } : [], low, high];
                            return values.Distinct().Select(lane => WithCoordinate(point, across, lane)).ToList();
                        }
                        foreach (var first in Ports(start, from, fromSide, 1 - axis, points[0], oldSides.FromSide))
                            foreach (var last in Ports(end, to, toSide, axis, points[^1], oldSides.ToSide))
                                Add([first, WithCoordinate(first, axis, Coord(last, axis)), last], new(fromSide, toSide));
                    }
                }
                if (candidates.Count == 0) continue;
                var oldBudget = Budget(points);
                var oldLength = RouteLength(points);
                static double Approach(List<Pt> path) => RouteLength(path.Count > 2 ? path.GetRange(path.Count - 2, 2) : path);
                var minApproach = Math.Min(Approach(points), runs.Count > 0 ? microSegmentPx : Math.Max(16, 9 * RouteStrokeWidth(conn)));
                List<int>? crossings = null;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var attempts = maxCompositionsPerRoute;
                foreach (var (next, sides) in candidates)
                {
                    if (attempts == 0 || compositions == 0) break;
                    var key = PointsKey(next);
                    if (!seen.Add(key)) continue;
                    if (next.Count < 2 || next.Count > points.Count || FrameRuns(next).Count > 0
                        || Approach(next) < minApproach || (runs.Count == 0 && RouteLength(next) > oldLength + pathLengthTolerancePx)
                        || Jogs(next).Count > wiggles.Count
                        || !next.All(point => InViewBox(point, viewBox))
                        || !Geometry.PortHasCornerClearance(from, sides.FromSide, next[0]) || !Geometry.PortHasCornerClearance(to, sides.ToSide, next[^1])
                        || !EndpointSlotsClear([new RouteEntry(conn, next)], others,
                            other => ReferenceEquals(other, conn) ? sides : selectedSides.Get(other), (points, oldSides))
                        || !RouteIsClear(conn, next, new ConnGeometry(from, to, default, default, sides.FromSide, sides.ToSide), others, [])) continue;
                    var nextBudget = Budget(next);
                    crossings ??= others.Select(other => CrossingPoints(points, other)).ToList();
                    if (nextBudget.RoutesOverSuggestedStretch > oldBudget.RoutesOverSuggestedStretch
                        || others.Select((other, index) => (other, index)).Any(item => CrossingPoints(next, item.other, crossings[item.index] + 1) > crossings[item.index]
                            || CloseParallelRuns(next, item.other.Points, 3).Any(run => run.Overlap >= 8))) continue;
                    attempts -= 1;
                    compositions -= 1;
                    var routed = Rounded(next);
                    if (!accept(conn, routed, sides, runs.Count > 0, detached is not null)) continue;
                    CachePath(conn, routed, sides);
                    entry.Points = next;
                    changed = true;
                    break;
                }
            }
            if (!changed) break;
        }
    }

    // A route candidate of repairFinishedRoutes: `{ conn, points, sides, metrics, gain, length, blockingPeer }`, or a shifted
    // incident peer `{ conn, points, sides, metrics, from, to }`.
    sealed class RepairCandidate(JsonObject conn, List<Pt> points, Sides sides, RouteBudget metrics, double gain, double length)
        : RouteEntry(conn, points)
    {
        public Sides Sides { get; } = sides;
        public RouteBudget Metrics { get; } = metrics;
        public double Gain { get; } = gain;
        public double Length { get; } = length;
        public RouteEntry? BlockingPeer { get; init; }
        public Box? From { get; init; }
        public Box? To { get; init; }
    }

    readonly record struct FaceEndpoint(string? Id, string Side, Pt Point, int Index);

    // Compare finished geometry with the complete scene. Each accepted change
    // removes a counted signal or a jog, without adding bends or crossing
    // previously uncrossed pairs. A pair can exchange space before either
    // route is installed. Upstream's `{ tryIncidentRepairs = true }` default is never used: every caller passes the flag.
    // Returns whether a route changed, or null when no route was worth a repair.
    public bool? RepairFinishedRoutes(IReadOnlyList<double> viewBox, IReadOnlyList<BorderSegment> borders, Func<IReadOnlyList<RouteChange>, bool> accept,
        bool tryIncidentRepairs = false, bool checkBypasses = false)
    {
        var entries = RoutedEntries();
        bool Movable(RouteEntry entry) => entry.Conn.Str("from") != entry.Conn.Str("to")
            && !HasAuthoredRouteGeometry(entry.Conn) && !Geometry.HasAuthoredLabelPlacement(entry.Conn)
            && (tryIncidentRepairs || AutoSides(entry.Conn));
        bool Crossing(RouteEntry a, RouteEntry b, double limit = 1) => CrossingPoints(a.Points, b, limit) != 0;
        int CrossingCountOf(RouteEntry a, RouteEntry b) => CrossingPoints(a.Points, b);
        List<FaceEndpoint> Endpoints(RouteEntry entry, Sides sides) =>
        [
            new(entry.Conn.Str("from"), sides.FromSide, entry.Points[0], 0),
            new(entry.Conn.Str("to"), sides.ToSide, entry.Points[^1], entry.Points.Count - 1),
        ];
        // `sharedFaces(next, peer)`: the peer is a routed entry, so its sides are the selected ones.
        List<(FaceEndpoint Port, FaceEndpoint Contact)> SharedFaces(RouteEntry next, Sides nextSides, RouteEntry peer) =>
            Endpoints(next, nextSides).SelectMany(a => Endpoints(peer, selectedSides.Get(peer.Conn)!)
                .Where(b => a.Id == b.Id && a.Side == b.Side).Select(b => (a, b))).ToList();
        var budgets = new JsMap<JsonObject, RouteBudget>();
        foreach (var entry in entries) budgets.Set(entry.Conn, Budget(entry.Points));
        List<RouteEntry> CrossingPeers(RouteEntry entry) => entries.Where(peer => !ReferenceEquals(peer, entry) && Crossing(entry, peer)).ToList();
        bool Grazes(RouteEntry entry) => checkBypasses && !ClearsBypass(components, entry.Conn, entry.Points);
        var flagged = entries.Where(entry =>
        {
            if (!Movable(entry)) return false;
            var metrics = budgets.Get(entry.Conn)!;
            return metrics.RoutesOverSuggestedBends != 0 || metrics.RoutesOverSuggestedStretch != 0 || CrossingPeers(entry).Count > 0 || Grazes(entry);
        }).ToList();
        if (flagged.Count == 0) return null;

        static double Terminal(List<Pt> points) => RouteLength(points.Count > 2 ? points.GetRange(points.Count - 2, 2) : points);
        static int AxisOf(string side) => side is "left" or "right" ? 1 : 0;
        double MinimumApproachFor(RouteEntry entry) => Math.Min(Terminal(entry.Points), Math.Max(16, 9 * RouteStrokeWidth(entry.Conn)));
        bool InScene(Pt point) => InViewBox(point, viewBox);
        const int repairProbeBudget = 12_000;
        const int repairCompositionBudget = 40;
        var probes = repairProbeBudget;
        var compositions = repairCompositionBudget;

        List<RepairCandidate> Alternatives(RouteEntry entry, List<RouteEntry> peers, int limit, bool joint, bool slideIncident = false)
        {
            var conn = entry.Conn;
            var before = entry.Points;
            var oldSides = selectedSides.Get(conn)!;
            var bends = budgets.Get(conn)!.RoutesOverSuggestedBends;
            var stretch = budgets.Get(conn)!.RoutesOverSuggestedStretch;
            var crossed = peers.Where(peer => Crossing(entry, peer)).ToHashSet();
            var minimumApproach = MinimumApproachFor(entry);
            var oldLength = RouteLength(before);
            var maxPoints = slideIncident ? Math.Min(4, before.Count) : before.Count;
            var oldJogs = Jogs(before).Count;
            var grazing = Grazes(entry);
            var fromBox = Component(conn.Str("from"))!;
            var toBox = Component(conn.Str("to"))!;
            var inferred = InferredSides(conn);
            // Keep an obstacle bypass on its inferred faces when those faces
            // cannot connect by a cheap bridge. A shortcut through different
            // faces would discard the route the obstacle search was meant to find.
            var keepEndpointSides = before.Count >= 6
                && oldSides.FromSide == inferred.FromSide && oldSides.ToSide == inferred.ToSide
                && !RouteClearsComponents(conn, RoutedForGeometryWithoutGrid(conn, [], ConnectionGeometry(conn, oldSides)).Points, 2, []);
            var seen = new HashSet<string>(StringComparer.Ordinal) { PointsKey(before) };
            var candidates = new List<RepairCandidate>();
            void Consider(List<Pt> raw, Sides sides, Box from, Box to)
            {
                if (limit == 0 || probes == 0) return;
                limit -= 1;
                probes -= 1;
                var points = Geometry.NormalizeRoutePoints(raw);
                if (points.Count < 2 || points.Count > maxPoints || Terminal(points) < minimumApproach
                    || points.Skip(1).Select((end, index) => (end, index)).Any(item => item.end.X != points[item.index].X && item.end.Y != points[item.index].Y)
                    || !points.All(InScene)) return;
                if (!joint && !grazing && crossed.Count == 0 && stretch == 0 && !(keepEndpointSides && oldJogs != 0) && points.Count > 4) return;
                // Budget, jog and frame checks depend only on the normalized
                // coordinates. A duplicate fails them identically. Record the
                // first occurrence before testing its particular endpoint sides.
                if (!seen.Add(PointsKey(points)) || !Geometry.RouteHonorsEndpointSides(points, sides.FromSide, sides.ToSide)) return;
                var metrics = Budget(points);
                var bendGain = bends - metrics.RoutesOverSuggestedBends;
                var stretchGain = stretch - metrics.RoutesOverSuggestedStretch;
                var jogGain = oldJogs - Jogs(points).Count;
                if (bendGain < 0 || stretchGain < 0 || jogGain < 0 || ParallelFrameRunLength(points, borders) != 0) return;
                var next = new RouteEntry(conn, points);
                RouteEntry? blockingPeer = null;
                Sides? SidesOf(JsonObject other) => ReferenceEquals(other, conn) ? sides : selectedSides.Get(other);
                if (slideIncident)
                {
                    foreach (var peer in peers)
                    {
                        var crosses = Crossing(next, peer);
                        var incident = RelationshipsShareEndpoint(conn, peer.Conn) && SharedFaces(next, sides, peer).Count > 0;
                        if (!incident)
                        {
                            if (crosses && !crossed.Contains(peer)) return;
                            continue;
                        }
                        if (!crosses && EndpointSlotsClear([next], [peer], SidesOf)) continue;
                        if (blockingPeer is not null || !Movable(peer)) return;
                        blockingPeer = peer;
                    }
                    if (blockingPeer is null) return;
                }
                var others = blockingPeer is not null ? peers.Where(peer => !ReferenceEquals(peer, blockingPeer)).ToList() : peers;
                if (!Geometry.PortHasCornerClearance(from, sides.FromSide, points[0])
                    || !Geometry.PortHasCornerClearance(to, sides.ToSide, points[^1])
                    || !EndpointSlotsClear([next], others, SidesOf, slideIncident ? null : (before, oldSides))
                    || !RouteIsClear(conn, points, new ConnGeometry(from, to, default, default, sides.FromSide, sides.ToSide), others, [])) return;
                var removed = crossed.Count;
                foreach (var peer in others)
                {
                    if (!Crossing(next, peer)) continue;
                    if (!crossed.Contains(peer)) return;
                    removed -= 1;
                }
                var length = RouteLength(points);
                var gain = bendGain + stretchGain + removed + (grazing && !Grazes(next) ? 1 : 0);
                var shorterJog = keepEndpointSides && jogGain > 0 && length <= oldLength + pathLengthTolerancePx;
                if (slideIncident && gain <= 0) return;
                if (gain == 0 && ((!joint && !shorterJog) || length > oldLength + interiorSegmentPx)) return;
                candidates.Add(new(conn, points, sides, metrics, gain, length) { BlockingPeer = blockingPeer });
            }
            List<double> Ports(Box box, string side, int axis, Pt preferred, Pt oldPort)
            {
                var (low, high) = PortLaneLimits(box, axis);
                var values = new List<double> { Coord(preferred, axis), Coord(oldPort, axis), low, high, (low + high) / 2 };
                foreach (var (other, field, sideField) in incidentEndpoints.Get(box.Id) ?? [])
                {
                    if (ReferenceEquals(other, conn) || selectedSides.Get(other)!.Of(sideField) != side) continue;
                    var otherPoints = pathCache.Get(other)!.Points;
                    var value = Coord(field == "from" ? otherPoints[0] : otherPoints[^1], axis);
                    var gap = PortSpacing(conn, other);
                    values.Add(value - gap);
                    values.Add(value + gap);
                }
                return values.Where(value => value >= low && value <= high).Distinct().Take(8).ToList();
            }
            for (var index = 1; index + 1 < before.Count; index += 1)
            {
                var first = before[index - 1];
                var last = before[index];
                var axis = first.Y == last.Y ? 1 : 0;
                var lane = Coord(first, axis);
                // Sliding a whole leg keeps the neighbouring legs perpendicular.
                double[] offsets = [-READABLE_FRAME_GAP, -4, 4, READABLE_FRAME_GAP, .. grazing ? new[] { -BYPASS_CLEARANCE, BYPASS_CLEARANCE } : []];
                List<double?> cuts = [index >= 2 ? Coord(before[index - 2], axis) : null, Coord(before[index + 1], axis), .. offsets.Select(offset => (double?)(lane + offset))];
                foreach (var cut in cuts)
                {
                    if (cut is not { } value) continue;
                    Consider(before.Select((point, i) => i == index - 1 || i == index ? WithCoordinate(point, axis, value) : point).ToList(),
                        oldSides, fromBox, toBox);
                }
            }
            if (keepEndpointSides && before.Count == 6 && !joint && (stretch != 0 || crossed.Count > 0))
            {
                var axis = AxisOf(oldSides.FromSide);
                var bypass = Coord(before[2], axis);
                // Keep the clear bypass corridor and move the contacts toward it.
                // The original turn stations still leave room to clear the blocker.
                if (axis == AxisOf(oldSides.ToSide) && bypass == Coord(before[3], axis))
                {
                    List<double> NearBypass(Box box, Pt port)
                    {
                        var (low, high) = PortLaneLimits(box, axis);
                        double Clamp(double lane) => Math.Min(high, Math.Max(low, lane));
                        var near = Clamp(bypass);
                        var readable = Clamp(bypass + JsSign(Coord(port, axis) - bypass) * shortJogPx);
                        return new[] { Coord(port, axis), near, readable, (Coord(port, axis) + readable) / 2 }.Distinct().ToList();
                    }
                    foreach (var source in NearBypass(fromBox, before[0]))
                        foreach (var target in NearBypass(toBox, before[^1]))
                            Consider([WithCoordinate(before[0], axis, source), WithCoordinate(before[1], axis, source),
                                before[2], before[3], WithCoordinate(before[4], axis, target), WithCoordinate(before[5], axis, target)],
                                oldSides, fromBox, toBox);
                }
            }
            foreach (var sides in CandidateSidePairs(conn))
            {
                if (limit == 0 || probes == 0) break;
                if (keepEndpointSides && (sides.FromSide != oldSides.FromSide || sides.ToSide != oldSides.ToSide)) continue;
                var (from, to, start, end, fromSide, toSide, _) = ConnectionGeometry(conn, sides);
                var sourceAxis = AxisOf(fromSide);
                var targetAxis = AxisOf(toSide);
                var along = 1 - sourceAxis;
                var starts = Ports(from, fromSide, sourceAxis, start, before[0]);
                var ends = Ports(to, toSide, targetAxis, end, before[^1]);
                if (sourceAxis == targetAxis)
                {
                    var (low, high) = PortLaneLimits(to, targetAxis);
                    foreach (var lane in starts)
                        if (lane >= low && lane <= high)
                            Consider([WithCoordinate(start, sourceAxis, lane), WithCoordinate(end, targetAxis, lane)], sides, from, to);
                }
                var launch = OutwardStub(start, fromSide, interiorSegmentPx);
                var land = OutwardStub(end, toSide, Math.Max(interiorSegmentPx, minimumApproach));
                var channels = new[] { (Coord(start, along) + Coord(end, along)) / 2, Coord(launch, along), Coord(land, along) }
                    .Concat(before.Select(point => Coord(point, along))).Distinct().ToList();
                // Start with the geometry chosen by the ordinary router, then look
                // beyond its first bridge without reopening the full obstacle grid.
                Consider(RoutedForGeometryWithoutGrid(conn, peers, new ConnGeometry(from, to, start, end, sides.FromSide, sides.ToSide)).Points, sides, from, to);
                foreach (var source in starts)
                {
                    foreach (var target in ends)
                    {
                        var first = WithCoordinate(start, sourceAxis, source);
                        var last = WithCoordinate(end, targetAxis, target);
                        if (sourceAxis != targetAxis)
                        {
                            Consider([first, WithCoordinate(first, along, Coord(last, along)), last], sides, from, to);
                            if (maxPoints >= 5 && (crossed.Count > 0 || stretch != 0 || joint))
                            {
                                var firstStub = OutwardStub(first, fromSide, interiorSegmentPx);
                                var lastStub = OutwardStub(last, toSide, Math.Max(interiorSegmentPx, minimumApproach));
                                foreach (var distance in new double[] { 0, interiorSegmentPx })
                                {
                                    var firstTurn = OutwardStub(firstStub, fromSide, distance);
                                    var lastTurn = OutwardStub(lastStub, toSide, distance);
                                    Consider([first, firstTurn, WithCoordinate(firstTurn, sourceAxis, Coord(lastTurn, sourceAxis)), lastTurn, last], sides, from, to);
                                }
                            }
                        }
                        else
                        {
                            foreach (var channel in channels)
                                Consider([first, WithCoordinate(first, along, channel), WithCoordinate(last, along, channel), last], sides, from, to);
                        }
                    }
                }
            }
            Js.Sort(candidates, (a, b) => FirstNonZero(b.Gain - a.Gain, a.Points.Count - b.Points.Count, a.Length - b.Length));
            return candidates;
        }

        var repaired = false;
        bool Install(IReadOnlyList<RepairCandidate> candidates)
        {
            if (compositions == 0) return false;
            compositions -= 1;
            var changes = candidates.Select(candidate => new RouteChange(candidate.Conn, candidate.Sides, Rounded(candidate.Points))).ToList();
            if (!accept(changes)) return false;
            for (var index = 0; index < changes.Count; index++)
            {
                var (conn, sides, routed) = changes[index];
                CachePath(conn, routed, sides);
                entries.First(entry => ReferenceEquals(entry.Conn, conn)).Points = routed.Points;
                budgets.Set(conn, candidates[index].Metrics);
            }
            repaired = true;
            return true;
        }

        const int maxSingleRouteProbes = 1_550;
        const int maxSingleRouteCompositions = 5;
        foreach (var entry in flagged)
        {
            if (compositions == 0 || probes == 0) break;
            var peers = entries.Where(peer => !ReferenceEquals(peer, entry)).ToList();
            var metrics = budgets.Get(entry.Conn)!;
            if (metrics.RoutesOverSuggestedBends == 0 && metrics.RoutesOverSuggestedStretch == 0 && !Grazes(entry)
                && !peers.Any(peer => Crossing(entry, peer))) continue;
            foreach (var candidate in Alternatives(entry, peers, maxSingleRouteProbes, false).Take(maxSingleRouteCompositions))
                if (Install([candidate])) break;
        }
        const int maxCrossingPairs = 6;
        const int maxPairedRouteProbes = 950;
        const int pairedRouteShortlistSize = 12;
        var pairProbes = maxCrossingPairs;
        var crossingPairsDone = false;
        foreach (var entry in flagged)
        {
            if (crossingPairsDone) break;
            foreach (var peer in CrossingPeers(entry))
            {
                if (pairProbes == 0 || compositions == 0 || probes == 0) { crossingPairsDone = true; break; }
                if (!Movable(peer) || flagged.IndexOf(peer) < flagged.IndexOf(entry)) continue;
                pairProbes -= 1;
                var others = entries.Where(other => !ReferenceEquals(other, entry) && !ReferenceEquals(other, peer)).ToList();
                var first = Alternatives(entry, others, maxPairedRouteProbes, true).Take(pairedRouteShortlistSize).ToList();
                var second = Alternatives(peer, others, maxPairedRouteProbes, true).Take(pairedRouteShortlistSize).ToList();
                var installed = false;
                foreach (var a in first)
                {
                    foreach (var b in second)
                    {
                        Sides? SidesOf(JsonObject conn) => ReferenceEquals(conn, a.Conn) ? a.Sides : ReferenceEquals(conn, b.Conn) ? b.Sides : selectedSides.Get(conn);
                        if (Crossing(a, b) || RouteOverlapsResolved(a.Conn, a.Points, [b])
                            || RouteOverlapsResolved(b.Conn, b.Points, [a]) || !EndpointSlotsClear([a, b], others, SidesOf)) continue;
                        if (Install([a, b])) { installed = true; break; }
                    }
                    if (installed) break;
                }
            }
        }

        if (!tryIncidentRepairs) return repaired;
        const int incidentProbeBudget = 4_000;
        const int incidentCompositionBudget = 16;
        const int maxIncidentRouteProbes = 1_000;
        probes = incidentProbeBudget;
        compositions = incidentCompositionBudget;

        IEnumerable<RepairCandidate> ShiftedIncidentPeers(RepairCandidate next, RouteEntry peer)
        {
            const double laneCoordinateTolerancePx = 0.0001;
            var (conn, points) = (peer.Conn, peer.Points);
            var sides = selectedSides.Get(conn)!;
            var from = Component(conn.Str("from"))!;
            var to = Component(conn.Str("to"))!;
            var gap = PortSpacing(next.Conn, conn);
            var straight = points.Count == 2;
            foreach (var (port, contact) in SharedFaces(next, next.Sides, peer))
            {
                var axis = AxisOf(contact.Side);
                var (low, high) = PortLaneLimits(Component(contact.Id!)!, axis);
                if (straight)
                {
                    var (otherLow, otherHigh) = PortLaneLimits(contact.Index == 0 ? to : from, axis);
                    low = Math.Max(low, otherLow);
                    high = Math.Min(high, otherHigh);
                }
                var lane = Coord(contact.Point, axis);
                var wanted = Coord(port.Point, axis);
                var adjacent = contact.Index == 0 ? 1 : contact.Index - 1;
                foreach (var slot in new[] { wanted - gap, wanted + gap, low, high }.Distinct())
                {
                    if (slot < low || slot > high || Math.Abs(slot - lane) < laneCoordinateTolerancePx) continue;
                    var shifted = Geometry.NormalizeRoutePoints(points.Select((point, index) =>
                        index == contact.Index || index == adjacent ? WithCoordinate(point, axis, slot) : point));
                    if (!shifted.All(InScene) || Terminal(shifted) < MinimumApproachFor(peer)
                        || ParallelFrameRunLength(shifted, borders) != 0) continue;
                    var metrics = Budget(shifted);
                    var previous = budgets.Get(conn)!;
                    if (metrics.RoutesOverSuggestedBends > previous.RoutesOverSuggestedBends
                        || metrics.RoutesOverSuggestedStretch > previous.RoutesOverSuggestedStretch) continue;
                    yield return new(conn, shifted, sides, metrics, 0, 0) { From = from, To = to };
                }
            }
        }

        bool ImprovesPair(RouteEntry entry, RouteEntry peer, RepairCandidate next, RepairCandidate shifted, List<RouteEntry> others)
        {
            var before = CrossingCountOf(entry, peer);
            var after = CrossingCountOf(next, shifted);
            if (after > before) return false;
            foreach (var (old, candidate) in new[] { (entry, (RouteEntry)next), (peer, shifted) })
            {
                foreach (var other in others)
                {
                    var oldCount = CrossingCountOf(old, other);
                    var newCount = CrossingCountOf(candidate, other);
                    if (newCount > oldCount) return false;
                    before += oldCount;
                    after += newCount;
                }
            }
            static double Debt(RouteBudget metrics) => metrics.RoutesOverSuggestedBends + metrics.RoutesOverSuggestedStretch;
            return after < before || (after == 0 && Debt(next.Metrics) + Debt(shifted.Metrics)
                < Debt(budgets.Get(entry.Conn)!) + Debt(budgets.Get(peer.Conn)!));
        }

        foreach (var entry in flagged)
        {
            if (compositions == 0 || probes == 0) break;
            var metrics = budgets.Get(entry.Conn)!;
            if (metrics.RoutesOverSuggestedBends == 0 && metrics.RoutesOverSuggestedStretch == 0 && CrossingPeers(entry).Count == 0) continue;
            var peers = entries.Where(peer => !ReferenceEquals(peer, entry)).ToList();
            if (!peers.Any(peer => Movable(peer) && RelationshipsShareEndpoint(entry.Conn, peer.Conn))) continue;
            var done = false;
            foreach (var next in Alternatives(entry, peers, maxIncidentRouteProbes, true, true))
            {
                var peer = next.BlockingPeer!;
                var others = peers.Where(other => !ReferenceEquals(other, peer)).ToList();
                Sides? SidesOf(JsonObject conn) => ReferenceEquals(conn, next.Conn) ? next.Sides : selectedSides.Get(conn);
                if (!RoundedPathClearsComponents(next.Conn, next.Points)) continue;
                foreach (var shifted in ShiftedIncidentPeers(next, peer))
                {
                    if (compositions == 0) { done = true; break; }
                    if (!EndpointSlotsClear([next, shifted], others, SidesOf)
                        || !RouteIsClear(next.Conn, next.Points, new ConnGeometry(Component(next.Conn.Str("from"))!, Component(next.Conn.Str("to"))!,
                            default, default, next.Sides.FromSide, next.Sides.ToSide), [shifted], [])
                        || !RouteIsClear(shifted.Conn, shifted.Points, new ConnGeometry(shifted.From!, shifted.To!, default, default,
                            shifted.Sides.FromSide, shifted.Sides.ToSide), [.. others, next], [])
                        || !RoundedPathClearsComponents(shifted.Conn, shifted.Points)
                        || !ImprovesPair(entry, peer, next, shifted, others)) continue;
                    if (Install([next, shifted])) { done = true; break; }
                }
                if (done) break;
            }
        }
        return repaired;
    }

    // Keep the current plan unless a bounded search can expose a masked
    // approach or find room for a blocked label within the route budgets.
    // `repairMaskedApproach(conn, [width, height], accept(next, sides, shorter), blockedLabel = false)`.
    public bool RepairMaskedApproach(JsonObject conn, double[] viewBox, Func<RoutedPath, Sides, bool, bool> accept, bool blockedLabel = false)
    {
        if (HasAuthoredRouteGeometry(conn) || Geometry.HasAuthoredLabelPlacement(conn) || !AutoSides(conn)) return false;
        var (width, height) = (viewBox[0], viewBox[1]);
        var current = PlannedPath(conn);
        if (current.Points.Count != 4 && !(blockedLabel && current.Points.Count >= 2)) return false;
        var sides = selectedSides.Get(conn)!;
        var from = Component(conn.Str("from"))!;
        var to = Component(conn.Str("to"))!;
        var others = RoutedEntries().Where(entry => !ReferenceEquals(entry.Conn, conn)).ToList();
        var crossingCounts = others.Select(other => CrossingPoints(current.Points, other)).ToList();
        var budget = Budget(current.Points);
        var currentLength = RouteLength(current.Points);
        var candidates = new List<(List<Pt> Points, Sides Sides, double Length)>();
        static bool VerticalFace(string side) => side is "top" or "bottom";
        void Add(List<Pt> points, string fromSide, string toSide) => candidates.Add((points, new(fromSide, toSide), RouteLength(points)));

        var first = current.Points[0];
        var last = current.Points[^1];
        if (sides.FromSide != sides.ToSide && VerticalFace(sides.FromSide) == VerticalFace(sides.ToSide))
        {
            var axis = VerticalFace(sides.FromSide) ? 0 : 1;
            foreach (var lane in new[] { Coord(last, axis), Coord(first, axis) }.Distinct())
                Add([WithCoordinate(first, axis, lane), WithCoordinate(last, axis, lane)], sides.FromSide, sides.ToSide);
        }
        // An outside lane can expose a label that cannot fit inside the facing
        // corridor. Test the near lane at the same bend count as the dogleg.
        foreach (var side in SIDE_ORDER)
        {
            var axis = VerticalFace(side) ? 0 : 1;
            var start = Geometry.Anchor(from, side);
            var end = Geometry.Anchor(to, side);
            var outward = side is "top" or "left" ? -1 : 1;
            var lane = (outward < 0 ? Math.Min(Coord(start, 1 - axis), Coord(end, 1 - axis)) : Math.Max(Coord(start, 1 - axis), Coord(end, 1 - axis)))
                + outward * AUTOMATIC_PORT_CORNER_GUTTER;
            var (fromLow, fromHigh) = PortLaneLimits(from, axis);
            var (toLow, toHigh) = PortLaneLimits(to, axis);
            foreach (var fromLane in new[] { Coord(start, axis), fromLow, fromHigh })
            {
                foreach (var toLane in new[] { Coord(end, axis), toLow, toHigh })
                {
                    var source = WithCoordinate(start, axis, fromLane);
                    var target = WithCoordinate(end, axis, toLane);
                    Add([source, WithCoordinate(source, 1 - axis, lane), WithCoordinate(target, 1 - axis, lane), target], side, side);
                }
            }
        }
        const int compositionBudget = 8;
        var remainingCompositions = compositionBudget;
        Js.Sort(candidates, (a, b) => a.Length - b.Length);
        foreach (var (points, candidateSides, length) in candidates)
        {
            var nextBudget = Budget(points);
            var next = new RouteEntry(conn, points);
            if (points.Any(point => point.X < 0 || point.Y < 0 || point.X > width || point.Y > height)
                || nextBudget.RoutesOverSuggestedBends > budget.RoutesOverSuggestedBends
                || nextBudget.RoutesOverSuggestedStretch > budget.RoutesOverSuggestedStretch
                || !Geometry.PortHasCornerClearance(from, candidateSides.FromSide, points[0])
                || !Geometry.PortHasCornerClearance(to, candidateSides.ToSide, points[^1])
                || !EndpointSlotsClear([next], others, other => selectedSides.Get(other))
                || !RouteIsClear(conn, points, new ConnGeometry(from, to, default, default, candidateSides.FromSide, candidateSides.ToSide), others, [])
                || others.Select((other, index) => (other, index)).Any(item => CrossingPoints(points, item.other) > crossingCounts[item.index])) continue;
            if (remainingCompositions == 0) break;
            remainingCompositions -= 1;
            var routed = Rounded(points);
            if (!accept(routed, candidateSides, length < currentLength)) continue;
            CachePath(conn, routed, candidateSides);
            return true;
        }
        return false;
    }

    // Math.sign: NaN stays NaN, a zero keeps its sign.
    static double JsSign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;
}
