using System.Text.Json.Nodes;

namespace Archify.Net;

// A close parallel run of two routes (routing-geometry.mjs parallelSegmentRuns / closeParallelRuns): `index` is the
// segment of the first route, `across` the axis the two runs are separated on, `gap` the threshold closeParallelRuns used.
public readonly record struct ParallelRun(int Index, int Across, double Separation, double Overlap, double Gap = 0);
// A pinned label lying on one leg of a route (pinnedLabelLaneObstacles).
public readonly record struct PinnedLaneObstacle(int Index, int Axis, double Low, double High, double Clearance);
// facingSides / facingPortCorridor.
public sealed record FacingSides(string FromSide, string ToSide, int Axis);
public sealed record FacingCorridor(string FromSide, string ToSide, int Axis, double Low, double High, double Offset);

// routing-geometry.mjs at v3.3.5.
public static class RoutingGeometry
{
    public const double LABEL_CLEARANCE = 4;
    public static readonly string[] SIDE_ORDER = ["right", "bottom", "left", "top"];
    public const double READABLE_PORT_GAP = 22;
    public const double MIN_PARALLEL_DEPARTURE = 48;
    public const double READABLE_FRAME_GAP = 12;
    public const double AUTOMATIC_PORT_CORNER_GUTTER = 16;
    const double PARALLEL_RUN_TOLERANCE_PX = 0.0001;

    public static double Coord(Pt point, int axis) => axis == 0 ? point.X : point.Y;

    public static Pt WithCoordinate(Pt point, int axis, double value) => axis != 0 ? new(point.X, value) : new(value, point.Y);

    public static double RouteLabelDistance(IReadOnlyList<Pt> points, Rect rect, double limit)
    {
        var distance = double.PositiveInfinity;
        for (var index = 1; index < points.Count; index += 1)
            // Math.min(distance, null) is 0 in JS: an invalid segment reads as touching.
            distance = Math.Min(distance, Geometry.SegmentRectClearanceWithin(new(points[index - 1], points[index]), rect, Math.Min(limit, distance)) ?? 0);
        return distance;
    }

    public static bool LabelFollowsRoute(Rect rect, IReadOnlyList<Pt> points, IEnumerable<IReadOnlyList<Pt>> others)
    {
        var distance = RouteLabelDistance(points, rect, 20);
        return distance <= 20 && others.All(other => RouteLabelDistance(other, rect, distance) > distance);
    }

    // `{ relation: conn, label: conn.label, ...connectionLabelBoxAt(conn, [lx, ly]) }`, the record createArchitectureRouter
    // and the readability passes build around the box.
    public static LabelRect ConnectionLabelBoxAt(JsonObject conn, Pt at)
    {
        var width = Math.Max(30, Utils.TextUnits(conn.Str("label")) * 4.8 + 10) + ChangeEdgeLabelExtraWidth(conn);
        return new LabelRect { Relation = conn, Label = conn.Str("label"), X = at.X - width / 2, Y = at.Y - 10, Width = width, Height = 14, Lx = at.X, Ly = at.Y };
    }

    // ponytail: move to Shared (change-marks.mjs changeEdgeLabelExtraWidth, C8) after merge.
    static double ChangeEdgeLabelExtraWidth(JsonObject item) => item.Str("change") is "added" or "modified" or "removed" ? 12 : 0;

    public static double HorizontalLabelClearance(JsonObject conn) =>
        conn["label"].Truthy() ? ConnectionLabelBoxAt(conn, new(0, 0)).Width + 28 : 0;

    public static double ParallelFrameRunLength(IReadOnlyList<Pt> points, IEnumerable<BorderSegment> borders, double clearance = 8)
    {
        double total = 0;
        foreach (var run in ParallelSegmentRuns(points, borders.Select(border => new Segment(border.Start, border.End)), clearance))
            if (run.Overlap >= 24) total += run.Overlap;
        return total;
    }

    public static (double Low, double High) PortLaneLimits(Rect box, int axis)
    {
        var (start, size) = axis != 0 ? (box.Y, box.Height) : (box.X, box.Width);
        var inset = Math.Min(AUTOMATIC_PORT_CORNER_GUTTER, size / 2);
        return (start + inset, start + size - inset);
    }

    public static FacingSides? FacingSidesOf(Rect from, Rect to)
    {
        if (from.X + from.Width <= to.X) return new("right", "left", 1);
        if (to.X + to.Width <= from.X) return new("left", "right", 1);
        if (from.Y + from.Height <= to.Y) return new("bottom", "top", 0);
        if (to.Y + to.Height <= from.Y) return new("top", "bottom", 0);
        return null;
    }

    public static FacingCorridor? FacingPortCorridor(Rect from, Rect to)
    {
        if (FacingSidesOf(from, to) is not { } facing) return null;
        var axis = facing.Axis;
        var (fromLow, fromHigh) = PortLaneLimits(from, axis);
        var (toLow, toHigh) = PortLaneLimits(to, axis);
        return new(facing.FromSide, facing.ToSide, axis, Math.Max(fromLow, toLow), Math.Min(fromHigh, toHigh),
            (fromLow + fromHigh - toLow - toHigh) / 2);
    }

    public static bool ReciprocalPair(JsonObject left, JsonObject right) =>
        left.Str("from") == right.Str("to") && left.Str("to") == right.Str("from");

