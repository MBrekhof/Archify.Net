using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-route-candidates.mjs: feasibility, cost and the candidate families of an automatic route, and the caption positions that
// go with them. Three members stayed in WorkflowCompilation.cs: RouteClearsUnrelatedNodes, FirstRouteNodeCollision and the two
// predicates IsReadableAutomaticRoute / IndependentAutomaticRoute. ReadablePresetRejection is in WorkflowCompilation.Pins.cs.
internal sealed partial class WorkflowCompilation
{
    const double TrackPitch = 12;
    const int MaxStackWrapTracks = 5;   // Bound the search per port pair on dense stacks.

    // What one createWorkflowRouteCandidates call owns. SimplifyLaneChanges measures against a second one: a grid with the settled
    // captions. The two reference-keyed tables are upstream's WeakSet and WeakMap over `points` arrays.
    sealed class CandidateSearch(SpatialGrid<ObstacleItem> grid)
    {
        public SpatialGrid<ObstacleItem> Grid { get; } = grid;
        public List<SceneObstacle>? SceneLabelObstacles;
        public List<Frame>? CompositionFrames;
        public List<Frame>? ExceptionFrames;
        public List<BorderSegment>? LaneBorders;
        public (JsonObject Edge, int RouteCount, bool Found)? LastExit;
        public readonly JsMap<JsonObject, (int RouteCount, List<(Pt A, Pt B)> Arrivals)> LaterArrivals = new();
        public readonly HashSet<object> ReservedApproaches = new(ReferenceEqualityComparer.Instance);
        // Remember the choice with the candidate so later routes see exactly the
        // box we paint, even if another candidate uses the same endpoints.
        public readonly Dictionary<object, Pt> CandidateLabels = new(ReferenceEqualityComparer.Instance);
    }

    CandidateSearch search;
    readonly bool fixedGeometry;
    readonly double leftmostNodeEdge = double.PositiveInfinity;
    SpatialGrid<ObstacleItem> obstacleGrid => search.Grid;
    double LaneRight => layout.LaneX + layout.LaneW;
    double OutsideRight => LaneRight + (layout.AutomaticSpacing || ParallelTracks ? HardRouteRhythm.Interior : TrackPitch);
    bool ParallelTracks => WorkflowModel.Truthy(layoutFeedback.ParallelTracks ?? 0);
    FinalJoin? FinalJoin => layoutFeedback.JoinProbe?.FinalJoin;
    JsMap<string, BranchTrack>? BranchTracks => layoutFeedback.JoinProbe?.BranchTracks;
    BottomBypass? BottomBypass => layoutFeedback.JoinProbe?.BottomBypass;
    double InnerReturnX
    {
        get
        {
            double x = 0;
            foreach (var id in FinalJoin?.Blockers ?? [])
            {
                var card = nodes.Get(id)!;
                x = Math.Max(x, card.X + card.Width + HardRouteRhythm.Interior);
            }
            return x;
        }
    }
    double EdgeLabelH => layout.Craft ? CraftEdgeHeight : EdgeLabelHeight;
    double EdgeLabelUp => layout.Craft ? CraftEdgeAscent : EdgeLabelAscent;
    // The text baseline of a caption whose pill is centred on y = 0.
    const double CenterBaseline = EdgeLabelAscent - EdgeLabelHeight / 2;

    // `scene.laneIndex.get(lane)`: NaN for an unknown lane, so every comparison is false as with undefined.
    double Row(JsonNode? lane) => lanes.LaneIndex.Has(IdKey(lane)) ? lanes.LaneIndex.Get(IdKey(lane)) : double.NaN;
    JsonObject? LaneAt(double row) => row >= 0 && row < workflow.Lanes.Count ? workflow.Lanes[(int)row] : null;
    JsonObject LastLane => workflow.Lanes[^1];
    bool SameLane(Box a, Box b) => StrictEquals(Lane(a), Lane(b));
    double LaneBottom(JsonNode? lane) => lanes.LaneTop(lane) + lanes.LaneHeight(lane);
    static Rect RectOf(Frame frame) => new(frame.X, frame.Y, frame.Width, frame.Height);
    double CaptionWidth(JsonObject edge) => WorkflowLabelWidth(edge.Str("label"), edge);
    double CraftCaptionWidth(JsonObject edge) => WorkflowLabelWidth(edge.Str("label"), edge, true, layout.Craft);
    static bool HasLabel(JsonObject edge) => edge["label"].Truthy();
    IReadOnlyList<Pt>? RoutedPoints(JsonObject edge) => pathCache.Get(edge)?.Points;
    bool UnpinnedRoute(JsonObject edge) => IndependentAutomaticRoute(edge) && !Geometry.HasAuthoredLabelPlacement(edge) && !edge.ContainsKey("bias");

    static IEnumerable<double> SymmetricTrackOffsets(double pitch, double levels)
    {
        yield return 0;
        for (var rank = 1; rank <= levels; rank++)
        {
            yield return -rank * pitch;
            yield return rank * pitch;
        }
    }

    static Pt OutwardStub(Pt point, string side, double distance = HardRouteRhythm.Interior)
    {
        var (dx, dy) = side switch { "left" => (-1, 0), "right" => (1, 0), "top" => (0, -1), "bottom" => (0, 1), _ => (0, 0) };
        return new(point.X + dx * distance, point.Y + dy * distance);
    }

