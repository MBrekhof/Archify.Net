using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-proposals.mjs at v3.3.5, createDataflowProposals: the probe's label move, validation, the bypass capture, the
// render and the compareRows metrics. Returns null where upstream's factory returns null (a rejected probe).
internal sealed partial class DataflowCompilation
{
    static List<PathCommand> Commands(IReadOnlyList<Pt> points) => SegmentsOf(points).Select(s => new PathCommand(s.Start, s.End)).ToList();
    // Math.sign, NaN-safe.
    static double Sign(double value) => double.IsNaN(value) ? double.NaN : Math.Sign(value);

    static readonly HashSet<string> NODE_WIDTH_CODES = new(StringComparer.Ordinal)
    {
        "dataflow/node-label-overflow", "dataflow/node-sublabel-overflow", "dataflow/node-tag-overflow", "layout/brand-top-rail",
    };
    static readonly HashSet<string> VERTICAL_BOUNDS_CODES = new(StringComparer.Ordinal) { "dataflow/node-above-area", "dataflow/node-below-area" };
    internal static bool IsNodeWidthCode(string code) => NODE_WIDTH_CODES.Contains(code);
    internal static bool IsVerticalBoundsCode(string code) => VERTICAL_BOUNDS_CODES.Contains(code);

    // :10-285
    Result? CreateProposals()
    {
        if (probe is not null && probe.Side is "left" or "right" && !MoveProbeLabel()) return null;
        try
        {
            ValidateDataflow();
        }
        catch (ArchifyDiagnosticException error) when (LayoutFailure(error))
        {
            // :159-170. The port always has the template (`template && …`).
            var measureEdit = (scene.VerifyNodeRowEdit is not null && qualityProfile == "showcase")
                || (scene.MeasurePresentationEdit && error.Diagnostics.Any(diagnostic =>
                    NODE_WIDTH_CODES.Contains(diagnostic.Code) || diagnostic.Code == STAGE_WIDTH_CODE || VERTICAL_BOUNDS_CODES.Contains(diagnostic.Code)));
            var needsLabelGeometry = error.Diagnostics.Any(diagnostic =>
                diagnostic.Code is "dataflow/unknown-endpoint" or "clean-flow/endpoint-side-direction");
            if (measureSpreadLegend || (scene.DiscoverFixes && (measureEdit || needsLabelGeometry)))
            {
                EnsureAutoLegendFits();
                var legend = Legend.MeasureLegend(ctx.Diagnostics, LegendEntries(), LegendLayoutFor() with { Unfit = "hide" });
                error.Data["visibleLegend"] = legend?.Entries.Count > 0;
                if (scene.DiscoverFixes && measureEdit) error.Data["measureNodeEditGeometry"] = (Func<NodeEditGeometry>)NodeEditGeometryOf;
                if (scene.DiscoverFixes && needsLabelGeometry) error.Data["referenceLabelGeometry"] = (Func<ReferenceLabelGeometry?>)(() => ReferenceLabelGeometryOf());
            }
            throw;
        }
        if (capture is not null && automaticShowcase && routable.Count <= 48 && !CaptureBypasses()) return null;
        var svg = RenderSvg();
        // :261-266
        var repairGeometry = scene.MeasureNodeEditGeometry ? NodeEditGeometryOf() : null;
        EndpointRoute RouteOf(int index)
        {
            var flow = flows[index];
            var sides = FlowSides(flow);
            return new(PathFor(flow).Points, sides.FromSide, sides.ToSide);
        }
        var result = new Result(svg) { LabelGeometry = ReferenceLabelGeometryOf, EndpointRoute = RouteOf, NodeEditGeometry = repairGeometry };
        if (!compareRows) return result;
        // Measure the final routes, including any accepted bypass. A better layer
        // ordering can still produce exactly the same crossings around labels.
        int crossings = 0, adjacentCrossings = 0;
        double Boundary(JsonObject flow)
        {
            var (from, to) = (StageOf(NodeOf(flow.Str("from"))!), StageOf(NodeOf(flow.Str("to"))!));
            return Math.Abs(from - to) == 1 ? Math.Min(from, to) : -1;
        }
        for (var i = 0; i < routable.Count; i++)
        {
            var flow = routable[i];
            var stage = Boundary(flow);
            for (var j = 0; j < i; j++)
            {
                var other = routable[j];
                var count = IntersectionCount(PathFor(flow).Points, PathFor(other).Points);
                crossings += count;
                if (stage >= 0 && Boundary(other) == stage) adjacentCrossings += count;
            }
        }
        return result with
        {
            Crossings = crossings, AdjacentCrossings = adjacentCrossings,
            Budget = Geometry.RouteBudgetMetrics(routable.Select(flow => new RoutedRelation(PathFor(flow).Points))),
        };
    }