    public static double RouteStrokeWidth(JsonObject relation) =>
        relation.Num("width") is { } width && width != 0 && !double.IsNaN(width) ? width : relation.Str("variant") == "emphasis" ? 1.8 : 1.5;

    public static double PinnedLabelClearance(JsonObject conn) => 4 + RouteStrokeWidth(conn) / 2;

    public static IEnumerable<PinnedLaneObstacle> PinnedLabelLaneObstacles(JsonObject conn, IReadOnlyList<Pt> points, IEnumerable<Rect> pins)
    {
        var clearance = PinnedLabelClearance(conn);
        for (var index = 0; index < points.Count - 1; index++)
        {
            var start = points[index];
            var end = points[index + 1];
            var axis = start.X == end.X ? 0 : 1;
            if (Coord(start, axis) != Coord(end, axis)) continue;
            foreach (var pin in pins)
            {
                if ((Geometry.SegmentRectClearanceWithin(new(start, end), pin, clearance) ?? 0) >= clearance) continue;
                var (low, high) = axis == 0 ? (pin.X, pin.X + pin.Width) : (pin.Y, pin.Y + pin.Height);
                yield return new(index, axis, low, high, clearance);
            }
        }
    }

    static IEnumerable<ParallelRun> ParallelSegmentRuns(IReadOnlyList<Pt> points, IEnumerable<Segment> peerSegments, double gap)
    {
        for (var index = 0; index + 1 < points.Count; index += 1)
        {
            var start = points[index];
            var end = points[index + 1];
            var axis = start.Y == end.Y ? 0 : 1;
            var across = 1 - axis;
            if (Coord(start, across) != Coord(end, across)) continue;
            foreach (var (peerStart, peerEnd) in peerSegments)
            {
                var separation = Coord(start, across) - Coord(peerStart, across);
                if (Coord(peerStart, across) != Coord(peerEnd, across) || Math.Abs(separation) >= gap) continue;
                var overlap = Math.Min(Math.Max(Coord(start, axis), Coord(end, axis)), Math.Max(Coord(peerStart, axis), Coord(peerEnd, axis)))
                    - Math.Max(Math.Min(Coord(start, axis), Coord(end, axis)), Math.Min(Coord(peerStart, axis), Coord(peerEnd, axis)));
                if (overlap > PARALLEL_RUN_TOLERANCE_PX) yield return new(index, across, separation, overlap);
            }
        }
    }

    public static IEnumerable<ParallelRun> CloseParallelRuns(IReadOnlyList<Pt> points, IReadOnlyList<Pt> otherPoints, double gap)
    {
        foreach (var run in ParallelSegmentRuns(points, Geometry.PolylineSegments(otherPoints), gap - PARALLEL_RUN_TOLERANCE_PX))
            yield return run with { Gap = gap };
    }

    public static double ParallelGap(JsonObject left, JsonObject right)
    {
        var arrowheadWidth = 3.5 * (RouteStrokeWidth(left) + RouteStrokeWidth(right));
        return Math.Max(ReciprocalPair(left, right) ? 28 : 18, arrowheadWidth + 4);
    }

    public static (double Length, double Debt) ParallelRunMeasures(IReadOnlyList<(JsonObject Relation, IReadOnlyList<Pt> Points)> routes)
    {
        double length = 0;
        double debt = 0;
        for (var index = 0; index < routes.Count; index++)
        {
            var (relation, points) = routes[index];
            for (var peer = index + 1; peer < routes.Count; peer += 1)
            {
                var other = routes[peer];
                foreach (var run in CloseParallelRuns(points, other.Points, ParallelGap(relation, other.Relation)))
                {
                    length += run.Overlap;
                    debt += run.Overlap * (1 - Math.Abs(run.Separation) / run.Gap);
                }
            }
        }
        return (length, debt);
    }

    public static IEnumerable<ParallelRun> CloseReciprocalLanes(IReadOnlyList<Pt> points, IReadOnlyList<Pt> otherPoints)
    {
        foreach (var run in ParallelSegmentRuns(points, Geometry.PolylineSegments(otherPoints), READABLE_PORT_GAP))
            if (run.Overlap >= 32) yield return run;
    }

    public static bool RelationshipsShareEndpoint(JsonObject left, JsonObject right) =>
        left.Str("from") == right.Str("from")
        || left.Str("from") == right.Str("to")
        || left.Str("to") == right.Str("from")
        || left.Str("to") == right.Str("to");

    public static Pt OutwardStub(Pt point, string? side, double distance = 24)
    {
        var (dx, dy) = side switch { "left" => (-1.0, 0.0), "right" => (1.0, 0.0), "top" => (0.0, -1.0), "bottom" => (0.0, 1.0), _ => (0.0, 0.0) };
        return new(point.X + dx * distance, point.Y + dy * distance);
    }

    public static bool HasAuthoredRouteGeometry(JsonObject? conn) =>
        conn is not null && (
            conn["via"].Truthy()
            || (conn["route"].Truthy() && conn.Str("route") != "auto")
            || conn.ContainsKey("channelX")
            || conn.ContainsKey("channelY"));

    public static double RouteLength(IReadOnlyList<Pt> points)
    {
        double total = 0;
        for (var index = 1; index < points.Count; index++)
            total = total + Math.Abs(points[index].X - points[index - 1].X) + Math.Abs(points[index].Y - points[index - 1].Y);
        return total;
    }
}