    static bool OrthogonalRoute(IReadOnlyList<Pt> points)
    {
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) return false;
            if (index == 0) continue;
            var previous = points[index - 1];
            var dx = Math.Abs(point.X - previous.X);
            var dy = Math.Abs(point.Y - previous.Y);
            if (dx <= 0.0001 == dy <= 0.0001) return false;
        }
        return true;
    }

    static List<Pt> CorridorViaX(Pt start, Pt end, string fromSide, string toSide, double x, double stub = HardRouteRhythm.Interior)
    {
        var startStub = OutwardStub(start, fromSide, stub);
        var endStub = OutwardStub(end, toSide, stub);
        return [startStub, new(x, startStub.Y), new(x, endStub.Y), endStub];
    }

    static bool ProperAxisCrossing(Pt a, Pt b, Pt c, Pt d)
    {
        var firstHorizontal = Math.Abs(a.Y - b.Y) <= 0.0001;
        var secondHorizontal = Math.Abs(c.Y - d.Y) <= 0.0001;
        if (firstHorizontal == secondHorizontal) return false;
        var (h0, h1) = firstHorizontal ? (a, b) : (c, d);
        var (v0, v1) = firstHorizontal ? (c, d) : (a, b);
        var x = v0.X;
        var y = h0.Y;
        return x > Math.Min(h0.X, h1.X) + 0.0001 && x < Math.Max(h0.X, h1.X) - 0.0001
            && y > Math.Min(v0.Y, v1.Y) + 0.0001 && y < Math.Max(v0.Y, v1.Y) - 0.0001;
    }

    // Two interior shafts share a column gap regardless of their directions.
    // The column retry also separates horizontal runs, keeping the existing stub rule.
    static double ParallelDeficit(List<Pt> points, List<Pt> otherPoints, bool columnTracks, bool parallelTracks)
    {
        var left = Geometry.NormalizeRoutePoints(points);
        var right = Geometry.NormalizeRoutePoints(otherPoints);
        double worst = 0;
        for (var a = 1; a < left.Count; a++)
        {
            for (var b = 1; b < right.Count; b++)
            {
                var horizontal = Math.Abs(left[a].Y - left[a - 1].Y) <= 0.0001 && Math.Abs(right[b].Y - right[b - 1].Y) <= 0.0001;
                var vertical = Math.Abs(left[a].X - left[a - 1].X) <= 0.0001 && Math.Abs(right[b].X - right[b - 1].X) <= 0.0001;
                if (!horizontal && !vertical) continue;
                var axis = horizontal ? 0 : 1;
                var interiorRuns = (parallelTracks || (columnTracks && vertical)) && a > 1 && a < left.Count - 1 && b > 1 && b < right.Count - 1;
                if (!interiorRuns && (Ax(left[a], axis) - Ax(left[a - 1], axis)) * (Ax(right[b], axis) - Ax(right[b - 1], axis)) >= 0) continue;
                var pitch = !interiorRuns ? HardRouteRhythm.Endpoint : parallelTracks ? TrackPitch : HardRouteRhythm.Interior;
                var gap = Math.Abs(Ax(left[a], 1 - axis) - Ax(right[b], 1 - axis));
                if (gap <= 0.0001 || gap >= pitch) continue;
                var overlap = Math.Min(Math.Max(Ax(left[a], axis), Ax(left[a - 1], axis)), Math.Max(Ax(right[b], axis), Ax(right[b - 1], axis)))
                    - Math.Max(Math.Min(Ax(left[a], axis), Ax(left[a - 1], axis)), Math.Min(Ax(right[b], axis), Ax(right[b - 1], axis)));
                worst = Math.Max(worst, Math.Max(0, overlap - (interiorRuns ? 0 : 24)) * (pitch - gap));
            }
        }
        return worst;
    }

    // `(left[dimension] || 0) - (right[dimension] || 0)` over the priority order; ties are real (Js.Sort stays stable).
    static double CompareCost(Cost left, Cost right)
    {
        for (var index = 0; index < left.V.Length; index++)
        {
            var a = Js.Or(left.V[index], 0);
            var b = Js.Or(right.V[index], 0);
            if (a != b) return a - b;
        }
        return 0;
    }

    bool NearExceptionOutline(Pt a, Pt b)
    {
        if (!workflow.Auto || layout.ColumnFrames is not null) return false;
        search.ExceptionFrames ??= [.. CompositionFrames().Where(frame => frame.Kind == "exception-lane")];
        const double gap = HardRouteRhythm.Interior;
        return search.ExceptionFrames.Any(frame => a.X == b.X
            ? Math.Max(a.Y, b.Y) >= frame.Y && Math.Min(a.Y, b.Y) <= frame.Y + frame.Height
                && Math.Min(Math.Abs(a.X - frame.X), Math.Abs(a.X - frame.X - frame.Width)) < gap
            : Math.Max(a.X, b.X) >= frame.X && Math.Min(a.X, b.X) <= frame.X + frame.Width
                && Math.Min(Math.Abs(a.Y - frame.Y), Math.Abs(a.Y - frame.Y - frame.Height)) < gap);
    }

    // Horizontal detours can turn just outside the last card. Give the
    // vertical leg the same clearance as a dedicated right-side bypass.
    Pt CorridorStub(Pt point, string side)
    {
        var stub = OutwardStub(point, side);
        if (workflow.Auto && layout.ColumnFrames is null && side == "right")
        {
            var tight = !layoutFeedback.RelaxLaneEscape && stub.X > LaneRight - HardRouteRhythm.Interior;
            if (tight || (layout.AutomaticSpacing && stub.X >= LaneRight)) stub = stub with { X = Math.Max(stub.X, LaneRight + HardRouteRhythm.Interior) };
        }
        if (!layoutFeedback.RelaxExceptionOutline && side is "left" or "right" && NearExceptionOutline(stub, stub))
            stub = stub with { X = side == "left" ? layout.LaneX - HardRouteRhythm.Interior : OutsideRight };
        return stub;
    }

    List<Pt> CorridorViaY(Pt start, Pt end, string fromSide, string toSide, double y)
    {
        var startStub = CorridorStub(start, fromSide);
        var endStub = CorridorStub(end, toSide);
        return [startStub, new(startStub.X, y), new(endStub.X, y), endStub];
    }

    static bool RouteClearsEndpointNodes(IReadOnlyList<Pt> points, Box from, Box to)
    {
        var lastSegment = points.Count - 2;
        for (var index = 0; index <= lastSegment; index++)
        {
            var segment = new Segment(points[index], points[index + 1]);
            if (index > 0 && Geometry.SegmentIntersectsRect(segment, from)) return false;
            if (index < lastSegment && Geometry.SegmentIntersectsRect(segment, to)) return false;
        }
        return true;
    }

    static bool RouteMeetsHardRhythm(IReadOnlyList<Pt> points)
    {
        if (points.Count == 2)
            return Js.Hypot(points[1].X - points[0].X, points[1].Y - points[0].Y) + 0.0001 >= HardRouteSegmentMinimum(points, 0);
        for (var index = 0; index < points.Count - 1; index++)
        {
            var point = points[index];
            var length = Math.Abs(points[index + 1].X - point.X) + Math.Abs(points[index + 1].Y - point.Y);
            if (!(length + 0.0001 >= HardRouteSegmentMinimum(points, index))) return false;
        }
        return true;
    }

    bool RouteLabelClearsNodes(Rect? label)
    {
        if (label is not { } rect) return true;
        // The comparison shrinks the rect by two pixels, so only nodes inside the
        // shrunk box can fail it.
        var queryBox = new GridBox(rect.X + 2, rect.X + rect.Width - 2, rect.Y + 2, rect.Y + rect.Height - 2);
        foreach (var item in obstacleGrid.Query(queryBox))
        {
            if (item.Kind != "node") continue;
            if (Geometry.RectsOverlap(rect, item.Node!, -2)) return false;
        }
        return true;
    }

    // `{ ...edge }` without labelDx and labelDy: another object than the edge, as upstream's copy is.
    readonly JsMap<JsonObject, JsonObject> bareLabelEdges = new();
    JsonObject BareLabelEdge(JsonObject edge)
    {
        if (bareLabelEdges.Get(edge) is { } known) return known;
        var bare = edge.DeepClone().AsObject();
        bare.Remove("labelDx");
        bare.Remove("labelDy");
        bareLabelEdges.Set(edge, bare);
        return bare;
    }
    static bool HasLabelOffset(JsonObject edge) => edge.ContainsKey("labelDx") || edge.ContainsKey("labelDy");

    // Routing measures the label without labelDx/labelDy. Those offsets move
    // only the rendered label, which final validation checks as drawn.
    JsonObject LabelRoutingEdge(JsonObject edge) => HasLabelOffset(edge) && IndependentAutomaticRoute(edge) ? BareLabelEdge(edge) : edge;

    // A fixed-v1 labelAt pins the original single-line mask to this baseline.
    EdgeCaption CaptionBox(JsonObject edge, Pt point) =>
        WorkflowEdgeCaptionBox(edge, point, workflow.SchemaVersion != 1 || !edge["labelAt"].Truthy(), layout.Craft);

    EdgeCaption? CandidateCaption(JsonObject edge, IReadOnlyList<Pt> points) =>
        HasLabel(edge) ? CaptionBox(edge, WorkflowEdgeLabelPoint(LabelRoutingEdge(edge), points)) : null;
    Rect? CandidateLabelRect(JsonObject edge, IReadOnlyList<Pt> points) => CandidateCaption(edge, points)?.Rect;

    double LabelRouteClearanceDeficit(JsonObject edge, IReadOnlyList<Pt> points) => LabelRouteClearanceDeficit(edge, points, CandidateLabelRect(edge, points));
    double LabelRouteClearanceDeficit(JsonObject edge, IReadOnlyList<Pt> points, Rect? candidateLabel)
    {
        const double threshold = LaneLabelGap;
        var extent = RouteBounds(points);
        if (candidateLabel is { } label)
        {
            var labelExtent = RectToBounds(label);
            extent = new(Math.Min(extent.MinX, labelExtent.MinX), Math.Max(extent.MaxX, labelExtent.MaxX),
                Math.Min(extent.MinY, labelExtent.MinY), Math.Max(extent.MaxY, labelExtent.MaxY));
        }
        var queryBox = new GridBox(extent.MinX - threshold, extent.MaxX + threshold, extent.MinY - threshold, extent.MaxY + threshold);
        // Accumulate in the order the routes were registered, which is the order the
        // previous full scan used, so the floating-point sum is identical.
        var items = obstacleGrid.Query(queryBox).Where(item => item.Kind is "route" or "label").ToList();
        Js.Sort(items, (left, right) => Js.Or(left.Sequence - right.Sequence, left.Kind == right.Kind ? 0 : left.Kind == "route" ? -1 : 1));
        double deficit = 0;
        foreach (var item in items)
        {
            if (item.Kind == "route")
            {
                if (candidateLabel is not { } rect) continue;
                var otherPoints = item.Routed!.Points;
                for (var index = 0; index < otherPoints.Count - 1; index++)
                {
                    if (Geometry.SegmentRectClearance(new(otherPoints[index], otherPoints[index + 1]), rect) is { } clearance)
                        deficit += Math.Max(0, threshold - clearance);
                }
            }
            else if (candidateLabel is not null || !HasLabel(edge))
            {
                for (var index = 0; index < points.Count - 1; index++)
                {
                    if (Geometry.SegmentRectClearance(new(points[index], points[index + 1]), item.Rect!.Value) is { } clearance)
                        deficit += Math.Max(0, threshold - clearance);
                }
            }
        }
        return deficit;
    }

    // `evidence` (readablePresetRejection only) receives placedLabelConflictEvidence (in Pins.cs) for the first conflict.
    bool RouteClearsPlacedLabels(JsonObject edge, IReadOnlyList<Pt> points, Rect? candidateLabel, JsonObject? evidence = null)
    {
        void Assign(JsonObject conflict)
        {
            if (evidence is null) return;
            foreach (var (key, value) in conflict.ToList()) { conflict.Remove(key); evidence[key] = value; }
        }
        var extent = RouteBounds(points);
        double minX = extent.MinX - 4, minY = extent.MinY - 4, maxX = extent.MaxX + 4, maxY = extent.MaxY + 4;
        if (candidateLabel is { } label)
        {
            minX = Math.Min(minX, label.X - 4);
            minY = Math.Min(minY, label.Y - 4);
            maxX = Math.Max(maxX, label.X + label.Width + 4);
            maxY = Math.Max(maxY, label.Y + label.Height + 4);
        }
        foreach (var item in obstacleGrid.Query(new GridBox(minX, maxX, minY, maxY)))
        {
            // A label may sit far from the route it annotates, so both boxes are queried.
            if (item.Kind == "label")
            {
                var rect = item.Rect!.Value;
                if (candidateLabel is { } own && Geometry.RectsOverlap(own, rect, -2))
                {
                    if (evidence is not null) Assign(PlacedLabelConflictEvidence(edge, candidateLabel, item, "label-label"));
                    return false;
                }
                // Either axis further than the minimum clearance means no segment can reach it.
                if (Math.Max(rect.X - extent.MaxX, extent.MinX - (rect.X + rect.Width)) >= 4
                    || Math.Max(rect.Y - extent.MaxY, extent.MinY - (rect.Y + rect.Height)) >= 4) continue;
                for (var index = 0; index < points.Count - 1; index++)
                {
                    if (Geometry.SegmentRectClearance(new(points[index], points[index + 1]), rect) is { } clearance && clearance + 0.0001 < 4)
                    {
                        if (evidence is not null) Assign(PlacedLabelConflictEvidence(edge, candidateLabel, item, "route-label", [.. points], index, clearance));
                        return false;
                    }
                }
            }
            else if (item.Kind == "route" && candidateLabel is { } own)
            {
                var otherBounds = item.Bounds;
                if (Math.Max(own.X - otherBounds.MaxX, otherBounds.MinX - (own.X + own.Width)) >= 4
                    || Math.Max(own.Y - otherBounds.MaxY, otherBounds.MinY - (own.Y + own.Height)) >= 4) continue;
                var otherPoints = item.Routed!.Points;
                for (var index = 0; index < otherPoints.Count - 1; index++)
                {
                    if (Geometry.SegmentRectClearance(new(otherPoints[index], otherPoints[index + 1]), own) is { } clearance && clearance + 0.0001 < 4)
                    {
                        if (evidence is not null) Assign(PlacedLabelConflictEvidence(edge, candidateLabel, item, "label-route", otherPoints, index, clearance));
                        return false;
                    }
                }
            }
        }
        return true;
    }

    bool RouteClearsLegend(IReadOnlyList<Pt> points, Rect? label)
    {
        if (workflowLegendEntries.Count == 0) return true;
        foreach (var (_, rect) in WorkflowLegendRects())
        {
            for (var index = 0; index < points.Count - 1; index++)
            {
                if (Geometry.SegmentIntersectsRect(new(points[index], points[index + 1]), rect)) return false;
            }
            if (label is { } own && Geometry.RectsOverlap(own, rect)) return false;
        }
        return true;
    }

    // Scene label obstacles are a pure function of the document and the layout.
    List<SceneObstacle> SceneLabelObstacles()
    {
        if (search.SceneLabelObstacles is null)
        {
            search.SceneLabelObstacles = WorkflowSceneLabelObstacles();
            foreach (var obstacle in search.SceneLabelObstacles)
                obstacleGrid.Insert(RectToBounds(RectOf(obstacle)), new ObstacleItem { Kind = "scene", Obstacle = obstacle });
        }
        return search.SceneLabelObstacles;
    }

    bool RouteClearsSceneLabelObstacles(IReadOnlyList<Pt> points, Rect? label)
    {
        // Asking for the cached list also publishes it to the grid.
        SceneLabelObstacles();
        var extent = RouteBounds(points);
        double minX = extent.MinX, minY = extent.MinY, maxX = extent.MaxX, maxY = extent.MaxY;
        if (label is { } l)
        {
            minX = Math.Min(minX, l.X);
            minY = Math.Min(minY, l.Y);
            maxX = Math.Max(maxX, l.X + l.Width);
            maxY = Math.Max(maxY, l.Y + l.Height);
        }
        foreach (var item in obstacleGrid.Query(new GridBox(minX, maxX, minY, maxY)))
        {
            if (item.Kind != "scene") continue;
            var obstacle = RectOf(item.Obstacle!);
            for (var index = 0; index < points.Count - 1; index++)
            {
                if (Geometry.SegmentIntersectsRect(new(points[index], points[index + 1]), obstacle)) return false;
            }
            if (label is { } own && Geometry.RectsOverlap(own, obstacle)) return false;
        }
        return true;
    }

    // Composition frames are pure as well; only a frame that reaches the candidate
    // can share a border line with it.
    List<Frame> CompositionFrames() => search.CompositionFrames ??= WorkflowCompositionFrames();

    bool RouteClearsFrameBorders(IReadOnlyList<Pt> points)
    {
        var extent = RouteBounds(points);
        var nearFrames = CompositionFrames().Where(frame => BoundsOverlap(RectToBounds(RectOf(frame)), extent, 0)).ToList();
        if (nearFrames.Count == 0) return true;
        return Geometry.CollectBorderRuns([new RoutedRelation([.. points])], nearFrames).Count == 0;
    }

    // Exact border runs already fail validation. Between equally simple
    // detours, prefer a track visibly separated from the parallel outline.
    double LaneBorderDeficit(IReadOnlyList<Pt> points)
    {
        if (!layout.AutomaticSpacing || points.Count < 4) return 0;
        search.LaneBorders ??= [.. CompositionFrames().Where(frame => frame.Kind != "group").SelectMany(Geometry.FrameBorderSegments)];
        double deficit = 0;
        for (var i = 1; i < points.Count - 2; i++)
        {
            var (a, b) = (points[i], points[i + 1]);
            var axis = a.X == b.X ? 1 : 0;
            foreach (var border in search.LaneBorders)
            {
                var (start, end) = (border.Start, border.End);
                if (Ax(start, axis) == Ax(end, axis) || Math.Max(Ax(a, axis), Ax(b, axis)) <= Math.Min(Ax(start, axis), Ax(end, axis))
                    || Math.Min(Ax(a, axis), Ax(b, axis)) >= Math.Max(Ax(start, axis), Ax(end, axis))) continue;
                deficit = Math.Max(deficit, LaneLabelGap - Math.Abs(Ax(a, 1 - axis) - Ax(start, 1 - axis)));
            }
        }
        return deficit;
    }

    bool RouteFitsCanvasOrigin(IReadOnlyList<Pt> points, Rect? label)
    {
        var inset = ParallelTracks ? HardRouteRhythm.Endpoint : 0;
        return points.All(point => point.X >= inset && point.Y >= inset)
            && (label is not { } own || (own.X >= 0 && own.Y >= 0 && own.X + own.Width >= 0 && own.Y + own.Height >= 0));
    }

    static bool RouteDoublesBack(IReadOnlyList<Pt> points)
    {
        for (var i = 1; i + 1 < points.Count; i++)
        {
            var (before, at, after) = (points[i - 1], points[i], points[i + 1]);
            if ((at.X - before.X) * (after.X - at.X) < 0 || (at.Y - before.Y) * (after.Y - at.Y) < 0) return true;
        }
        return false;
    }

    // One ordered contract for acceptance and the first rejection. Cheap and
    // selective checks run before expensive clearance work. Direct calls need no
    // dispatch table, callbacks or context objects, and never collect evidence.
    string? ReadableCandidateRejection(JsonObject edge, IReadOnlyList<Pt> points, Box from, Box to, string fromSide, string toSide)
    {
        if (points.Count < 2) return "route endpoints";
        if (!OrthogonalRoute(points)) return "orthogonal non-zero segments";
        // When two stubs align, an intermediate track can double back over
        // the same shaft. It has no visible bend and leaves a dangling line.
        if ((layout.AutomaticSpacing || ParallelTracks) && RouteDoublesBack(points)) return "route doubles back";
        if (!RouteMeetsHardRhythm(points)) return "readable segment rhythm";
        if (!Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)) return "perpendicular endpoint-side direction";
        if (!RouteClearsEndpointNodes(points, from, to)) return "node clearance";
        // labelAt exempts the node-clearance and canvas-origin label checks.
        var label = CandidateLabelRect(edge, points);
        if (!edge["labelAt"].Truthy() && !RouteLabelClearsNodes(label)) return "edge-label node clearance";
        if (!RouteClearsSceneLabelObstacles(points, label)) return "lane/phase/group label clearance";
        if (!RouteClearsUnrelatedNodes(edge, points)) return "node clearance";
        if (!RouteClearsPlacedLabels(edge, points, label)) return "placed edge-label clearance";
        if (!RouteFitsCanvasOrigin(points, edge["labelAt"].Truthy() ? null : label)) return "canvas origin";
        if (!RouteClearsFrameBorders(points)) return "structural-frame border clearance";
        if (!RouteClearsLegend(points, label)) return "legend clearance";
        return null;
    }

    bool ReadableCandidateIsFeasible(JsonObject edge, IReadOnlyList<Pt> points, Box from, Box to, string fromSide, string toSide) =>
        ReadableCandidateRejection(edge, points, from, to, fromSide, toSide) is null;

    (double ProperCrossingCount, double UnrelatedBendContactCount, double SharedCorridorPx, double ParallelTrackDeficit) RouteInteractionMetrics(JsonObject edge, List<Pt> points)
    {
        double properCrossingCount = 0, unrelatedBendContactCount = 0, sharedCorridorPx = 0, parallelTrackDeficit = 0;
        var extent = RouteBounds(points);
        var yMargin = ParallelTracks ? TrackPitch : HardRouteRhythm.Endpoint;
        var nearbyRoutes = obstacleGrid.Query(new GridBox(extent.MinX - HardRouteRhythm.Interior, extent.MaxX + HardRouteRhythm.Interior,
            extent.MinY - yMargin, extent.MaxY + yMargin)).Where(item => item.Kind == "route").ToList();
        Js.Sort(nearbyRoutes, (left, right) => left.Sequence - right.Sequence);
        foreach (var item in nearbyRoutes)
        {
            var otherEdge = item.Edge!;
            var routed = item.Routed!;
            var sharedEndpoint = SharesEndpoint(edge, otherEdge);
            if (sharedEndpoint && !V2) continue;
            if (!sharedEndpoint && IsReadableAutomaticRoute(edge)) unrelatedBendContactCount += Geometry.PolylineBendContacts(points, routed.Points).Count;
            if (IsReadableAutomaticRoute(edge))
                parallelTrackDeficit += ParallelDeficit(points, routed.Points, layout.AutomaticSpacing && layout.NodeOffsets is null, ParallelTracks);
            // `reduce` from 0, then one addition: the sum of a list is not the running total.
            double shared = 0;
            foreach (var hit in Geometry.CollectAmbiguousCorridors([new RoutedRelation(points, edge), new RoutedRelation(routed.Points, otherEdge)],
                workflow.Auto ? 0 : 8, includeSharedEndpoints: (_, _) => V2, allowShortWorkflowTrunks: !workflow.Auto && V2)) shared += hit.OverlapLength;
            sharedCorridorPx += shared;
            // Semantic routes already count every positive overlap, including
            // short reversed entries. Preserve the authored-path threshold.
            if (!workflow.Auto)
            {
                var forwardEntries = Geometry.ReversedEntryOverlaps(points, routed.Points);
                var reverseEntries = Geometry.ReversedEntryOverlaps(routed.Points, points);
                foreach (var hit in forwardEntries)
                {
                    if (hit.Length + 0.0001 >= 8) continue;
                    sharedCorridorPx += hit.Length;
                }
                foreach (var hit in reverseEntries)
                {
                    if (hit.Length + 0.0001 >= 8) continue;
                    if (forwardEntries.Any(other => Geometry.SameReversedEntrySpan(hit, other))) continue;
                    sharedCorridorPx += hit.Length;
                }
            }
            for (var left = 0; left < points.Count - 1; left++)
            {
                for (var right = 0; right < routed.Points.Count - 1; right++)
                {
                    if (ProperAxisCrossing(points[left], points[left + 1], routed.Points[right], routed.Points[right + 1])) properCrossingCount += 1;
                }
            }
        }
        return (properCrossingCount, unrelatedBendContactCount, sharedCorridorPx, parallelTrackDeficit);
    }

    double AutomaticForwardReversePx(JsonObject edge, List<Pt> points)
    {
        var from = NodeOf(edge["from"]);
        var to = NodeOf(edge["to"]);
        if (from is null || to is null || edge.Str("role") is "return" or "error" || Col(to) <= Col(from)) return 0;
        double total = 0;
        for (var index = 0; index < points.Count - 1; index++) total += Math.Max(0, points[index].X - points[index + 1].X);
        return total;
    }

    // A branch can skip a stage and rejoin the main path above or below it.
    // Protect a straight approach even when it leaves the join to go back
    // up to the intervening card.
    Box? BypassedStage(JsonObject edge, Box from, Box to)
    {
        if (Col(from) >= Col(to) || from.Cy == to.Cy || fixedGeometry || !UnpinnedRoute(edge)) return null;
        foreach (var link in workflow.Edges)
        {
            var rising = layout.AutomaticSpacing && from.Cy < to.Cy && StrictEquals(link["from"], edge["to"]);
            if ((!rising && !StrictEquals(link["to"], edge["to"])) || RoutedPoints(link)?.Count != 2) continue;
            var step = NodeOf(rising ? link["to"] : link["from"]);
            if (step is not null && Col(step) == Col(to) && (step.Cy - to.Cy) * (step.Cy - from.Cy) < 0) return step;
        }
        return null;
    }

    static List<Pt> FanOuterTurn(Box from, Box to, Pt start, Pt end, string side)
    {
        var x = start.X + Math.Sign(to.Cx - from.Cx) * HardRouteRhythm.Interior;
        var y = from.Y + from.Height + HardRouteRhythm.Direct;
        if (side == "top") return [new(x, start.Y), new(x, y), new(end.X, y)];
        var exit = OutwardStub(end, side);
        return [new(x, start.Y), new(x, y), new(exit.X, y), exit];
    }

    // Candidate scoring and port search use the same routed siblings.
    // Inspect them once for this edge, until another path is committed.
    bool HasStraightExit(JsonObject edge, Box from, Box to)
    {
        if (from.Cy >= to.Cy || Col(from) == Col(to) || SameLane(from, to) || fixedGeometry) return false;
        if (search.LastExit is not { } last || !ReferenceEquals(last.Edge, edge) || last.RouteCount != pathCache.Count)
        {
            var found = !edge.ContainsKey("bias") && !Geometry.HasAuthoredLabelPlacement(edge)
                && workflow.Edges.Any(other => StrictEquals(other["from"], edge["from"]) && NodeOf(other["to"])?.Cy == to.Cy && RoutedPoints(other)?.Count == 2);
            search.LastExit = last = (edge, pathCache.Count, found);
        }
        return last.Found;
    }

    static (string FromSide, string ToSide, List<Pt> Points, (Pt A, Pt B) Approach) ArrivalApproach(Box source, Box target,
        bool fan, bool stage, bool diagonal, bool flank = false, bool drop = false)
    {
        var rightward = source.Cx < target.Cx;
        var horizontal = rightward ? "right" : "left";
        var vertical = target.Cy < source.Cy ? "top" : "bottom";
        var fromSide = diagonal && !fan ? vertical : horizontal;
        var toSide = drop ? "bottom" : fan && !flank ? "top" : rightward ? "left" : "right";
        var start = Geometry.Anchor(source, fromSide);
        var end = Geometry.Anchor(target, toSide);
        if (drop)
        {
            var turn = new Pt(end.X, start.Y);
            return (fromSide, toSide, [start, turn, end], (start, turn));
        }
        if (fan)
        {
            // Leave the gap below the fork for the outer branch, including
            // the turn off the card. Its inner sibling can turn lower down.
            const double gap = HardRouteRhythm.Interior;
            start = start with { Y = start.Y + Math.Max(0, Math.Min(gap, source.Height / 2 - gap)) };
            var turns = FanOuterTurn(source, target, start, end, toSide);
            return (fromSide, toSide, [start, .. turns, end], (new(start.X, turns[1].Y), turns[2]));
        }
        if (diagonal)
        {
            var turn = new Pt(start.X, end.Y);
            return (fromSide, toSide, [start, turn, end], stage ? (turn, end) : (start, turn));
        }
        var via = CorridorViaX(start, end, fromSide, toSide, (start.X + end.X) / 2);
        return (fromSide, toSide, Geometry.JoinRoutePoints(start, via, end), (OutwardStub(end, toSide), end));
    }

    // Protect a feasible approach to a later port. An upward rail can
    // cut off a horizontal arrival. A diagonal return can wrap under a
    // neighboring fork and force its one-bend exit around the entire row.
    double LaterArrivalBlockCount(JsonObject edge, List<Pt> points)
    {
        if (!IndependentAutomaticRoute(edge) || edge.ContainsKey("labelSegment")) return 0;
        var from = NodeOf(edge["from"])!;
        var to = NodeOf(edge["to"])!;
        var probe = layoutFeedback.JoinProbe;
        // A short turn or its caption can consume the next arrival's
        // approach. Prefer the reserved tracks after checking crossings.
        if (to.Id == FinalJoin?.Id && StrictEquals(Lane(from), LastLane["id"]) && points[^1].X < InnerReturnX - 0.0001) return 1;
        // Enter between the join's straight drop and its turn back to the
        // shared output. Entering from the left seals that turn.
        if (probe?.InnerArrivals?.Get(from.Id) == to.Id && (points[^1].Y != to.Y + to.Height || points[^1].X >= to.Cx)) return 1;
        if ((layout.TopTracks.Any(track => ReferenceEquals(track, edge)) || BranchTracks?.Get(from.Id)?.To == to.Id
            || (BottomBypass?.From == from.Id && BottomBypass.To == to.Id)) && !search.ReservedApproaches.Contains(points)) return 1;
        var drops = probe?.SharedDrops;
        if (((drops?.Has(to.Id) ?? false) || (Col(from) == Col(to) && Truthy(drops?.Get(from.Id)?.Local)))
            && points.Count > 2 && !search.ReservedApproaches.Contains(points)) return 1;
        var diagonal = Col(from) != Col(to);
        var cached = search.LaterArrivals.Has(edge) ? search.LaterArrivals.Get(edge) : default;
        if (cached.Arrivals is null || cached.RouteCount != pathCache.Count)
        {
            var stage = diagonal && from.Cy > to.Cy ? BypassedStage(edge, from, to) : null;
            var fan = diagonal && HasStraightExit(edge, from, to);
            // A side track dropping past another card must leave that card a
            // way back to the source row, or the two rails get squeezed together.
            var drop = !diagonal && layout.AutomaticSpacing && from.Cy < to.Cy && Row(Lane(to)) > Row(Lane(from)) + 1;
            if (diagonal && stage is null && !fan)
            {
                if (edge.Str("role") != "return" || from.Cy == to.Cy || edge.ContainsKey("bias") || fixedGeometry) return 0;
            }
            else if (!diagonal && !drop && to.Cy >= from.Cy) return 0;
            var arrivals = new List<(Pt, Pt)>();
            var eligible = workflow.Edges.Where(incoming =>
            {
                if (ReferenceEquals(incoming, edge) || pathCache.Has(incoming) || !IndependentAutomaticRoute(incoming) || incoming.ContainsKey("labelSegment")) return false;
                if (NodeOf(incoming["from"]) is not { } source || NodeOf(incoming["to"]) is not { } target || Col(source) == Col(target)) return false;
                if (drop) return Col(source) == Col(from) && source.Cy > from.Cy && source.Cy < to.Cy && SameLane(target, from);
                if (fan) return StrictEquals(incoming["from"], edge["from"]) && target.Cy == to.Cy
                    && (target.Cx - to.Cx) * (to.Cx - from.Cx) > 0 && !incoming.ContainsKey("bias") && !Geometry.HasAuthoredLabelPlacement(incoming);
                if (stage is not null) return ReferenceEquals(target, stage) && Col(source) == Col(from) && stage.Cy < source.Cy && source.Cy < from.Cy
                    && !incoming.ContainsKey("bias");
                if (diagonal) return source.Cy == from.Cy && Col(source) != Col(from)
                    && !incoming.ContainsKey("bias") && incoming.Str("role") is not ("return" or "error")
                    && (target.Cy - source.Cy) * (to.Cy - from.Cy) < 0;
                return Col(target) == Col(from) && target.Cy > to.Cy && target.Cy < from.Cy;
            }).ToList();
            // Skip crowded scenes entirely: no order-dependent first-eight choice,
            // and at most eight prospective feasibility probes for this rail/scene.
            foreach (var incoming in eligible.Count <= 8 ? eligible : [])
            {
                var source = NodeOf(incoming["from"])!;
                var target = NodeOf(incoming["to"])!;
                var plan = ArrivalApproach(source, target, fan, stage is not null, diagonal, drop: drop);
                if (!ReadableCandidateIsFeasible(incoming, plan.Points, source, target, plan.FromSide, plan.ToSide))
                {
                    if (!fan) continue;
                    plan = ArrivalApproach(source, target, fan, stage is not null, diagonal, flank: true);
                    if (!ReadableCandidateIsFeasible(incoming, plan.Points, source, target, plan.FromSide, plan.ToSide)) continue;
                }
                var interaction = RouteInteractionMetrics(incoming, plan.Points);
                if (WorkflowModel.Truthy(interaction.ProperCrossingCount) || WorkflowModel.Truthy(interaction.UnrelatedBendContactCount)
                    || WorkflowModel.Truthy(interaction.SharedCorridorPx) || WorkflowModel.Truthy(LabelRouteClearanceDeficit(incoming, plan.Points))) continue;
                arrivals.Add(plan.Approach);
            }
            cached = (pathCache.Count, arrivals);
            search.LaterArrivals.Set(edge, cached);
        }
        return cached.Arrivals.Count(arrival => Enumerable.Range(1, Math.Max(0, points.Count - 3))
            .Any(index => ProperAxisCrossing(points[index], points[index + 1], arrival.A, arrival.B)));
    }

    Cost ReadableCandidateCost(JsonObject edge, List<Pt> points, double ordinal, string naturalFromSide, string naturalToSide)
    {
        var interaction = RouteInteractionMetrics(edge, points);
        var segmentLengths = new List<double>();
        for (var index = 0; index < points.Count - 1; index++)
            segmentLengths.Add(Math.Abs(points[index + 1].X - points[index].X) + Math.Abs(points[index + 1].Y - points[index].Y));
        double routeLength = 0;
        foreach (var length in segmentLengths) routeLength += length;
        var directLength = Math.Abs(points[^1].X - points[0].X) + Math.Abs(points[^1].Y - points[0].Y);
        double interiorPreferred28Deficit = 0;
        for (var index = 1; index < segmentLengths.Count - 1; index++) interiorPreferred28Deficit += Math.Max(0, 28 - segmentLengths[index]);
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        foreach (var (x, y) in points)
        {
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }
        var canvasGrowthPx = Math.Max(0, -minX) + Math.Max(0, maxX - minimumCanvasWidth) + Math.Max(0, -minY) + Math.Max(0, maxY - lanes.AutoHeight);
        var from = NodeOf(edge["from"])!;
        var to = NodeOf(edge["to"])!;
        var naturalStart = Geometry.Anchor(from, naturalFromSide);
        var naturalEnd = Geometry.Anchor(to, naturalToSide);
        var portDisplacementPx = Math.Abs(points[0].X - naturalStart.X) + Math.Abs(points[0].Y - naturalStart.Y)
            + Math.Abs(points[^1].X - naturalEnd.X) + Math.Abs(points[^1].Y - naturalEnd.Y);
        var legacyCoordinateDisplacement = Math.Abs(from.Cx - ColAt(LegacyColumnCenters, Col(from))) + Math.Abs(to.Cx - ColAt(LegacyColumnCenters, Col(to)));
        // A long excursion to save one bend hurts a short same-column
        // connection. At a fork, prefer staying between the two rows.
        double excessiveVerticalTravelPx = 0;
        if (IndependentAutomaticRoute(edge))
        {
            if (Col(from) == Col(to) && from.Cy != to.Cy) excessiveVerticalTravelPx = Math.Max(0, routeLength - 2 * Math.Abs(to.Cy - from.Cy));
            else if (HasStraightExit(edge, from, to))
            {
                // If both choices leave the rows, keep bend count decisive.
                var excursion = Math.Max(0, Math.Max(from.Cy - minY, maxY - to.Cy));
                excessiveVerticalTravelPx = Math.Min(HardRouteRhythm.Interior, excursion);
            }
        }
        // A shorter port stub or a saved bend must not send a drop around
        // the drawing when a clear channel exists between the two lanes.
        var main = workflow.MainPath is { } mainPath && steps.EdgeSteps.Has(edge) && steps.EdgeSteps.Get(edge) < mainPath.Count;
        var drop = workflow.Auto && layout.ColumnFrames is null && from.Cy < to.Cy
            && (edge.Str("role") == "error" || LaneAt(Row(Lane(to)))?.Str("variant") == "exception" || Row(Lane(to)) > Row(Lane(from)) + 1
                || main || (layoutFeedback.JoinProbe?.Handoffs?.Get(from.Id)?.Contains(to.Id) ?? false));
        // A shaft just inside the dashed outline reads as part of the frame.
        // Score it below feasibility constraints so valid tracks remain available
        // when no farther corridor clears overlaps or crossings.
        double exceptionOutlineDeficit = 0;
        if (workflow.Auto && layout.ColumnFrames is null)
        {
            for (var i = 1; i < points.Count - 2; i++)
                if (NearExceptionOutline(points[i], points[i + 1])) exceptionOutlineDeficit += 1;
        }
        // Even a compact return can invalidate all sublabels by expanding
        // the canvas past the readable width.
        var borderDeficit = LaneBorderDeficit(points);
        var label = CandidateLabelRect(edge, points);
        double laneEscapePx = 0, captionDeficit = 0;
        if (ParallelTracks)
        {
            var outside = Math.Max(layout.LaneX - minX, maxX - LaneRight);
            if (outside > 0)
            {
                // Prefer an interior gap, then the nearer flank of the occupied
                // columns. A shaft hugging a frame is harder to distinguish.
                var preferRight = from.Cx + to.Cx >= leftmostNodeEdge + rightmostNodeEdge;
                laneEscapePx = 1 + (preferRight != (maxX > LaneRight) ? 1 : 0) + Math.Max(0, TrackPitch - outside);
            }
        }
        if (workflow.Auto && !layoutFeedback.RelaxLaneEscape)
        {
            var climb = layout.ColumnFrames is null && from.Cy > to.Cy && (main || edge.Str("role") == "return" || to.Id == FinalJoin?.Id);
            laneEscapePx = drop || climb ? Math.Max(borderDeficit, Math.Max(layout.LaneX - minX, maxX - LaneRight))
                : Math.Max(0, maxX - WorkflowCards.SublabelCanvasLimit);
            var local = layout.InsetBottomTracks && SameLane(from, to);
            if (drop || local) laneEscapePx = Math.Max(laneEscapePx, Math.Max(lanes.LaneTop(Lane(from)) - minY, maxY - lanes.LaneTop(Lane(to)) - lanes.LaneHeight(Lane(to))));
            // Once the route fits, prefer the inward-facing caption. A short
            // label clearance must never favor an exterior route.
            if (drop && !WorkflowModel.Truthy(laneEscapePx) && label is { } box) captionDeficit = Js.MaxOf([
                0, layout.LaneX + LaneLabelGap - box.X, box.X + box.Width + LaneLabelGap - LaneRight,
                lanes.LaneTop(Lane(from)) + LaneLabelGap - box.Y,
                box.Y + box.Height + LaneLabelGap - lanes.LaneTop(Lane(to)) - lanes.LaneHeight(Lane(to))]);
        }
        return new([
            interaction.ProperCrossingCount,
            interaction.UnrelatedBendContactCount,
            interaction.SharedCorridorPx,
            LaterArrivalBlockCount(edge, points),
            exceptionOutlineDeficit,
            laneEscapePx,
            AutomaticForwardReversePx(edge, points),
            captionDeficit + LabelRouteClearanceDeficit(edge, points, label),
            interaction.ParallelTrackDeficit,
            interiorPreferred28Deficit,
            excessiveVerticalTravelPx,
            Math.Max(0, points.Count - 2),
            borderDeficit,
            Js.Round((directLength > 0 ? routeLength / directLength : 1) * 1000),
            canvasGrowthPx,
            Js.Round(portDisplacementPx * 1000),
            legacyCoordinateDisplacement,
            ordinal,
        ]);
    }

    // ---------------------------------------------------------------- candidate families
    // `{ family, via }` or `{ family, points }` before the sides are known.
    sealed record RawPath(string Family, List<Pt>? Via = null, List<Pt>? Points = null);

    RawPath? ColumnBypass(JsonObject edge, Box from, Box to, string fromSide, string toSide, Pt start, Pt end)
    {
        if (SameLane(from, to) || fromSide is not ("right" or "left") || fixedGeometry || !UnpinnedRoute(edge)) return null;
        const string family = "column-gap-corridor";
        const double gap = HardRouteRhythm.Interior;
        List<Pt> via;
        var down = from.Cy < to.Cy;
        if (fromSide == "right" && toSide == (down ? "top" : "bottom") && (!down || layout.AutomaticSpacing) && BypassedStage(edge, from, to) is not null)
        {
            // Turn beside the straight input in the first free column gutter.
            var right = to.X + to.Width;
            var nextColumn = double.PositiveInfinity;
            foreach (var node in nodes.Values)
            {
                if (Col(node) == Col(to) && (node.Cy - to.Cy) * (node.Cy - from.Cy) < 0) right = Math.Max(right, node.X + node.Width);
                if (Col(node) > Col(to)) nextColumn = Math.Min(nextColumn, node.X);
            }
            var x = Math.Min(right + gap, (right + nextColumn) / 2);
            var y = end.Y + (down ? -gap : gap);
            return new(family, Via: [new(x, start.Y), new(x, y), new(end.X, y)]);
        }
        if ((toSide == "top" || toSide == (to.Cx < from.Cx ? "right" : "left")) && fromSide == (to.Cx < from.Cx ? "left" : "right") && HasStraightExit(edge, from, to))
            return new(family, Via: FanOuterTurn(from, to, start, end, toSide));
        if (Col(from) != Col(to)) return null;
        // Rise beside the intervening step and turn below the join. Keep the
        // caption on the inside so a second drop can pass on the right.
        if (Truthy(layoutFeedback.JoinProbe?.SharedDrops?.Get(from.Id)?.Local) && fromSide == "right" && toSide == "bottom" && Row(Lane(from)) > Row(Lane(to)) + 1)
        {
            var next = LaneAt(Row(Lane(to)) + 1)!;
            var right = Math.Max(start.X, to.X + to.Width);
            foreach (var node in nodes.Values)
                if (Col(node) == Col(to) && node.Cy > to.Cy && node.Cy < from.Cy) right = Math.Max(right, node.X + node.Width);
            double x = right + gap, y = end.Y + gap + LaneLabelGap;
            List<Pt> path = [start, new(x, start.Y), new(x, y), new(end.X, y), end];
            search.ReservedApproaches.Add(path);
            if (HasLabel(edge)) search.CandidateLabels[path] = new(x - CaptionWidth(edge) / 2 - LaneLabelGap, lanes.LaneTop(next["id"]) + (layout.LaneTitleH + gap) / 2);
            return new(family, Points: path);
        }
        if (fromSide == "right" && toSide == "top" && from.Cy < to.Cy
            && workflow.Edges.Any(link => StrictEquals(link["from"], edge["to"]) && NodeOf(link["to"])?.Cy < from.Cy
                && RoutedPoints(link) is { } routed && routed[0].X >= to.X + to.Width))
        {
            // Enter from above when an upward return already leaves on the right.
            var x = Math.Max(start.X, to.X + to.Width) + gap;
            var y = end.Y - HardRouteRhythm.Direct;
            via = [new(x, start.Y), new(x, y), new(end.X, y)];
        }
        else if (Col(from) == 0 && from.Cy > to.Cy && HasLabel(edge) && fromSide == "left" && toSide == "left"
            && workflow.Edges.Any(link => StrictEquals(link["to"], edge["from"]) && !StrictEquals(link["from"], edge["to"])))
        {
            // Keep the return clear of the inputs on the other side of its source.
            var x = leftmostNodeEdge - gap;
            via = [new(x, start.Y), new(x, end.Y)];
        }
        else return null;
        // Beside the vertical leg the caption clears the lane title and
        // stays inside the canvas even on a left-margin return.
        List<Pt> points = [start, .. via, end];
        OutsideStraightLabel(edge, points, 1, 1);
        return new(family, via, points);
    }

    // Try a short side track before routing around the whole drawing. A
    // drop past busy lanes can label either end of the same clear shaft.
    void AddLaneBypasses(List<RawPath> candidates, JsonObject edge, Box from, Box to, string fromSide, string toSide, Pt start, Pt end, double bottomY)
    {
        if (!layout.AutomaticSpacing || layout.ColumnFrames is not null || SameLane(from, to)) return;
        const double interior = HardRouteRhythm.Interior;
        void Bypass(List<Pt> points, double x, double y, string family = "vertical-bypass")
        {
            if (HasLabel(edge)) search.CandidateLabels[points] = new(x, y + CenterBaseline);
            candidates.Add(new(family, Points: points));
        }
        var laneRight = LaneRight;
        var right = fromSide == "right";
        var sameSide = fromSide == toSide && (right || fromSide == "left");
        var sideX = right ? Math.Max(start.X, end.X) + interior : Math.Min(start.X, end.X) - interior;
        var inset = right ? laneRight - sideX : sideX - layout.LaneX;
        var clearance = sameSide && HasLabel(edge) ? LaneLabelGap + CaptionWidth(edge) / 2 : 0;
        // Enter a shared exit from below or climb past a final join's
        // occupied column. Both turns use the reserved last-lane footer.
        if (BottomBypass is { } bypassed && bypassed.From == from.Id && bypassed.To == to.Id && fromSide == "bottom")
        {
            var viaRight = from.Cy > to.Cy && toSide == "right";
            var last = LastLane;
            var outer = bypassed.OuterJoin is { } outerJoin ? layoutFeedback.JoinProbe!.RecoveryJoins?.Get(outerJoin)?.Count ?? 0 : 0;
            var y = LaneBottom(last["id"]) - WorkflowLaneInset(last) - outer * (layout.ReturnPitch ?? double.NaN);
            var x = viaRight ? rightmostNodeEdge + interior : end.X;
            if ((viaRight || toSide == "bottom") && x <= laneRight - interior)
            {
                // Keep the shortcut's caption by its arrow, separate from the
                // recovery captions on the enclosing tracks.
                var below = outer > 0 ? LaneAt(Row(Lane(to)) + 1) : null;
                var (labelX, labelY) = below is not null ? (x, GapYBetween(Lane(to), below["id"])) : ((start.X + x) / 2, y);
                List<Pt> points = [start, new(start.X, y), new(x, y), .. viaRight ? (Pt[])[new(x, end.Y)] : [], end];
                search.ReservedApproaches.Add(points);
                Bypass(points, labelX, labelY, "bottom-corridor");
            }
        }
        if (from.Cy >= to.Cy)
        {
            void Climb(double x, double offset, bool bothSides = true)
            {
                var below = LaneAt(Row(Lane(to)) + 1)!;
                var y = GapYBetween(Lane(to), below["id"]);
                List<Pt> points = [start, new(x, start.Y), new(x, end.Y), end];
                Bypass(points, x + offset, y);
                if (HasLabel(edge) && bothSides) Bypass([.. points], x - offset, y);
            }
            // Climb beside the column unless a shared recovery owns its
            // approaches. Label the far side first to leave room for a drop.
            if (sameSide && Col(from) == Col(to) && inset >= OuterTrackInset && !(layoutFeedback.JoinProbe?.SharedDrops?.Has(from.Id) ?? false))
                Climb(sideX, right ? clearance : -clearance);
            // Put a retry beside the outermost card, with its caption in
            // the first gutter below the target. Keep the outside fallback.
            if (edge.Str("role") == "return" && sameSide && right && rightmostNodeEdge + 2 * interior <= laneRight)
            {
                var x = rightmostNodeEdge + interior;
                Climb(x, -clearance, x + 2 * clearance <= laneRight);
            }
            // A backward handoff can turn above the first row of cards while
            // staying below the lane border.
            if (Col(from) > Col(to) && fromSide == "top" && toSide == "top" && StrictEquals(Lane(to), workflow.Lanes[0]["id"]))
                candidates.Add(new("top-corridor", Via: CorridorViaY(start, end, fromSide, toSide, to.Y - interior)));
            // Turn up just beyond the destination column. The outside track
            // can then carry a longer drop past this return.
            if (fromSide == "top" && toSide == "right" && Col(from) < Col(to) && StrictEquals(Lane(from), LastLane["id"]) && end.X + 2 * interior <= laneRight)
                candidates.Add(new("vertical-bypass", Via: CorridorViaX(start, end, fromSide, toSide, end.X + interior)));
            return;
        }
        var next = LaneAt(Row(Lane(from)) + 1)!;
        var targetRow = Row(Lane(to));
        var previous = LaneAt(targetRow - 1)!;
        var adjacent = StrictEquals(next["id"], Lane(to));
        double RightEdge(bool includeSourceRow)
        {
            var edgeX = double.NegativeInfinity;
            foreach (var node in nodes.Values)
                if (node.Cy < to.Cy && (node.Cy > from.Cy || (includeSourceRow && SameLane(node, from)))) edgeX = Math.Max(edgeX, node.X + node.Width);
            return edgeX;
        }
        // Keep exits on the approach side of a fork clear of its returns.
        // The farther exit passes beside the nearer one in the first gutter.
        var longExit = !adjacent && LaneAt(targetRow)!.Str("variant") == "exception";
        var leftDrop = longExit && Col(from) > Col(to);
        if (leftDrop && fromSide == "left" && toSide == "right")
        {
            var x = end.X + interior;
            Bypass([start, new(x, start.Y), new(x, end.Y), end], x, GapYBetween(Lane(from), next["id"]));
        }
        // A condition wider than the gap between facing ports can still
        // sit on the shaft, without an extra turn to carry its caption.
        var span = end.X - start.X;
        if (longExit && right && toSide == "left" && HasLabel(edge) && span >= 2 * interior && span < CaptionWidth(edge))
        {
            var x = (start.X + end.X) / 2;
            Bypass([start, new(x, start.Y), new(x, end.Y), end], x, GapYBetween(Lane(from), next["id"]));
        }
        // A handoff spanning busy lanes can turn through both gaps without
        // going past the frame. Only the intervening rows constrain its shaft.
        if (Col(from) != Col(to) && fromSide == "bottom" && toSide == "top" && !adjacent)
        {
            var first = GapYBetween(Lane(from), next["id"]);
            var last = GapYBetween(previous["id"], Lane(to));
            if (leftDrop) Bypass([start, new(start.X, first), new(end.X, first), end], (start.X + end.X) / 2, first);
            var x = RightEdge(false) + interior;
            if (x > start.X && x <= laneRight - interior)
                Bypass([start, new(start.X, first), new(x, first), new(x, last), new(end.X, last), end], (start.X + x) / 2, first);
        }
        if (fromSide == "top")
        {
            // A straight return may divide the inter-lane gap. Try the free
            // space above the source row before going over the lane itself.
            candidates.Add(new("top-corridor", Via: CorridorViaY(start, end, fromSide, toSide, from.Y - interior)));
            if (toSide == "top" && !adjacent && Col(from) < Col(to) && IndependentAutomaticRoute(edge))
            {
                // A compact final column can overlap the return shaft above.
                // Land off center to leave one clear track for the inner return.
                var x = RightEdge(true) + 2 * interior;
                if (x > to.Cx && x <= to.X + to.Width - interior && AutomaticPortClearance(edge, to, toSide)(new(x, to.Y)))
                {
                    var y = from.Y - interior;
                    Bypass([start, new(start.X, y), new(x, y), new(x, to.Y)], (start.X + x) / 2, y, "top-corridor");
                }
            }
        }
        if (sameSide)
        {
            var x = sideX;
            var offset = right ? -clearance : clearance;
            var outer = right ? OutsideRight : layout.LaneX - OuterTrackInset;
            var first = GapYBetween(Lane(from), next["id"]);
            List<double> tracks = inset < OuterTrackInset ? [outer] : [x, outer];
            // An intervening row can extend beyond both endpoints. Try
            // the shaft beside that row before going outside the frame.
            if (right && !adjacent)
            {
                var inner = RightEdge(false) + interior;
                if (inner > x && inner <= laneRight - interior) tracks.Add(inner);
            }
            foreach (var track in tracks)
            {
                List<Pt> points = [start, new(track, start.Y), new(track, end.Y), end];
                // If two captions only just fit in the first gutter, try the
                // free side of the bypass before moving to a different gutter.
                if (HasLabel(edge) && workflow.Edges.Any(other =>
                {
                    if (!StrictEquals(other["from"], from.Source["id"]) || !HasLabel(other) || NodeOf(other["to"]) is not { } sibling
                        || !StrictEquals(Lane(sibling), next["id"])) return false;
                    if (RoutedPoints(other) is not { Count: 2 } straight || straight[0].X != straight[1].X) return false;
                    var space = Math.Abs(track + offset - straight[0].X) - (CaptionWidth(edge) + CaptionWidth(other)) / 2;
                    return space >= 0 && space < InlineLabelInset;
                })) Bypass([.. points], track - offset, first);
                Bypass(points, track + offset, first);
                if (HasLabel(edge) && !adjacent)
                {
                    var last = GapYBetween(previous["id"], Lane(to));
                    Bypass([.. points], track + offset, last);
                    Bypass([.. points], track - offset, last);
                }
            }
        }
        // Separate a return entering the last lane from the shorter bypass.
        if (fromSide is "top" or "right" && toSide == "bottom" && StrictEquals(Lane(to), LastLane["id"]))
        {
            var x = OutsideRight + interior;
            var y = bottomY + EdgeLabelHeight;
            var top = start.Y - interior;
            Pt[] leave = fromSide == "top" ? [new(start.X, top), new(x, top)] : [new(x, start.Y)];
            candidates.Add(new("outside-right", Via: [.. leave, new(x, y), new(end.X, y)]));
        }
    }

    // Rising returns must nest in source order. Leave the inner shaft
    // and lower port free even when the farther source routes first.
    RawPath? NestedBottomReturn(JsonObject edge, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, double bottomY)
    {
        const double pitch = HardRouteRhythm.Interior;
        if (layoutFeedback.BottomBypassProbe is not { } probe || !layout.AutomaticSpacing || layout.ColumnFrames is not null
            || toSide is not ("right" or "bottom")
            || !StrictEquals(Lane(from), LastLane["id"]) || SameLane(from, to) || from.Cx >= to.Cx || to.Height < 3 * pitch) return null;
        var returns = workflow.Edges.Where(other => StrictEquals(other["to"], to.Source["id"])
            && NodeOf(other["from"]) is { } source && SameLane(source, from) && source.Cx < to.Cx).ToList();
        var sources = returns.Select(other => NodeOf(other["from"])!.Cx).ToList();
        var enclosing = BottomBypass?.OuterJoin == to.Id;
        if ((!enclosing && sources.Count < 2) || sources.Distinct().Count() != sources.Count) return null;
        var height = Js.MaxOf(returns.Where(HasLabel).Select(e => CaptionBox(e, new(0, 0)).Rect.Height), EdgeLabelHeight);
        RawPath LabeledRun(List<Pt> points, double x, double y)
        {
            if (HasLabel(edge)) search.CandidateLabels[points] = new(x, y + CenterBaseline);
            probe.Used = true;
            return new("bottom-corridor", Points: points);
        }
        // A short side cannot take three arrows. Reserve consecutive slots
        // on the bottom face and let the nearest source turn straight up.
        var inside = layoutFeedback.JoinProbe?.RecoveryJoins?.Has(to.Id) ?? false;
        if (sources.Count > 2 || inside)
        {
            if (toSide != "bottom" || to.Width < (sources.Count + 1) * pitch) return null;
            var rank = sources.Count(x => x > from.Cx);
            // Level zero runs beside the cards. A shortcut on level one
            // moves even the nearest return to level two, in the same port order.
            var level = enclosing ? rank + 2 : rank;
            if (fromSide != (level > 0 ? "bottom" : "right")) return null;
            var first = level > 0 ? new Pt(from.X + from.Width - TrackPitch, start.Y) : start;
            var spacing = inside ? RecoveryPortSpacing(to.Width, sources.Count, layoutFeedback.Compact) : pitch;
            var left = Math.Max(to.X + spacing, to.Id == FinalJoin?.Id ? InnerReturnX : 0);
            if (left + sources.Count * spacing > to.X + to.Width + 0.0001) return null;
            var last = new Pt(left + rank * spacing, end.Y);
            if (!AutomaticPortClearance(edge, from, fromSide)(first) || !AutomaticPortClearance(edge, to, toSide)(last)) return null;
            if (level == 0) return new("horizontal-then-vertical", Points: [first, new(last.X, first.Y), last]);
            var runY = inside ? from.Y + from.Height + level * (layout.ReturnPitch ?? double.NaN)
                : bottomY + height / 2 + (rank - 1) * (height + LaneLabelGap);
            return LabeledRun([first, new(first.X, runY), new(last.X, runY), last], (first.X + last.X) / 2, runY);
        }
        var outer = from.Cx == Js.MinOf(sources);
        // A horizontal continuation occupies the middle of the right face.
        // Turn the nearer return into the bottom, leaving the lower side
        // port for the farther track without crossing the continuation.
        var occupied = workflow.Edges.Any(other => StrictEquals(other["from"], to.Source["id"]) && RoutedPoints(other) is { } routed && routed[0].X == to.X + to.Width);
        var bottom = occupied && !outer;
        if (toSide != (bottom ? "bottom" : "right")) return null;
        var port = bottom ? new Pt(to.Cx + to.Width / 4, end.Y) : new Pt(end.X, to.Cy + (occupied ? pitch : (outer ? -pitch : pitch) / 2));
        if (!AutomaticPortClearance(edge, to, toSide)(port)) return null;
        var leave = CorridorStub(start, fromSide);
        var right = Js.MaxOf(nodes.Values.Where(node => Col(node) == Col(to) && node.Cy >= to.Cy).Select(node => node.X + node.Width));
        var shaft = (right + 2 * pitch >= LaneRight ? OutsideRight : right + pitch) + (outer ? pitch : 0);
        var y = bottomY + height / 2 + (outer ? Math.Max(2 * TrackPitch, height + LaneLabelGap) : 0);
        var turn = port.Y + 2 * pitch;
        Pt[] finish = bottom ? [new(shaft, turn), new(port.X, turn)] : [new(shaft, port.Y)];
        return LabeledRun(Geometry.JoinRoutePoints(start, [leave, new(leave.X, y), new(shaft, y), .. finish], port), (leave.X + shaft) / 2, y);
    }

    // Pass just the intervening card. Use a quarter of the crowded face
    // to keep its center port free for a straight handoff.
    RawPath? BranchApproach(JsonObject edge, Box from, Box to, string fromSide, string toSide)
    {
        if (BranchTracks?.Get(from.Id) is not { } track || track.To != to.Id || fromSide != toSide || fromSide != (Truthy(track.Above) ? "top" : "bottom")) return null;
        var above = Truthy(track.Above);
        var card = nodes.Get((track.Above ?? track.Below)!)!;
        var start = Geometry.Anchor(from, fromSide);
        var end = Geometry.Anchor(to, toSide);
        if (above) start = start with { X = start.X + from.Width / 4 };
        if (!SameLane(from, card)) end = end with { X = end.X - to.Width / 4 };
        var y = above ? (lanes.LaneTop(Lane(card)) + card.Y) / 2 : GapYBetween(Lane(card), LaneAt(Row(Lane(card)) + 1)!["id"]);
        if (!AutomaticPortClearance(edge, from, fromSide)(start) || !AutomaticPortClearance(edge, to, toSide)(end)) return null;
        List<Pt> points = [start, new(start.X, y), new(end.X, y), end];
        search.ReservedApproaches.Add(points);
        if (HasLabel(edge)) search.CandidateLabels[points] = new((start.X + end.X) / 2, y + CenterBaseline);
        return new("lane-gap-corridor", Points: points);
    }

    // The farthest drop needs the lowest port. The aligned step can
    // share the top with a straight return leaving from its center.
    RawPath? RecoveryApproach(JsonObject edge, Box from, Box to, string fromSide, string toSide)
    {
        if (layoutFeedback.JoinProbe?.SharedDrops?.Get(to.Id) is not { } fan) return null;
        var rank = fan.Sources.ToList().IndexOf(from.Id);
        if (rank < 0) return null;
        var count = fan.Sources.Count - 1;
        const double pitch = HardRouteRhythm.Interior;
        List<Pt> points;
        Pt caption = default;
        if (rank < count)
        {
            if (toSide != "left" || from.Cx >= to.Cx) return null;
            var outer = rank < count - 1;
            var start = Geometry.Anchor(from, fromSide);
            // The shortcut through the lower row owns the middle port.
            if (fromSide == "bottom" && Truthy(BranchTracks?.Get(from.Id)?.Below)) start = start with { X = start.X - from.Width / 4 };
            var step = Math.Max(pitch, (to.Height - 2 * pitch) / Math.Max(1, count - 1));
            var y = to.Cy + ((count - 1) / 2.0 - rank) * step;
            var x = start.X;
            if (fromSide == "bottom") points = [start, new(x, y), new(to.X, y)];
            else if (fromSide == (outer ? "right" : "left"))
            {
                // An alternative can already be using the direct downward port.
                start = start with { Y = start.Y + pitch };
                x += outer ? pitch : -pitch;
                points = [start, new(x, start.Y), new(x, y), new(to.X, y)];
            }
            else return null;
            caption = new(x + (to.X - x) * (rank + 1) / (count + 1), y + CenterBaseline);
        }
        else
        {
            double row = Row(Lane(from)), endRow = Row(Lane(to));
            if (fromSide != "bottom" || toSide != "top" || endRow <= row + 1) return null;
            // Turn in the gaps above and below the intervening main-path card.
            var start = new Pt(from.X + pitch + LaneLabelGap, from.Y + from.Height);
            var end = new Pt(to.X + pitch + LaneLabelGap, to.Y);
            var x = from.X - pitch;
            var first = GapYBetween(Lane(from), LaneAt(row + 1)!["id"]);
            var last = GapYBetween(LaneAt(endRow - 1)!["id"], Lane(to));
            points = [start, new(start.X, first), new(x, first), new(x, last), new(end.X, last), end];
            if (HasLabel(edge)) caption = new(x - CaptionWidth(edge) / 2 - LaneLabelGap, last + CenterBaseline);
        }
        if (!AutomaticPortClearance(edge, from, fromSide)(points[0]) || !AutomaticPortClearance(edge, to, toSide)(points[^1])) return null;
        search.ReservedApproaches.Add(points);
        if (HasLabel(edge)) search.CandidateLabels[points] = caption;
        return new("column-gap-corridor", Points: points);
    }

    // Moving only the shaft leaves both horizontal arms on the old track.
    // Move the turns with it, allowing extra clearance for a heading or label.
    void AddParallelTracks(List<RawPath> plans, JsonObject edge, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, double topY, double bottomY)
    {
        const double interior = HardRouteRhythm.Interior, endpoint = HardRouteRhythm.Endpoint;
        var verticalStart = fromSide is "top" or "bottom";
        var verticalEnd = toSide is "top" or "bottom";
        var shared = verticalEnd && to.Width >= 4 * interior
            && workflow.Edges.Any(other => !ReferenceEquals(other, edge) && StrictEquals(other["to"], edge["to"]) && !pathCache.Has(other));
        for (var rank = 0; rank < layoutFeedback.ParallelTracks; rank++)
        {
            var offset = rank * interior;
            if (rank > 0)
            {
                foreach (var y in (double[])[topY - offset, bottomY + offset])
                    if (y >= endpoint) plans.Add(new("parallel-row", Via: CorridorViaY(start, end, fromSide, toSide, y)));
            }
            if (SameLane(from, to)) continue;
            var stub = interior + offset;
            foreach (var x in (double[])[layout.LaneX - stub, OutsideRight + offset])
            {
                if (x < endpoint) continue;
                // A wrap arriving from the left or right takes the near slot first,
                // leaving the centre clear for the next, enclosing turn.
                var target = end;
                if (shared)
                {
                    var slot = new Pt(to.Cx + Math.Sign(x - to.Cx) * interior, end.Y);
                    if (AutomaticPortClearance(edge, to, toSide)(slot)) target = slot;
                }
                foreach (var distance in (double[])[stub, stub + interior, stub + 2 * interior])
                {
                    var via = CorridorViaX(start, target, fromSide, toSide, x, distance);
                    if (!verticalStart) via.RemoveAt(0);
                    if (!verticalEnd) via.RemoveAt(via.Count - 1);
                    plans.Add(new("parallel-column", Points: Geometry.JoinRoutePoints(start, via, target)));
                    if (!verticalStart && !verticalEnd) break;
                }
            }
        }
    }

    CandidateSet ReadableAutomaticCandidateSet(JsonObject edge, Box from, Box to, Pt start, Pt end, string fromSide, string toSide,
        double ordinalOffset = 0, string? naturalFromSide = null, string? naturalToSide = null)
    {
        naturalFromSide ??= fromSide;
        naturalToSide ??= toSide;
        const double endpoint = HardRouteRhythm.Endpoint, interior = HardRouteRhythm.Interior;
        var midX = (start.X + end.X) / 2;
        var sameLane = SameLane(from, to);
        var laneGapY = sameLane ? lanes.LaneTop(Lane(from)) - interior : GapYBetween(Lane(from), Lane(to), edge.Num("bias") ?? 0.5);
        var topY = Math.Max(endpoint, Math.Min(lanes.LaneTop(Lane(from)), lanes.LaneTop(Lane(to))) - interior);
        var bottomY = Math.Max(LaneBottom(Lane(from)), LaneBottom(Lane(to))) + interior;
        var outsideLeft = layout.LaneX - (ParallelTracks ? interior : 20);
        var outsideRight = OutsideRight;
        List<Pt> ViaX(double x, double stub = interior) => CorridorViaX(start, end, fromSide, toSide, x, stub);
        List<Pt> ViaY(double y) => CorridorViaY(start, end, fromSide, toSide, y);
        List<RawPath> raw =
        [
            new("facing-straight", Via: []),
            new("horizontal-then-vertical", Via: [new(end.X, start.Y)]),
            new("vertical-then-horizontal", Via: [new(start.X, end.Y)]),
            new("lane-gap-corridor", Via: ViaY(laneGapY)),
            new("column-gap-corridor", Via: ViaX(midX)),
            new("outside-left", Via: ViaX(outsideLeft)),
            new("outside-right", Via: ViaX(outsideRight)),
            new("top-corridor", Via: ViaY(topY)),
            NestedBottomReturn(edge, from, to, start, end, fromSide, toSide, bottomY) ?? new("bottom-corridor", Via: ViaY(bottomY)),
        ];
        var parallel = ParallelTracks && UnpinnedRoute(edge);
        if (parallel) AddParallelTracks(raw, edge, from, to, start, end, fromSide, toSide, topY, bottomY);
        if (layout.Craft && Col(from) == Col(to) && !sameLane && IndependentAutomaticRoute(edge))
        {
            var span = Math.Abs(Row(Lane(from)) - Row(Lane(to)));
            if (edge.Str("role") == "return" || (edge.Str("role") != "error" && span <= 3))
            {
                var colLeft = Math.Min(from.X, to.X);
                var colRight = Math.Max(from.X + from.Width, to.X + to.Width);
                foreach (var offset in (double[])[interior, 2 * interior])
                {
                    raw.Add(new("column-gap-corridor", Via: ViaX(colLeft - offset)));
                    raw.Add(new("column-gap-corridor", Via: ViaX(colRight + offset)));
                }
            }
        }
        if (layoutFeedback.JoinProbe?.Returns?.Get(from.Id) is { } entryId && nodes.Get(entryId) is { } entry && sameLane && fromSide == "top" && toSide == "top")
            raw.Add(new("top-corridor", Via: ViaY(entry.Y - interior)));
        AddLaneBypasses(raw, edge, from, to, fromSide, toSide, start, end, bottomY);
        if (layout.StackExits.Count > 0 && !sameLane)
        {
            // Keep the original outside-right first for the canvas expansion fallback.
            var firstX = rightmostNodeEdge + interior;
            var trackCount = Math.Min(layout.StackExits.Count, MaxStackWrapTracks);
            for (var rank = 0; rank < trackCount; rank++)
            {
                var x = firstX + rank * endpoint;
                if (x >= outsideRight) break;
                // Match the bottom clearance to the wrap so adjacent turns stay separate.
                raw.Add(new("outside-right", Via: ViaX(x, layoutFeedback.NestStackExits && toSide == "bottom" ? x - rightmostNodeEdge : interior)));
            }
            // Turn clear of the widest stage before entering the biased lane gap.
            if (fromSide == "left" && toSide is "top" or "bottom")
            {
                var x = leftmostNodeEdge - interior;
                foreach (var offset in (double[])[0, -TrackPitch, TrackPitch])
                {
                    var y = laneGapY + offset;
                    raw.Add(new("lane-gap-corridor", Via: [new(x, start.Y), new(x, y), new(end.X, y)]));
                }
            }
        }
        // A full 16px stub may put a cross-lane arrival through a lane title.
        // Try the existing hard minimum too; the same feasibility and route
        // interaction checks decide whether this opens a clear outer corridor.
        if (layoutFeedback.ReverseSourcePorts.Truthy())
        {
            raw.Add(new("outside-left-short-stubs", Via: ViaX(outsideLeft, endpoint)));
            raw.Add(new("outside-right-short-stubs", Via: ViaX(outsideRight, endpoint)));
        }
        // Offset tracks let several routes through one gap run side by side.
        // Both ordinary gap centers already have candidates.
        foreach (var offset in (double[])[-TrackPitch, TrackPitch, -2 * TrackPitch, 2 * TrackPitch])
        {
            raw.Add(new("lane-gap-corridor", Via: ViaY(laneGapY + offset)));
            raw.Add(new("column-gap-corridor", Via: ViaX(midX + offset)));
        }
        // Only facing vertical ports can turn into the gap without a side detour.
        var facingRows = from.Cy < to.Cy ? fromSide == "bottom" && toSide == "top" : fromSide == "top" && toSide == "bottom";
        if (sameLane && facingRows && IndependentAutomaticRoute(edge))
        {
            var (upper, lower) = from.Cy < to.Cy ? (from, to) : (to, from);
            var y = (upper.Y + upper.Height + lower.Y) / 2;
            if (!nodes.Values.Any(node => SameLane(node, from) && node.Y < y + interior && node.Y + node.Height > y - interior))
                raw.Add(new("interior-row-corridor", Via: ViaY(y)));
        }
        if (ColumnBypass(edge, from, to, fromSide, toSide, start, end) is { } bypass) raw.Add(bypass);
        if (RecoveryApproach(edge, from, to, fromSide, toSide) is { } recovery) raw.Add(recovery);
        if (BranchApproach(edge, from, to, fromSide, toSide) is { } branch) raw.Add(branch);
        var rising = layoutFeedback.JoinProbe?.Rising;
        bool Track(int index) => layout.TopTracks.Count > index && ReferenceEquals(edge, layout.TopTracks[index]);
        var entering = (Track(0) && sameLane) || (rising is not null && rising.Entry == from.Id && rising.From == to.Id);
        var enclosing = Track(1) || (rising is not null && rising.From == from.Id && rising.To == to.Id);
        // A retry within the skipped lane must clear the whole entry row
        // and approach from the left, leaving the top port for the descent.
        var aroundEntry = enclosing && sameLane;
        if ((entering || enclosing) && fromSide == "top" && toSide == (aroundEntry ? "left" : "top"))
        {
            var first = Js.MinOf(nodes.Values.Select(node => node.Y));
            var y = aroundEntry ? first - interior : (layout.LaneY + first + (entering ? 1 : -1) * (layout.TopPitch ?? double.NaN)) / 2;
            var x = aroundEntry ? layout.LaneX + OuterTrackInset : end.X;
            List<Pt> points = [start, new(start.X, y), new(x, y), .. aroundEntry ? (Pt[])[new(x, end.Y)] : [], end];
            if (rising is null) search.ReservedApproaches.Add(points);
            if (HasLabel(edge)) search.CandidateLabels[points] = new((start.X + x) / 2, y + CenterBaseline);
            raw.Add(new("top-corridor", Points: points));
        }
        // Diagnostics also inspect the geometry of rejected candidates.
        var rawCandidates = raw.Select(candidate =>
        {
            var points = candidate.Points ?? Geometry.JoinRoutePoints(start, candidate.Via!, end);
            // Test a skip on its reserved track before a caption in the next
            // gutter can rule out both bottom ports.
            if (candidate.Family == "bottom-corridor" && sameLane && fromSide == "bottom" && toSide == "bottom" && Math.Abs(Col(from) - Col(to)) >= 2)
                points = CenteredArch(edge, from, to, points, fromSide, toSide) ?? points;
            return new Plan { Family = candidate.Family, Via = candidate.Via, Points = points, FromSide = fromSide, ToSide = toSide };
        }).ToList();
        // Keep the mask on its own run instead of taking the neighbouring track.
        bool Fits(List<Pt> points)
        {
            if (parallel && HasLabel(edge) && points.Count >= 4)
            {
                var width = CaptionWidth(edge);
                for (var i = 1; i < points.Count - 2; i++)
                {
                    var (a, b) = (points[i], points[i + 1]);
                    if (a.Y != b.Y || Math.Abs(b.X - a.X) < width + interior) continue;
                    search.CandidateLabels[points] = new((a.X + b.X) / 2, a.Y + CenterBaseline);
                    if (ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide)) return true;
                    search.CandidateLabels.Remove(points);
                }
            }
            return ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide);
        }
        // `.filter(fits).map(cost)`: every feasibility check runs before the first cost.
        var feasible = new List<(int Ordinal, Plan Raw)>();
        for (var ordinal = 0; ordinal < rawCandidates.Count; ordinal++)
        {
            if (Fits(rawCandidates[ordinal].Points)) feasible.Add((ordinal, rawCandidates[ordinal]));
        }
        var candidates = feasible.Select(entry => entry.Raw.With(entry.Raw.Points,
            ReadableCandidateCost(edge, entry.Raw.Points, ordinalOffset + entry.Ordinal, naturalFromSide, naturalToSide))).ToList();
        Js.Sort(candidates, (left, right) => CompareCost(left.Cost, right.Cost));
        return new(rawCandidates, candidates, outsideRight);
    }

    // ---------------------------------------------------------------- caption positions
    // A detour around a card has short horizontal arms. If the usual caption
    // hits a card or another label, try beside the vertical run, then in the
    // gap just beyond the source. Always recheck the whole labeled path.
    bool VerticalBypassIsFeasible(JsonObject edge, List<Pt> points, Box from, Box to, string fromSide, string toSide)
    {
        bool Fits() => ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide);
        if (Fits()) return true;
        if (!HasLabel(edge) || points.Count is not (4 or 6)) return false;
        var middle = points.Count / 2;
        var ((x, y1), (x2, y2)) = (points[middle - 1], points[middle]);
        if (x != x2 || (x > from.X && x < from.X + from.Width)) return false;
        var half = CraftCaptionWidth(edge) / 2;
        var side = Math.Sign(x - from.Cx);
        var offset = side * (half + 8);
        var gap = y2 > y1 ? from.Y + from.Height + HardRouteRhythm.Interior : from.Y - HardRouteRhythm.Interior;
        var baseline = EdgeLabelUp - EdgeLabelH / 2;
        foreach (var (lx, cy) in ((double, double)[])[(x + offset, (y1 + y2) / 2), (x - offset, gap)])
        {
            // Leave the source's centre port open for a later direct continuation.
            if ((lx - from.Cx) * side < half + 4) continue;
            if (cy - EdgeLabelH / 2 < Math.Min(y1, y2) + 6 || cy + EdgeLabelH / 2 > Math.Max(y1, y2) - 6
                || lx - half < 8 || lx + half > LaneRight - 8) continue;
            search.CandidateLabels[points] = new(lx, cy + baseline);
            if (Fits()) return true;
        }
        search.CandidateLabels.Remove(points);
        return false;
    }

    // Place captions beside a segment. Key them by candidate points so a
    // rejected plan cannot move a label on any subsequently chosen path.
    void OutsideStraightLabel(JsonObject edge, List<Pt> points, double offset, int segment = 0)
    {
        if (!HasLabel(edge)) return;
        var ((x1, y1), (x2, y2)) = (points[segment], points[segment + 1]);
        if (y1 == y2)
        {
            const double gap = 6;
            search.CandidateLabels[points] = new((x1 + x2) / 2, offset > 0 ? y1 + EdgeLabelUp + gap : y1 - (EdgeLabelH - EdgeLabelUp) - gap);
        }
        else search.CandidateLabels[points] = new(x1 + Math.Sign(offset) * (CraftCaptionWidth(edge) / 2 + 8), (y1 + y2) / 2);
    }

    bool ClearAlternative(JsonObject edge, List<Pt> points, Box from, Box to, string fromSide, string toSide, double captionGap)
    {
        if (CandidateLabelRect(edge, points) is { } rect && nodes.Values.Any(node => Geometry.RectsOverlap(node, rect, captionGap))) return false;
        if (!ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide) || WorkflowModel.Truthy(LabelRouteClearanceDeficit(edge, points))) return false;
        var interaction = RouteInteractionMetrics(edge, points);
        return !WorkflowModel.Truthy(interaction.ProperCrossingCount) && !WorkflowModel.Truthy(interaction.UnrelatedBendContactCount)
            && !WorkflowModel.Truthy(interaction.SharedCorridorPx) && !WorkflowModel.Truthy(interaction.ParallelTrackDeficit);
    }

    // Center a crowded caption on the arch between the lane border
    // and the row of cards, including a reserved track below the row.
    List<Pt>? CenteredArch(JsonObject edge, Box from, Box to, List<Pt> points, string fromSide, string toSide)
    {
        if (!layout.AutomaticSpacing || layout.ColumnFrames is not null || !HasLabel(edge) || points.Count != 4
            || !SameLane(from, to) || fromSide != toSide || fromSide is not ("top" or "bottom") || !UnpinnedRoute(edge)) return null;
        var (start, end) = (points[0], points[3]);
        var top = lanes.LaneTop(Lane(from));
        var border = fromSide == "top" ? top : top + lanes.LaneHeight(Lane(from));
        var y = (border + start.Y) / 2;
        var label = CandidateLabelRect(edge, points)!.Value;
        if (fromSide == "top" && (label.Y < top || label.Y >= top + InlineLabelInset)) return null;
        if (start.Y != end.Y || Math.Abs(y - border) < label.Height / 2 + InlineLabelInset
            || Math.Abs(end.X - start.X) < label.Width + 2 * HardRouteRhythm.Interior) return null;
        List<Pt> arch = [start, new(start.X, y), new(end.X, y), end];
        search.CandidateLabels[arch] = new((start.X + end.X) / 2, y + CenterBaseline);
        return ClearAlternative(edge, arch, from, to, fromSide, toSide, InlineLabelInset) ? arch : null;
    }

    // Keep both ports and try each existing horizontal track. Prefer the
    // caption on the open side of the track, away from the nearer card.
    List<Pt>? SingleLaneChange(JsonObject edge, List<Pt> route, Sides sides)
    {
        var (start, first, last, end) = (route[0], route[1], route[4], route[5]);
        var from = NodeOf(edge["from"])!;
        var to = NodeOf(edge["to"])!;
        var x = (start.X + end.X) / 2;
        if (HasLabel(edge) && CraftCaptionWidth(edge) + 8 > Math.Abs(end.X - start.X)) return null;
        foreach (var y in (double[])[first.Y, last.Y])
        {
            List<Pt> points = [start, new(start.X, y), new(end.X, y), end];
            var above = y - EdgeLabelH + EdgeLabelUp - 8;
            var below = y + EdgeLabelUp + 8;
            double[] positions = !HasLabel(edge) ? [0] : y < (start.Y + end.Y) / 2 ? [below, above] : [above, below];
            foreach (var baseline in positions)
            {
                if (HasLabel(edge)) search.CandidateLabels[points] = new(x, baseline);
                if (ClearAlternative(edge, points, from, to, sides.FromSide, sides.ToSide, 4)) return points;
            }
        }
        return null;
    }

    Pt DirectLabelPoint(JsonObject edge, IReadOnlyList<Pt> points)
    {
        var preferred = Geometry.LabelPoint(edge, points);
        var level = points[0].Y == points[1].Y;
        if (layout.Craft && !edge["labelAt"].Truthy() && level)
        {
            var dir = Math.Sign(points[1].X - points[0].X);
            var arrowShift = dir * Math.Max(0, Math.Ceiling((9 * WorkflowEdgeStrokeWidth(edge) - 10) / 2));
            preferred = new((points[0].X + points[1].X) / 2 - arrowShift + Js.Or(edge.Num("labelDx"), 0),
                points[0].Y + (EdgeLabelUp - EdgeLabelH / 2) + Js.Or(edge.Num("labelDy"), 0));
        }
        if (!HasLabel(edge) || !IsReadableAutomaticRoute(edge) || fixedGeometry || !level) return preferred;
        var width = CraftCaptionWidth(edge);
        var room = (Math.Abs(points[1].X - points[0].X) - width) / 2 - 8;
        if (room < TrackPitch) return preferred;
        var (cx, y) = preferred;
        foreach (var offset in SymmetricTrackOffsets(TrackPitch, Math.Min(6, Math.Floor(room / TrackPitch))))
        {
            var x = cx + offset;
            // The overlap check adds 4px. Reserve the remaining 4px of the
            // preferred 8px clearance before comparing against bent alternatives.
            var rect = new Rect(x - width / 2 - 4, y - EdgeLabelUp - 4, width + 8, EdgeLabelH + 8);
            if (!RouteClearsPlacedLabels(edge, points, rect) || !RouteLabelClearsNodes(rect) || !RouteClearsSceneLabelObstacles(points, rect)) continue;
            search.CandidateLabels[points] = new(x, y);
            return new(x, y);
        }
        return preferred;
    }

    // labelPoint({ ...edge, labelSegment }, points): no labelAt and three or more points, so only the segment branch applies.
    static Pt LabelPointAt(JsonObject edge, IReadOnlyList<Pt> points, int labelSegment)
    {
        var segmentIndex = Math.Min(points.Count - 2, Math.Max(0, labelSegment));
        var a = points[segmentIndex];
        var b = points[segmentIndex + 1];
        return new((a.X + b.X) / 2 + Js.Or(edge.Num("labelDx"), 0), (a.Y + b.Y) / 2 - 10 + Js.Or(edge.Num("labelDy"), 0));
    }

    Pt WorkflowEdgeLabelPoint(JsonObject edge, IReadOnlyList<Pt> points, bool slide = false, JsMap<JsonObject, Pt>? chosen = null)
    {
        // Offsets move the label after its automatic position is chosen. An
        // explicit zero stays on that position. labelAt remains the absolute point.
        if (!edge["labelAt"].Truthy() && HasLabelOffset(edge))
        {
            var (x, y) = WorkflowEdgeLabelPoint(BareLabelEdge(edge), points);
            return new(x + Js.Or(edge.Num("labelDx"), 0), y + Js.Or(edge.Num("labelDy"), 0));
        }
        var pinned = edge["labelAt"].Truthy() || IsInteger(edge.Num("labelSegment"));
        if (workflow.SchemaVersion == 1)
        {
            if (pinned || points.Count != 3) return Geometry.LabelPoint(edge, points);
            var segmentLengths = new[] { 0, 1 }.Select(index => Js.Hypot(points[index + 1].X - points[index].X, points[index + 1].Y - points[index].Y)).ToArray();
            var labelSegment = segmentLengths[0] >= segmentLengths[1] ? 0 : 1;
            var point = LabelPointAt(edge, points, labelSegment);
            if (points[labelSegment].X == points[labelSegment + 1].X) point = point with { Y = point.Y + 10 };
            return point;
        }
        if (search.CandidateLabels.TryGetValue(points, out var known)) return known;
        // On a long drop, use the first gutter for the caption so a
        // handoff in the intervening row can leave above its sibling.
        if ((layoutFeedback.JoinProbe?.Drops?.Has(IdKey(edge["to"])) ?? false) && points.Count == 3 && points[0].Y == points[1].Y)
        {
            var from = NodeOf(edge["from"])!;
            var to = NodeOf(edge["to"])!;
            if (LaneAt(Row(Lane(from)) + 1) is { } next && !StrictEquals(next["id"], Lane(to)) && HasStraightExit(edge, from, to))
                return new(points[1].X, GapYBetween(Lane(from), next["id"]) + CenterBaseline);
        }
        if (!pinned && !HasLabelOffset(edge) && points.Count == 2 && points[0].X == points[1].X)
        {
            // Center implicit v2 vertical labels in the corridor. Offsets are added
            // by the caller above, after this position is chosen.
            var x = points[0].X;
            var labelSide = 0;
            if (layoutFeedback.FanInLabelClearance && !fixedGeometry)
            {
                // On a failed-route retry, leave the shared arrival side open. The
                // label stays beside its own straight edge, with an 8px mask gap;
                // normal node, route, label and frame checks still decide feasibility.
                var incoming = workflow.Edges.Where(other => !ReferenceEquals(other, edge) && StrictEquals(other["to"], edge["to"]))
                    .Select(other => NodeOf(other["from"])?.Cx)
                    .Where(value => value is { } cx && double.IsFinite(cx) && Math.Abs(cx - x) > 4)
                    .Select(value => value!.Value).ToList();
                if (incoming.Count > 0 && incoming.All(value => value < x)) labelSide = 1;
                else if (incoming.Count > 0 && incoming.All(value => value > x)) labelSide = -1;
            }
            return new(x + labelSide * (CraftCaptionWidth(edge) / 2 + 8),
                (points[0].Y + points[1].Y) / 2 + (layout.Craft ? EdgeLabelUp - EdgeLabelH / 2 + 2 : 0));
        }
        if (!pinned && points.Count == 2) return DirectLabelPoint(edge, points);
        if (pinned || points.Count <= 2) return Geometry.LabelPoint(edge, points);
        var segments = Enumerable.Range(0, points.Count - 1).Select(index => (
            Index: index,
            Horizontal: Math.Abs(points[index + 1].Y - points[index].Y) <= 0.0001,
            Length: Js.Hypot(points[index + 1].X - points[index].X, points[index + 1].Y - points[index].Y))).ToList();
        Js.Sort(segments, (left, right) => Js.Or((right.Horizontal ? 1 : 0) - (left.Horizontal ? 1 : 0), Js.Or(right.Length - left.Length, left.Index - right.Index)));
        Pt PointOn(int labelSegment)
        {
            var point = LabelPointAt(edge, points, labelSegment);
            if (layout.Craft) return point with { Y = point.Y + (10 + (EdgeLabelUp - EdgeLabelH / 2)) };
            if (points[labelSegment].X == points[labelSegment + 1].X) return point with { Y = point.Y + 10 };
            if (layout.AutomaticSpacing && layout.ColumnFrames is null && SameLane(NodeOf(edge["from"])!, NodeOf(edge["to"])!))
            {
                // On a skip above the row, leave room for both the frame and
                // pill strokes while keeping the mask at least 4px off its line.
                var rect = CaptionBox(edge, point).Rect;
                var inset = lanes.LaneTop(Lane(NodeOf(edge["from"])!)) + LaneLabelGap + 2 - rect.Y;
                if (inset > 0 && rect.Y + rect.Height + inset <= points[labelSegment].Y - 4) point = point with { Y = point.Y + inset };
            }
            return point;
        }
        // The longest horizontal run is the preferred home, but a run shorter than
        // its label pushes the label onto a node, and the planner then detours the
        // whole edge to manufacture a longer run. When the preferred run is that
        // short, use the next run that keeps the label clear of every node and
        // inside one lane, off the lane dividers, before giving up on it.
        var width = CaptionBox(edge, new(0, 0)).Rect.Width;
        bool ClearOfNodes(Pt p)
        {
            var rect = CaptionBox(edge, p).Rect;
            return !nodes.Values.Any(node => Geometry.RectsOverlap(rect, node, -2));
        }
        bool InsideOneLane(Pt p)
        {
            var rect = CaptionBox(edge, p).Rect;
            return rect.X >= layout.LaneX + 4 && rect.X + rect.Width <= layout.LaneX + layout.LaneW - 4
                && workflow.Lanes.Select((lane, index) => (lane, index)).Any(entry =>
                {
                    var top = lanes.LaneTop(entry.lane["id"]);
                    return rect.Y >= top + 4 && rect.Y + rect.Height <= top + lanes.LaneHeight(entry.index) - 4;
                });
        }
        var preferred = PointOn(segments[0].Index);
        if (!HasLabel(edge) || !segments[0].Horizontal) return preferred;
        if (segments[0].Length >= width + 8) return slide ? SlideOffUnrelatedNode(edge, points, preferred, segments[0].Index, width, ClearOfNodes, chosen) : preferred;
        if (ClearOfNodes(preferred)) return preferred;
        foreach (var segment in segments.Skip(1))
        {
            if (segment.Length < 28) continue;
            var point = PointOn(segment.Index);
            if (ClearOfNodes(point) && InsideOneLane(point)) return point;
        }
        return preferred;
    }

    Pt SlideOffUnrelatedNode(JsonObject edge, IReadOnlyList<Pt> points, Pt point, int segmentIndex, double width, Func<Pt, bool> clearOfNodes, JsMap<JsonObject, Pt>? chosen)
    {
        Rect RectAt(double lx, double ly) => CaptionBox(edge, new(lx, ly)).Rect;
        static double VerticalGap(Rect rect, Box node) => rect.Y >= node.Y + node.Height ? rect.Y - (node.Y + node.Height)
            : node.Y >= rect.Y + rect.Height ? node.Y - (rect.Y + rect.Height) : 0;
        bool Unrelated(Box node) => node.Id != edge.Str("from") && node.Id != edge.Str("to");
        bool Tucked(double lx, double ly)
        {
            var rect = RectAt(lx, ly);
            return nodes.Values.Any(node => Unrelated(node)
                && Math.Min(rect.X + rect.Width, node.X + node.Width) - Math.Max(rect.X, node.X) > 0 && VerticalGap(rect, node) <= 8);
        }
        bool CoversPlacedLabel(Rect rect)
        {
            foreach (var other in workflow.Edges)
            {
                if (ReferenceEquals(other, edge) || !HasLabel(other) || other["labelAt"] is not JsonArray) continue;
                if (Geometry.RectsOverlap(rect, CaptionBox(other, J.PtOf(other["labelAt"])).Rect, -2)) return true;
            }
            foreach (var item in obstacleGrid.Query(RectToBounds(rect)))
            {
                if (item.Kind != "label" || ReferenceEquals(item.Edge, edge)) continue;
                if (Geometry.RectsOverlap(rect, item.Rect!.Value, -2)) return true;
            }
            foreach (var (other, otherPoint) in chosen?.Entries ?? [])
            {
                if (ReferenceEquals(other, edge) || !HasLabel(other)) continue;
                if (Geometry.RectsOverlap(rect, CaptionBox(other, otherPoint).Rect, -2)) return true;
            }
            return false;
        }
        bool CrowdsRoute(Rect rect)
        {
            // The grid only returns cells this box touches. A route within the
            // 4px clearance can sit entirely in the next cell, so the lookup
            // reaches that far. The measurement below still uses the real segment.
            const double clearancePx = 4;
            var bounds = RectToBounds(rect);
            foreach (var item in obstacleGrid.Query(new(bounds.MinX - clearancePx, bounds.MaxX + clearancePx, bounds.MinY - clearancePx, bounds.MaxY + clearancePx)))
            {
                if (item.Kind != "route" || ReferenceEquals(item.Edge, edge)) continue;
                var routePoints = item.Routed!.Points;
                for (var index = 0; index < routePoints.Count - 1; index++)
                {
                    if (Geometry.SegmentRectClearance(new(routePoints[index], routePoints[index + 1]), rect) is { } clearance && clearance < clearancePx) return true;
                }
            }
            return false;
        }
        if (HasLabelOffset(edge) || !Tucked(point.X, point.Y)) return point;
        var (start, end) = (points[segmentIndex], points[segmentIndex + 1]);
        var low = Math.Min(start.X, end.X);
        var high = Math.Max(start.X, end.X);
        const double pad = 2;
        var open = nodes.Values.Where(Unrelated).SelectMany(node => (double[])[node.X - pad - width / 2, node.X + node.Width + pad + width / 2]).Where(x =>
        {
            var rect = RectAt(x, point.Y);
            return x >= low && x <= high && !Tucked(x, point.Y) && clearOfNodes(new(x, point.Y))
                && !CoversPlacedLabel(rect) && !CrowdsRoute(rect) && !SceneLabelObstacles().Any(obstacle => Geometry.RectsOverlap(rect, RectOf(obstacle)));
        }).ToList();
        if (open.Count == 0) return point;
        Js.Sort(open, (left, right) => Js.Or(Math.Abs(left - point.X) - Math.Abs(right - point.X), left - right));
        return new(open[0], point.Y);
    }
}