    // :96-105 currentArrowheadMasks.
    HashSet<string> CurrentArrowheadMasks(IEnumerable<LabelRect> labels)
    {
        var markerScales = Arrowhead.FixedArrowheadScales(changeMarkers);
        var arrowheads = new List<(ArrowheadMarker? Marker, int RelationIndex)>();
        for (var relationIndex = 0; relationIndex < flows.Count; relationIndex++)
        {
            var flow = flows[relationIndex];
            if (!Has(flow.Str("from")) || !Has(flow.Str("to"))) continue;
            var points = PathFor(flow).Points;
            var scale = markerScales.Has(FlowMarkerId(flow)) ? markerScales.Get(FlowMarkerId(flow)) : FlowStrokeWidth(flow);
            arrowheads.Add((Arrowhead.ArrowheadForPath(Commands(points), scale), relationIndex));
        }
        return new HashSet<string>(Arrowhead.LabelArrowheadMaskPairs(labels, arrowheads), StringComparer.Ordinal);
    }

    // `{ relationIndex: rect.relationIndex, ...flowLabelMask(rect.relation, rect) }`.
    List<LabelRect> MaskedLabels() => resolvedLabelRects.Select(rect =>
    {
        var (x, y, width, height, lx, ly) = FlowLabelMask(rect.Relation, rect);
        return new LabelRect { Relation = rect.Relation, RelationIndex = rect.RelationIndex, X = x, Y = y, Width = width, Height = height, Lx = lx, Ly = ly };
    }).ToList();

    JsMap<int, CrossingPath> RoutedPaths()
    {
        var paths = new JsMap<int, CrossingPath>();
        for (var index = 0; index < flows.Count; index++)
        {
            var flow = flows[index];
            if (Has(flow.Str("from")) && Has(flow.Str("to"))) paths.Set(index, RouteCrossings.PrepareCrossingPath(Commands(PathFor(flow).Points)));
        }
        return paths;
    }

    double HalfStroke(int index)
    {
        var flow = flows[index];
        return RouteProposalClearance.PaintedRouteStrokeWidth(flow, FlowStrokeWidth(flow)) / 2;
    }

    // :107-131 referenceLabelGeometry.
    ReferenceLabelGeometry ReferenceLabelGeometryOf()
    {
        var maskedLabels = MaskedLabels();
        var labels = new JsMap<int, LabelRect>();
        foreach (var label in maskedLabels) labels.Set(label.RelationIndex ?? -1, label);
        return new()
        {
            Paths = RoutedPaths(),
            Labels = labels,
            ArrowheadMasks = CurrentArrowheadMasks(maskedLabels),
            HalfStroke = HalfStroke,
            CoversOwnBend = (index, rect, halfStroke) =>
            {
                var points = Geometry.NormalizeRoutePoints(PathFor(flows[index]).Points);
                return points.Skip(1).Take(Math.Max(0, points.Count - 2)).Any(p =>
                    Js.Hypot(Js.MaxOf([rect.X - p.X, 0, p.X - rect.X - rect.Width], double.NegativeInfinity),
                        Js.MaxOf([rect.Y - p.Y, 0, p.Y - rect.Y - rect.Height], double.NegativeInfinity)) < halfStroke);
            },
        };
    }

    // :133-155 nodeEditGeometry, measured once per build.
    NodeEditGeometry? measuredNodeEditGeometry;
    NodeEditGeometry NodeEditGeometryOf()
    {
        if (measuredNodeEditGeometry is not null) return measuredNodeEditGeometry;
        var arrowheadMasks = CurrentArrowheadMasks(MaskedLabels());
        var paths = new JsMap<int, CrossingPath>();
        var pinnedLabels = new JsMap<int, PinnedLabel>();
        var pinned = resolvedLabelRects.Where(rect => rect.Relation["labelAt"] is JsonArray).ToList();
        if (pinned.Count > 0)
        {
            paths = RoutedPaths();
            foreach (var rect in pinned)
            {
                var index = rect.RelationIndex ?? -1;
                var distance = RouteCrossings.DrawnPathRectClearance(paths.Get(index)!, rect);
                pinnedLabels.Set(index, new(rect, distance, RouteProposalClearance.PaintedRouteStrokeWidth(rect.Relation, FlowStrokeWidth(rect.Relation)) / 2));
            }
        }
        measuredNodeEditGeometry = new(paths, pinnedLabels, arrowheadMasks);
        return measuredNodeEditGeometry;
    }

    // :20-50 A left/right probe moves its label beside the new rail; false is upstream's `return null`.
    bool MoveProbeLabel()
    {
        var index = resolvedLabelRects.FindIndex(rect => ReferenceEquals(rect.Relation, probe!.Flow));
        if (index < 0) return true;
        var rect = resolvedLabelRects[index];
        var points = Geometry.NormalizeRoutePoints(PathFor(probe!.Flow).Points);
        if (points.Count != 4 || points[1].X != points[2].X) { DataflowModelRecorder.Current.Value?.Label("not-rail"); return false; }
        var rail = points[1].X;
        var side = probe.Side == "left" ? 1 : -1;
        var (low, high) = points[1].Y <= points[2].Y ? (points[1].Y, points[2].Y) : (points[2].Y, points[1].Y);
        var stage = StageOf(NodeOf(probe.Flow.Str("from"))!);
        var frame = compositionFrames[(int)stage];
        var inStage = nodes.Values.Where(node => StageOf(node) == stage).ToList();
        Js.Sort(inStage, (a, b) => a.Y - b.Y);
        var middle = (low + high) / 2;
        var centers = new List<double> { middle };
        for (var i = 1; i < inStage.Count; i++) centers.Add((inStage[i].Y + inStage[i - 1].Y + inStage[i - 1].Height) / 2);
        Js.Sort(centers, (a, b) => Math.Abs(a - middle) - Math.Abs(b - middle));
        var gap = Math.Max(6, FlowStrokeWidth(probe.Flow) / 2 + 4);
        var x = side > 0 ? rail + gap : rail - gap - rect.Width;
        LabelRect? accepted = null;
        foreach (var center in centers)
        {
            var y = center - rect.Height / 2;
            var label = rect.Clone();   // `{ ...rect, x, y, lx, ly }`
            label.X = x;
            label.Y = y;
            label.Lx = x + rect.Width / 2;
            label.Ly = (y + (rect.Ly ?? double.NaN)) - rect.Y;
            if (label.X >= frame.X + 4 && label.X + label.Width <= frame.X + frame.Width - 4
                && label.Y >= low + 8 && label.Y + label.Height <= high - 8
                && label.Y >= frame.Y + Layout.StageH + 4 && label.Y + label.Height <= frame.Y + frame.Height - 4
                && nodes.Values.All(node => !Geometry.RectsOverlap(node, label, 4))
                && resolvedLabelRects.All(other => ReferenceEquals(other, rect) || !Geometry.RectsOverlap(other, label, 4))
                && routable.All(flow => SegmentsOf(PathFor(flow).Points)
                    .All(segment => (Geometry.SegmentRectClearanceWithin(segment, label, 4) ?? 0) + 0.0001 >= 4)))
            {
                accepted = label;
                break;
            }
        }
        if (accepted is null) { DataflowModelRecorder.Current.Value?.Label("rejected"); return false; }
        DataflowModelRecorder.Current.Value?.Label("moved");
        resolvedLabelRects[index] = accepted;
        resolvedLabelPoints.Set(probe.Flow, AnchorOf(accepted));
        return true;
    }

    // :173-259 Fill the capture; false is upstream's `return null` from a probe whose ink is not clear.
    bool CaptureBypasses()
    {
        bool TerminalUses(string id, string side) => routable.Any(flow =>
        {
            var sides = FlowSides(flow);
            return (flow.Str("from") == id && sides.FromSide == side) || (flow.Str("to") == id && sides.ToSide == side);
        });
        var options = new List<Proposal>();
        var crossings = 0;
        var bends = 0;
        var routes = new JsMap<JsonObject, RouteMetrics>();
        var crossedPairs = new JsMap<int, int>();
        var crossedFlows = new JsSet<JsonObject>();
        var labels = new JsMap<JsonObject, LabelRect>();
        foreach (var rect in resolvedLabelRects) labels.Set(rect.Relation, rect);
        var markerScales = Arrowhead.FixedArrowheadScales(changeMarkers);
        for (var index = 0; index < routable.Count; index++)
        {
            var flow = routable[index];
            var routed = PathFor(flow);
            var points = routed.Points;
            var routeBends = Math.Max(0, Geometry.NormalizeRoutePoints(points).Count - 2);
            bends += routeBends;
            for (var otherIndex = 0; otherIndex < routable.Count - index - 1; otherIndex++)
            {
                var other = routable[index + 1 + otherIndex];
                var count = IntersectionCount(points, PathFor(other).Points);
                if (count > 0)
                {
                    crossedPairs.Set(index * routable.Count + index + 1 + otherIndex, count);
                    crossedFlows.Add(flow);
                    crossedFlows.Add(other);
                }
                crossings += count;
            }
            var direct = Length([points[0], points[^1]]);
            var distance = Length(points);
            var strokeWidth = FlowStrokeWidth(flow);
            var markerScale = markerScales.Has(FlowMarkerId(flow)) ? markerScales.Get(FlowMarkerId(flow)) : strokeWidth;
            var stroke = Math.Max(RouteProposalClearance.PaintedRouteStrokeWidth(flow, strokeWidth),
                resolvedCrossoverFlows.Has(flow) ? strokeWidth + 4 : 0);
            routes.Set(flow, new(routed, FlowSides(flow), labels.Get(flow), distance, routeBends,
                direct > 0 ? distance / direct : double.PositiveInfinity, markerScale, stroke));
        }
        if (probe is not null)
        {
            var clear = BypassInkIsClear(routes, labels);
            DataflowModelRecorder.Current.Value?.Ink(clear);
            if (!clear) return false;
        }
        foreach (var (flow, route) in routes.Entries)
        {
            if (probe is not null || options.Count >= 4) break;
            if (HasPinnedFlowGeometry(flow)) continue;
            var from = NodeOf(flow.Str("from"))!;
            var to = NodeOf(flow.Str("to"))!;
            var span = Math.Abs(StageOf(from) - StageOf(to));
            bool Unoccupied(string side) => !TerminalUses(from.Id, side) && !TerminalUses(to.Id, side);
            // Facing points on free top sides keep a shallow bypass short.
            if (span > 0 && route.Bends >= 4 && Unoccupied("top"))
            {
                var rail = Math.Min(from.Y, to.Y) - Math.Max(8, Math.Ceiling(9 * FlowStrokeWidth(flow)));
                if (rail >= Layout.StageY + Layout.StageH + 4)
                {
                    var direction = Sign(to.Cx - from.Cx);
                    Pt start = new(from.Cx + direction * Math.Max(0, from.Width / 2 - 16), from.Y);
                    Pt end = new(to.Cx - direction * Math.Max(0, to.Width / 2 - 16), to.Y);
                    AddBypass(flow, "top", rail, start, end);
                }
            }
            if (options.Count >= 4) break;
            if (span > 1 && (crossedFlows.Has(flow) || route.Bends >= 4) && Unoccupied("bottom"))
            {
                var firstStage = Math.Min(StageOf(from), StageOf(to));
                var lastStage = Math.Max(StageOf(from), StageOf(to));
                var rail = Js.MaxOf(nodes.Values.Where(node => StageOf(node) >= firstStage && StageOf(node) <= lastStage)
                    .Select(node => node.Y + node.Height), double.NegativeInfinity) + 24;
                AddBypass(flow, "bottom", rail);
            }
            if (span == 0 && route.Bends >= 4 && nodes.Values.Any(node => StageOf(node) == StageOf(from)
                && node.Cy > Math.Min(from.Cy, to.Cy) && node.Cy < Math.Max(from.Cy, to.Cy)))
            {
                foreach (var side in new[] { "left", "right" })
                {
                    if (options.Count >= 4) break;
                    if (!Unoccupied(side)) continue;
                    var frame = compositionFrames[(int)StageOf(from)];
                    var x = side == "left" ? Math.Max(frame.X + 8, Math.Min(from.X, to.X) - 16)
                        : Math.Min(frame.X + frame.Width - 8, Math.Max(from.X + from.Width, to.X + to.Width) + 16);
                    if (compositionFrames.Any(other => Math.Abs(x - other.X) < 8 || Math.Abs(x - (other.X + other.Width)) < 8)) continue;
                    AddBypass(flow, side, x);
                }
            }
        }
        // :246-255
        void AddBypass(JsonObject flow, string side, double rail, Pt? startAt = null, Pt? endAt = null)
        {
            var start = startAt ?? Geometry.Anchor(NodeOf(flow.Str("from"))!, side);
            var end = endAt ?? Geometry.Anchor(NodeOf(flow.Str("to"))!, side);
            List<Pt> points = side is "bottom" or "top" ? [start, new(start.X, rail), new(end.X, rail), end]
                : [start, new(rail, start.Y), new(rail, end.Y), end];
            if (!Geometry.RouteHonorsEndpointSides(points, side, side) || IntrudesNode(flow, points)
                || Length(points) > routes.Get(flow)!.Length * 1.38) return;
            var index = routable.FindIndex(other => ReferenceEquals(other, flow));
            if (routable.Where((other, i) => !ReferenceEquals(other, flow) && IntersectionCount(points, routes.Get(other)!.Points)
                > crossedPairs.Get(Math.Min(index, i) * routable.Count + Math.Max(index, i))).Any()) return;
            options.Add(new(flow, side, rail, points));
        }
        var compactOptions = CompactBottomBypasses(routes);
        capture!.Crossings = crossings;
        capture.CrossedPairs = crossedPairs;
        capture.Bends = bends;
        capture.Routes = routes;
        capture.Options = options;
        capture.CompactOptions = compactOptions;
        capture.Width = viewBox[0];
        capture.Height = viewBox[1];
        return true;
    }

    // :51-93 Long detours from the first routing pass can become unnecessary
    // once labels and their blocking corridors have settled.
    List<Proposal> CompactBottomBypasses(JsMap<JsonObject, RouteMetrics> routes)
    {
        var options = new List<Proposal>();
        const string side = "bottom";
        foreach (var (flow, route) in routes.Entries)
        {
            if (route.Stretch <= 2 || route.Bends <= 2 || HasPinnedFlowGeometry(flow)) continue;
            var from = NodeOf(flow.Str("from"))!;
            var to = NodeOf(flow.Str("to"))!;
            if (StageOf(from) == StageOf(to)) continue;
            var others = routes.Entries.Where(entry => !ReferenceEquals(entry.Key, flow)).ToList();
            var previousCrossings = others.Aggregate(0, (sum, entry) => sum + IntersectionCount(route.Points, entry.Value.Points));
            var railSet = new JsSet<double>();
            foreach (var node in nodes.Values.Where(node => StageOf(node) >= Math.Min(StageOf(from), StageOf(to)) && StageOf(node) <= Math.Max(StageOf(from), StageOf(to))))
                railSet.Add(node.Y + node.Height + 16);
            var rails = railSet.ToList();
            Js.Sort(rails, (a, b) => a - b);
            // Test the center and two nearby slots on both bottom edges.
            foreach (var offset in new double[] { 0, -24, 24 })
            {
                Pt start = new(from.Cx + offset, from.Y + from.Height);
                Pt end = new(to.Cx + offset, to.Y + to.Height);
                if (Math.Abs(offset) > Math.Min(from.Width, to.Width) / 2 - 12) continue;
                bool Occupied(string id, double x) => others.Any(entry =>
                    (entry.Key.Str("from") == id && entry.Value.Sides.FromSide == side && Math.Abs(entry.Value.Points[0].X - x) < 18)
                    || (entry.Key.Str("to") == id && entry.Value.Sides.ToSide == side && Math.Abs(entry.Value.Points[^1].X - x) < 18));
                if (Occupied(from.Id, start.X) || Occupied(to.Id, end.X)) continue;
                foreach (var rail in rails)
                {
                    if (rail < Math.Max(start.Y, end.Y) + 16 || rail > viewBox[1] - Layout.StageBottomPad) continue;
                    List<Pt> points = [start, new(start.X, rail), new(end.X, rail), end];
                    var distance = Length(points);
                    if (distance > route.Length * 0.8 || IntrudesNode(flow, points)
                        || Geometry.CollectBorderRuns([new RoutedRelation(points)], compositionFrames).Count > 0
                        || others.Any(entry => entry.Value.Rect is { } rect && SegmentsOf(points)
                            .Any(segment => (Geometry.SegmentRectClearanceWithin(segment, rect, 4) ?? 0) + 0.0001 < 4))) continue;
                    var crosses = others.Select(entry => (Other: entry.Key, Count: IntersectionCount(points, entry.Value.Points))).ToList();
                    if (crosses.Any(entry => entry.Count > 0 && HasPinnedFlowGeometry(entry.Other))) continue;
                    var currentCrossings = crosses.Aggregate(0, (sum, entry) => sum + entry.Count);
                    if (currentCrossings > Math.Max(previousCrossings - 1, 1)) continue;
                    options.Add(new(flow, side, rail, points, route.Length - distance, previousCrossings - currentCrossings));
                }
            }
        }
        Js.Sort(options, (a, b) => Js.Or(b.SavedCrossings!.Value - a.SavedCrossings!.Value, b.SavedLength!.Value - a.SavedLength!.Value));
        return options.Take(4).ToList();
    }

    // :19 geometryMatches over :288 footprint: `JSON.stringify` equality of `[lx, ly, width, height, lines]` (undefined rect).
    static string Footprint(LabelRect? rect) => rect is null ? "\0undefined"
        : $"[{JsonNumber(rect.Lx)},{JsonNumber(rect.Ly)},{JsonNumber(rect.Width)},{JsonNumber(rect.Height)},"
            + (rect.Lines is null ? "null" : "[" + string.Join(",", rect.Lines.Select(line => System.Text.Json.JsonSerializer.Serialize(line))) + "]") + "]";

    // :287-346 bypassInkIsClear.
    bool BypassInkIsClear(JsMap<JsonObject, RouteMetrics> routes, JsMap<JsonObject, LabelRect> labels)
    {
        var baselineRoutes = probe!.Baseline.Routes!;
        var paths = new JsMap<JsonObject, RouteInk>();
        foreach (var (flow, route) in routes.Entries)
            paths.Set(flow, RouteProposalClearance.PrepareRouteInk(Commands(route.Points), route.Stroke, route.MarkerScale));
        var components = nodes.Values.ToList();
        var movedLabels = labels.Entries.Where(entry =>
            Footprint(baselineRoutes.Get(entry.Key)!.Rect) != Footprint(entry.Value)).ToList();
        if (movedLabels.Any(moved => components.Any(node => Geometry.RectsOverlap(node, moved.Value))
            || labels.Entries.Any(entry => !ReferenceEquals(entry.Key, moved.Key) && Geometry.RectsOverlap(entry.Value, moved.Value)))) return false;
        var bypassPath = paths.Get(probe.Flow)!.Path;
        foreach (var (owner, rect) in labels.Entries)
        {
            if (ReferenceEquals(owner, probe.Flow))
            {
                var ownDistance = RouteCrossings.DrawnPathRectClearance(paths.Get(owner)!.Path, rect, Layout.MaxOwnRouteDistance);
                if (ownDistance > Layout.MaxOwnRouteDistance || paths.Entries.Any(entry => !ReferenceEquals(entry.Key, owner)
                    && RouteCrossings.DrawnPathRectClearance(entry.Value.Path, rect, ownDistance) + 0.0001 < ownDistance)) return false;
            }
            else
            {
                var ownDistance = RouteCrossings.DrawnPathRectClearance(paths.Get(owner)!.Path, rect);
                var before = Js.MinOf(SegmentsOf(baselineRoutes.Get(probe.Flow)!.Points)
                    .Select(segment => Geometry.SegmentRectClearanceWithin(segment, rect, ownDistance) ?? 0), double.PositiveInfinity);
                var limit = Math.Min(ownDistance, before);
                if (RouteCrossings.DrawnPathRectClearance(bypassPath, rect, limit) + 0.0001 < limit) return false;
            }
        }
        foreach (var (flow, route) in routes.Entries)
        {
            var previous = baselineRoutes.Get(flow)!;
            var routeMoved = PointsKey(previous.Points) != PointsKey(route.Points);
            var labelMoved = movedLabels.Any(moved => ReferenceEquals(moved.Key, flow));
            if ((routeMoved || labelMoved) && HasPinnedFlowGeometry(flow)) return false;
            var inkChanged = routeMoved || route.Stroke > previous.Stroke;
            if (inkChanged)
            {
                var (path, marker) = (paths.Get(flow)!.Path, paths.Get(flow)!.Marker);
                foreach (var (other, peer) in routes.Entries)
                {
                    if (ReferenceEquals(other, flow)) continue;
                    if (routeMoved && Geometry.CollectAmbiguousCorridors(
                        [new RoutedRelation(route.Points, flow), new RoutedRelation(peer.Points, other)],
                        includeSharedEndpoints: (_, _) => true).Count > 0) return false;
                    var ink = paths.Get(other)!;
                    if (marker is null || RouteCrossings.DrawnPathViolatesClearance(ink.Path, marker.Bounds, peer.Stroke / 2)
                        || (ink.Marker is not null && (RouteCrossings.DrawnPathViolatesClearance(path, ink.Marker.Bounds, route.Stroke / 2)
                            || Arrowhead.MaskCoversArrowhead(ink.Marker.Bounds, marker)))) return false;
                }
            }
            // Existing labels may deliberately sit on their own lines. A new
            // bypass label must stay clear, and no shaft may lose a foreign label.
            var checkWholeRoute = inkChanged || labelMoved;
            var checkedLabels = checkWholeRoute ? labels.Entries.ToList() : movedLabels;
            if (!checkWholeRoute && checkedLabels.Count == 0) continue;
            var wasOnRoute = previous.Rect is { } previousRect && SegmentsOf(previous.Points).Any(segment => Geometry.SegmentIntersectsRect(segment, previousRect));
            if (!RouteProposalClearance.RouteInkStaysClear(paths.Get(flow)!, flow.Str("from"), flow.Str("to"),
                checkWholeRoute ? components : [], checkWholeRoute ? compositionFrames : [],
                checkedLabels.Select(entry => new RouteInkLabel(entry.Value, ReferenceEquals(entry.Key, flow), wasOnRoute && !ReferenceEquals(flow, probe.Flow))),
                viewBox, requireMarkerStub: routeMoved)) return false;
        }
        return true;
    }
}
