using System.Text.Json.Nodes;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;
using static Archify.Net.DataflowFields;

namespace Archify.Net;

// dataflow-proposals.mjs at v3.5.0, createDataflowProposals: the probe's label move, validation, the bypass capture, the
// render and the compareRows metrics. Returns null where upstream's factory returns null (a rejected probe).
internal sealed partial class DataflowCompilation
{
    static List<PathCommand> Commands(IReadOnlyList<Pt> points) => SegmentsOf(points).Select(s => new PathCommand(s.Start, s.End)).ToList();


    static readonly HashSet<string> NODE_WIDTH_CODES = new(StringComparer.Ordinal)
    {
        "dataflow/node-label-overflow", "dataflow/node-sublabel-overflow", "dataflow/node-tag-overflow", "layout/brand-top-rail",
    };
    static readonly HashSet<string> VERTICAL_BOUNDS_CODES = new(StringComparer.Ordinal) { "dataflow/node-above-area", "dataflow/node-below-area" };
    internal static bool IsNodeWidthCode(string code) => NODE_WIDTH_CODES.Contains(code);
    internal static bool IsVerticalBoundsCode(string code) => VERTICAL_BOUNDS_CODES.Contains(code);

    // labelEditFits: does moving the label of flow `index` keep every other label as readable as it was.
    internal static bool LabelEditFits(int index, ReferenceLabelGeometry before, ReferenceLabelGeometry after)
    {
        foreach (var pair in after.ArrowheadMasks!)
            if (pair.StartsWith($"{N(index)}/", StringComparison.Ordinal) || !before.ArrowheadMasks!.Contains(pair)) return false;
        // An incident label pin can cancel automatic node growth, squeezing
        // incoming ports together even when every label clears its obstacles.
        HashSet<string> Collisions(ReferenceLabelGeometry scene) => [.. Geometry.CollectArrowheadCollisions(scene.RoutedRelations!())
            .Select(hit => $"{hit.Left.RelationIndex}/{hit.Right.RelationIndex}")];
        if (!Collisions(after).IsSubsetOf(Collisions(before))) return false;

        foreach (var (owner, previous) in before.Labels.Entries)
        {
            if (after.Labels.Get(owner) is not { } rect) return false;
            // Standard rendering can accept a clearance warning. Do not introduce
            // a new tight pair even if the owner's shaft is still the closest.
            foreach (var (other, path) in after.Paths.Entries)
            {
                if (other == owner) continue;
                var gap = RouteCrossings.DrawnPathRectClearance(path, rect, 4);
                if (gap + 0.0001 < 4 && (owner == index
                    || gap + 0.0001 < RouteCrossings.DrawnPathRectClearance(before.Paths.Get(other)!, previous, 4))) return false;
            }
            var distance = RouteCrossings.DrawnPathRectClearance(after.Paths.Get(owner)!, rect);
            var next = new PinnedLabelScene<int>(rect, distance, after.Paths);
            if (owner == index)
            {
                // A single-line plate can interrupt its own straight shaft. Allow
                // the extra line of a classification plate to clear the entire node.
                var halfStroke = after.HalfStroke(owner);
                var extraHeight = rect.Height - Layout.LabelH;
                if (after.CoversOwnBend!(owner, rect, halfStroke)
                    || !RouteCrossings.PinnedLabelFitsNewRoute(owner, next, extraHeight != 0 ? halfStroke : 0, Layout.MaxOwnRouteDistance + extraHeight)) return false;
            }
            else
            {
                var prevDistance = RouteCrossings.DrawnPathRectClearance(before.Paths.Get(owner)!, previous);
                if (distance > Math.Max(Layout.MaxOwnRouteDistance, prevDistance)
                    || RouteCrossings.HasNewPinnedLabelCompetitor(owner, new(previous, prevDistance, before.Paths), next)) return false;
            }
        }
        return true;
    }

    static bool CrossingElbows(List<Pt> a, List<Pt> b)
    {
        if (a.Count != 4 || b.Count != 4) return false;
        // A pair of through lanes can cross on the rounded ends of their
        // horizontal runs just as two adjacent risers can on vertical ones.
        var axis = DataflowTracks.Elbow(a) ? 0 : 1;
        if (Ax(b[1], axis) != Ax(b[2], axis) || Math.Abs(Ax(a[1], axis) - Ax(b[1], axis)) >= 2 * ConnectorStyle.CornerRadius) return false;
        static CrossingPath Drawn(List<Pt> points) => RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(points));
        return RouteCrossings.VisibleCrossings(Drawn(a), Drawn(b), 1).Count > 0;
    }

    Result? CreateProposals()
    {
        if (probe is not null && probe.Side is "left" or "right" && !MoveProbeLabel()) return null;
        try
        {
            ValidateDataflow();
        }
        catch (ArchifyDiagnosticException error) when (LayoutFailure(error))
        {
            // The port always has the template (`template && …`).
            var measureEdit = (scene.VerifyNodeRowEdit is not null && qualityProfile == "showcase")
                || (scene.MeasurePresentationEdit && error.Diagnostics.Any(diagnostic =>
                    NODE_WIDTH_CODES.Contains(diagnostic.Code) || diagnostic.Code == STAGE_WIDTH_CODE || VERTICAL_BOUNDS_CODES.Contains(diagnostic.Code)));
            var needsLabelGeometry = error.Diagnostics.Any(diagnostic =>
                diagnostic.Code is "dataflow/unknown-endpoint" or "clean-flow/endpoint-side-direction");
            if (input.MeasureSpreadLegend || (scene.DiscoverFixes && (measureEdit || needsLabelGeometry)))
            {
                EnsureAutoLegendFits();
                var legend = Legend.MeasureLegend(ctx.Diagnostics, LegendEntries(), LegendLayoutFor() with { Unfit = "hide" });
                error.Data["visibleLegend"] = legend?.Entries.Count > 0;
                if (scene.DiscoverFixes && measureEdit) error.Data["measureNodeEditGeometry"] = (Func<NodeEditGeometry>)NodeEditGeometryOf;
                if (scene.DiscoverFixes && needsLabelGeometry) error.Data["referenceLabelGeometry"] = (Func<ReferenceLabelGeometry?>)(() => ReferenceLabelGeometryOf());
            }
            throw;
        }
        if (capture is not null && (automaticShowcase || compareRows) && routable.Count <= 48 && !CaptureBypasses()) return null;
        var svg = RenderSvg();

        var repairGeometry = scene.MeasureNodeEditGeometry ? NodeEditGeometryOf() : null;
        EndpointRoute RouteOf(int index)
        {
            var flow = flows[index];
            var sides = FlowSides(flow);
            return new(PathFor(flow).Points, sides.FromSide, sides.ToSide);
        }
        var routing = capture?.Routes is null ? null : capture;
        var result = new Result(svg) { LabelGeometry = ReferenceLabelGeometryOf, EndpointRoute = RouteOf, NodeEditGeometry = repairGeometry, Routing = routing };
        return compareRows && routing is not null ? result.Measured() : result;
    }

    JsMap<string, double>? markerScales;
    double MarkerScaleFor(JsonObject flow)
    {
        markerScales ??= Arrowhead.FixedArrowheadScales(changeMarkers);
        return markerScales.Has(FlowMarkerId(flow)) ? markerScales.Get(FlowMarkerId(flow)) : FlowStrokeWidth(flow);
    }

    // routedLabelGeometry's relations; the collision collector reads relation.width as the marker scale.
    List<RoutedRelation> RoutedRelations() => flows.Select((flow, index) => (flow, index)).Where(e => Has(e.flow.Str("from")) && Has(e.flow.Str("to"))).Select(e =>
    {
        var relation = e.flow.DeepClone().AsObject();
        relation["width"] = MarkerScaleFor(e.flow);
        return new RoutedRelation(PathFor(e.flow).Points, relation, e.index);
    }).ToList();
    HashSet<string> CurrentArrowheadMasks(IEnumerable<LabelRect> labels)
    {
        var arrowheads = new List<(ArrowheadMarker? Marker, int RelationIndex)>();
        for (var relationIndex = 0; relationIndex < flows.Count; relationIndex++)
        {
            var flow = flows[relationIndex];
            if (!Has(flow.Str("from")) || !Has(flow.Str("to"))) continue;
            var points = PathFor(flow).Points;
            arrowheads.Add((Arrowhead.ArrowheadForPath(Commands(points), MarkerScaleFor(flow)), relationIndex));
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
            RoutedRelations = RoutedRelations,
            CoversOwnBend = (index, rect, halfStroke) =>
            {
                var points = Geometry.NormalizeRoutePoints(PathFor(flows[index]).Points);
                return points.Skip(1).Take(Math.Max(0, points.Count - 2)).Any(p =>
                    Js.Hypot(Js.MaxOf([rect.X - p.X, 0, p.X - rect.X - rect.Width], double.NegativeInfinity),
                        Js.MaxOf([rect.Y - p.Y, 0, p.Y - rect.Y - rect.Height], double.NegativeInfinity)) < halfStroke);
            },
        };
    }

    // nodeEditGeometry, measured once per label placement.
    NodeEditGeometry? measuredNodeEditGeometry;
    NodeEditGeometry NodeEditGeometryOf()
    {
        if (measuredNodeEditGeometry is not null) return measuredNodeEditGeometry;
        var labels = MaskedLabels();
        var arrowheadMasks = CurrentArrowheadMasks(labels);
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
        measuredNodeEditGeometry = new(paths, pinnedLabels, arrowheadMasks, RoutedRelations, labels);
        return measuredNodeEditGeometry;
    }

    // A left/right probe moves its label beside the new rail; false is upstream's `return null`.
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

    // Fill the capture; false is upstream's `return null` from a probe whose ink is not clear.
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
        var crossedFlows = new JsMap<JsonObject, List<JsonObject>>();
        var counterflows = new List<(JsonObject First, JsonObject Second)>();
        var roundedDiagonals = new List<JsonObject>();
        var contested = false;
        int mergedTurns = 0, touchingTurns = 0;
        var pinned = new JsSet<JsonObject>();
        foreach (var flow in routable.Where(HasPinnedFlowGeometry)) pinned.Add(flow);
        var labels = new JsMap<JsonObject, LabelRect>();
        foreach (var rect in resolvedLabelRects) labels.Set(rect.Relation, rect);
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
                var peer = PathFor(other).Points;
                var count = IntersectionCount(points, peer);
                // Keep rounded fan diagonals available for the ordered grid and
                // final crossover repair. Row costs and corner bypasses stay square.
                if (count == 0 && input.AutomaticTracks && CrossingElbows(points, peer)
                    && ((DataflowTracks.Elbow(points) && DataflowTracks.FanDiagonal(flow, [other], nodes, routable) is not null)
                        || DataflowTracks.RelayDiagonals(flow, other, nodes, routable) || DataflowTracks.RelayDiagonals(other, flow, nodes, routable)))
                {
                    roundedDiagonals.Add(flow);
                    roundedDiagonals.Add(other);
                    if (DataflowTracks.InletShaftClearance(flow, points, other, peer) != 0) capture!.CrowdedInlet = true;
                }
                if (!pinned.Has(flow) && !pinned.Has(other))
                {
                    var overlap = DataflowTracks.TurnOverlap(points, peer);
                    if (Math.Abs(overlap) < 4) touchingTurns++;
                    if (flow.From() == other.From() || flow.To() == other.To())
                    {
                        if (count > 0) contested = true;
                        if (overlap >= 8) mergedTurns++;
                    }
                    if (flow.From() == other.To() && flow.To() == other.From())
                    {
                        if (routeBends >= 4 || peer.Count >= 6) contested = true;
                        if (Geometry.CollectAmbiguousCorridors([new RoutedRelation(points, flow), new RoutedRelation(peer, other)],
                            includeSharedEndpointCounterflow: (_, _) => true).Count > 0) counterflows.Add((flow, other));
                    }
                }
                if (count > 0)
                {
                    crossedPairs.Set(index * routable.Count + index + 1 + otherIndex, count);
                    if (!crossedFlows.Has(flow)) crossedFlows.Set(flow, []);
                    if (!crossedFlows.Has(other)) crossedFlows.Set(other, []);
                    crossedFlows.Get(flow)!.Add(other);
                    crossedFlows.Get(other)!.Add(flow);
                }
                crossings += count;
            }
            var direct = Length([points[0], points[^1]]);
            var distance = Length(points);
            var strokeWidth = FlowStrokeWidth(flow);
            var markerScale = MarkerScaleFor(flow);
            var stroke = Math.Max(RouteProposalClearance.PaintedRouteStrokeWidth(flow, strokeWidth),
                resolvedCrossoverFlows.Has(flow) ? strokeWidth + 4 : 0);
            routes.Set(flow, new(routed, FlowSides(flow), labels.Get(flow), distance, routeBends,
                direct > 0 ? distance / direct : double.PositiveInfinity, markerScale, stroke, direct));
        }
        if (probe is not null)
        {
            var clear = BypassInkIsClear(routes, labels);
            DataflowModelRecorder.Current.Value?.Ink(clear);
            if (!clear) return false;
        }
        foreach (var (flow, route) in routes.Entries)
        {
            if (!automaticShowcase || probe is not null || options.Count >= 4) break;
            if (HasPinnedFlowGeometry(flow)) continue;
            var from = NodeOf(flow.Str("from"))!;
            var to = NodeOf(flow.Str("to"))!;
            var span = Math.Abs(StageOf(from) - StageOf(to));
            bool Unoccupied(string side) => !TerminalUses(from.Id, side) && !TerminalUses(to.Id, side);
            // At a long span the two center ports can make an otherwise
            // clear bypass too long. Keep space at the corners of both cards.
            void Facing(string side, double rail)
            {
                var sign = Sign(to.Cx - from.Cx);
                Pt Point(Box node, double direction) => new(node.Cx + direction * Math.Max(0, node.Width / 2 - 16), side == "top" ? node.Y : node.Y + node.Height);
                AddBypass(flow, side, rail, Point(from, sign), Point(to, -sign));
            }
            if (span > 0 && route.Bends >= 4 && Unoccupied("top"))
            {
                var rail = Math.Min(from.Y, to.Y) - Math.Max(8, Math.Ceiling(9 * FlowStrokeWidth(flow)));
                // Clear the ink of the connector and the card's 1px border.
                var clearance = Layout.TrackGap + Math.Ceiling((FlowStrokeWidth(flow) + 1) / 2);
                foreach (var node in nodes.Values)
                {
                    if ((StageOf(node) - StageOf(from)) * (StageOf(node) - StageOf(to)) < 0 && node.Y >= rail)
                        rail = Math.Min(rail, node.Y - clearance);
                }
                if (rail >= Layout.StageY + Layout.StageH + 4) Facing("top", rail);
            }
            if (options.Count >= 4) break;
            if (span > 1 && (crossedFlows.Has(flow) || route.Bends >= 4) && Unoccupied("bottom"))
            {
                var firstStage = Math.Min(StageOf(from), StageOf(to));
                var lastStage = Math.Max(StageOf(from), StageOf(to));
                var rail = Js.MaxOf(nodes.Values.Where(node => StageOf(node) >= firstStage && StageOf(node) <= lastStage)
                    .Select(node => node.Y + node.Height), double.NegativeInfinity) + 24;
                // If other routes still coincide, leave room for the row search
                // to separate them before spending a bypass on a single transfer.
                if (!AddBypass(flow, "bottom", rail) && route.Bends >= 4 && crossedFlows.Has(flow)
                    && ReturnRouting.SharedCorridorCount(routes) == 0) Facing("bottom", rail);
            }
            if (route.Bends >= 4 && DataflowTracks.SpansSibling(from, to, nodes))
            {
                foreach (var side in new[] { "left", "right" })
                {
                    if (options.Count >= 4) break;
                    if (!Unoccupied(side)) continue;
                    var frame = compositionFrames[(int)StageOf(from)];
                    var x = side == "left" ? Math.Max(frame.X + Layout.LabelInset, Math.Min(from.X, to.X) - Layout.PortInset)
                        : Math.Min(frame.X + frame.Width - Layout.LabelInset, Math.Max(from.X + from.Width, to.X + to.Width) + Layout.PortInset);
                    if (compositionFrames.Any(other => Math.Abs(x - other.X) < Layout.LabelInset || Math.Abs(x - (other.X + other.Width)) < Layout.LabelInset)) continue;
                    AddBypass(flow, side, x);
                }
            }
        }
        bool AddBypass(JsonObject flow, string side, double rail, Pt? startAt = null, Pt? endAt = null)
        {
            var start = startAt ?? Geometry.Anchor(NodeOf(flow.Str("from"))!, side);
            var end = endAt ?? Geometry.Anchor(NodeOf(flow.Str("to"))!, side);
            List<Pt> points = side is "bottom" or "top" ? [start, new(start.X, rail), new(end.X, rail), end]
                : [start, new(rail, start.Y), new(rail, end.Y), end];
            if (!Geometry.RouteHonorsEndpointSides(points, side, side) || IntrudesNode(flow, points)
                || Length(points) > routes.Get(flow)!.Length * 1.38) return false;
            var index = routable.FindIndex(other => ReferenceEquals(other, flow));
            if (routable.Where((other, i) => !ReferenceEquals(other, flow) && IntersectionCount(points, routes.Get(other)!.Points)
                > crossedPairs.Get(Math.Min(index, i) * routable.Count + Math.Max(index, i))).Any()) return false;
            options.Add(new(flow, side, rail, points));
            return true;
        }
        var compactOptions = automaticShowcase ? CompactBottomBypasses(routes) : [];
        LabelPlacement? FinishLabels(JsSet<JsonObject> detached, Channels? channels)
        {
            var next = LabelOwnership.PlaceDetachedLabels(detached, routes, [.. nodes.Values], resolvedLabelRects, viewBox, channels);
            if (next.Select((rect, index) => ReferenceEquals(rect, resolvedLabelRects[index])).All(same => same)) return null;
            try { ctx.Diagnostics.WithIsolatedRecording(() => { ValidateDataflow(next); return true; }); }
            catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { return null; }
            for (var index = 0; index < next.Count; index++)
            {
                var rect = next[index];
                if (ReferenceEquals(rect, resolvedLabelRects[index])) continue;
                resolvedLabelRects[index] = rect;
                resolvedLabelPoints.Set(rect.Relation, AnchorOf(rect));
                routes.Get(rect.Relation)!.Rect = rect;
            }
            measuredNodeEditGeometry = null;
            return new(RenderSvg(), scene.MeasureNodeEditGeometry ? NodeEditGeometryOf() : null);
        }
        capture!.RowPlan = crossings > 0 && compareRows ? new(authoredNodes, routable, crossedFlows, crossings) : null;
        if (roundedDiagonals.Any(flow => !resolvedCrossoverFlows.Has(flow)))
        {
            capture.RenderRoundedCrossovers = () =>
            {
                foreach (var flow in roundedDiagonals) resolvedCrossoverFlows.Add(flow);
                return RenderSvg();
            };
        }
        capture.Boxes = nodes;
        capture.CrossedFlows = crossedFlows;
        capture.Contested = contested;
        (capture.MergedTurns, capture.TouchingTurns) = (mergedTurns, touchingTurns);
        (capture.Counterflows, capture.RoundedDiagonals) = (counterflows, roundedDiagonals);
        capture.FinishLabels = FinishLabels;
        capture.CornerOptions = () => CornerBypasses(routes, crossedFlows, TerminalUses);
        capture.TerminalOptions = mode => TerminalBypasses(routes, crossedFlows, TerminalUses, mode);
        capture.Crossings = crossings;
        capture.CrossedPairs = crossedPairs;
        capture.Bends = bends;
        capture.Routes = routes;
        capture.Options = options;
        capture.CompactOptions = compactOptions;
        capture.Width = viewBox[0];
        capture.Height = viewBox[1];
        return true;
    }

    // Change just one terminal after other routes settle. Keep the opposite
    // endpoint and all unrelated ports in their original slots.
    List<Proposal> TerminalBypasses(JsMap<JsonObject, RouteMetrics> routes, JsMap<JsonObject, List<JsonObject>> peers, Func<string, string, bool> terminalUses, string mode)
    {
        var straighten = mode != "bypass";
        var options = new List<(Proposal Option, double Saved)>();
        double? extraLength = null;
        void Offer(JsonObject flow, string fromSide, string toSide, List<Pt> points, int labelSegment, List<JsonObject>? release = null)
        {
            var route = routes.Get(flow)!;
            if (straighten && points.Count > 2)
            {
                extraLength ??= Math.Min(Layout.ColGap, 0.08 * routes.Values.Aggregate(0.0, (sum, r) => sum + r.Length));
                if (Length(points) > route.Length + extraLength || Length(points) > 1.35 * Length([points[0], points[^1]])) return;
            }
            if (!Geometry.RouteHonorsEndpointSides(points, fromSide, toSide) || IntrudesNode(flow, points)
                || Length(points) > 1.5 * Length([points[0], points[^1]])
                || routable.Any(peer => !ReferenceEquals(flow, peer) && IntersectionCount(points, routes.Get(peer)!.Points)
                    > (straighten ? IntersectionCount(route.Points, routes.Get(peer)!.Points) : 0))) return;
            var saved = ReadingCost(flow, route.Points) - ReadingCost(flow, points);
            if (saved > 0) options.Add((new(flow, points) { Sides = (fromSide, toSide), LabelSegment = labelSegment, Release = release ?? [] }, saved));
        }
        bool FreeSlot(JsonObject flow, Box node, string side, Pt point)
        {
            if (!Geometry.PortHasCornerClearance(node, side, point)) return false;
            bool Close(Pt port) => Math.Abs(point.Y - port.Y) < Layout.LabelH;
            foreach (var (other, route) in routes.Entries)
            {
                if (ReferenceEquals(other, flow)) continue;
                if (other.From() == node.Id && route.Sides.FromSide == side && Close(route.Points[0])) return false;
                if (other.To() == node.Id && route.Sides.ToSide == side && Close(route.Points[^1])) return false;
            }
            return true;
        }
        foreach (var (flow, route) in routes.Entries)
        {
            if (HasPinnedFlowGeometry(flow)) continue;
            Box from = nodes.Get(flow.From())!, to = nodes.Get(flow.To())!;
            var direction = to.Stage() - from.Stage();
            var (facing, back) = direction > 0 ? ("right", "left") : ("left", "right");
            if (route.Sides.FromSide != facing || route.Sides.ToSide != back) continue;
            if (straighten)
            {
                // A free top or bottom port can reach a gap between rows
                // directly. Try the horizontal run with either or both ends
                // vertical, preserving the existing slot at any busy end.
                if (mode == "gap")
                {
                    if (route.Bends < 4 || Math.Abs(direction) < 2) continue;
                    var gaps = Layout.RowTops.Select((y, i) => i > 0 ? (y + Layout.RowTops[i - 1] + from.Height) / 2 : y - 18).ToList();
                    gaps.Add(Js.MaxOf(nodes.Values.Select(node => node.Y + node.Height)) + 18);
                    var offset = Sign(direction) * (Layout.StageW / 2 + 16);
                    foreach (var y in gaps)
                    {
                        if (y > viewBox[1] - Layout.StageBottomPad - 6) continue;
                        string start = y < from.Y ? "top" : "bottom", end = y < to.Y ? "top" : "bottom";
                        Pt a = Geometry.Anchor(from, start), b = Geometry.Anchor(to, end);
                        var freeStart = Math.Abs(y - a.Y) >= 18 && !terminalUses(from.Id, start);
                        var freeEnd = Math.Abs(y - b.Y) >= 18 && !terminalUses(to.Id, end);
                        if (freeStart && freeEnd) Offer(flow, start, end, [a, new(a.X, y), new(b.X, y), b], 1);
                        if (freeStart)
                        {
                            var (x, tip) = (to.Cx - offset, route.Points[^1]);
                            Offer(flow, start, back, [a, new(a.X, y), new(x, y), new(x, tip.Y), tip], 1);
                        }
                        if (freeEnd)
                        {
                            var (x, tail) = (from.Cx + offset, route.Points[0]);
                            Offer(flow, facing, end, [tail, new(x, tail.Y), new(x, y), new(b.X, y), b], 2);
                        }
                    }
                    continue;
                }
                // Two spread faces can force a four-turn bridge for a tiny
                // height difference. Now all occupied slots are known. Move
                // only one end, leaving a full label height to either neighbour.
                if (route.Bends < 4 || direction == 0 || from.Cy != to.Cy) continue;
                var (first, last) = (route.Points[0], route.Points[^1]);
                var delta = Math.Abs(first.Y - last.Y);
                if (delta == 0 || delta >= Layout.LabelH) continue;
                Pt target = new(last.X, first.Y), source = new(first.X, last.Y);
                if (FreeSlot(flow, to, back, target)) Offer(flow, facing, back, [first, target], 0);
                else if (FreeSlot(flow, from, facing, source)) Offer(flow, facing, back, [source, last], 0);
                continue;
            }
            if (Math.Abs(direction) != 1) continue;
            // A detour already doubling back past the source can start on its
            // free back face and leave the final horizontal leg for the caption.
            if (route.Bends >= 4 && !terminalUses(from.Id, back))
            {
                var (start, end) = (Geometry.Anchor(from, back), route.Points[^1]);
                var x = start.X - direction * 16;
                List<Pt> points = [start, new(x, start.Y), new(x, end.Y), end];
                if (route.Points.Any(point => direction * (point.X - start.X) < 0) && Length(points) < route.Length) Offer(flow, back, back, points, 2);
            }
            // Two links at an intervening hub can block the entire near side
            // of the target. Use the far gutter and enter through the row gap.
            if (route.Bends != 2 || peers.Get(flow) is not { Count: >= 2 } crossed) continue;
            {
                var down = to.Cy > from.Cy;
                var side = down ? "top" : "bottom";
                if (terminalUses(to.Id, side)) continue;
                var hub = new[] { crossed[0].From(), crossed[0].To() }.Select(id => nodes.Get(id)!).FirstOrDefault(node =>
                    node.Stage() == to.Stage() && node.Cy > Math.Min(from.Cy, to.Cy) && node.Cy < Math.Max(from.Cy, to.Cy)
                    && crossed.All(other => other.From() == node.Id || other.To() == node.Id));
                if (hub is null) continue;
                var frame = compositionFrames[(int)to.Stage()];
                var x = direction > 0 ? (hub.X + hub.Width + frame.X + frame.Width) / 2 : (hub.X + frame.X) / 2;
                var y = down ? hub.Y + hub.Height + 16 : hub.Y - 16;
                var (start, end) = (route.Points[0], Geometry.Anchor(to, side));
                Offer(flow, facing, side, [start, new(x, start.Y), new(x, y), new(end.X, y), end], 0,
                    crossed.Where(other => !HasPinnedFlowGeometry(other) && routes.Get(other)!.Bends == 0).ToList());
            }
        }
        Js.Sort(options, (a, b) => b.Saved - a.Saved);
        return options.Take(2).Select(item => item.Option).ToList();
    }

    // Opposing elbows can share a short horizontal segment. When rounded
    // they cross even though the square grid reports no intersection.
    // Use a free outer corner only if it also clears another crossing.
    IEnumerable<Proposal> CornerBypasses(JsMap<JsonObject, RouteMetrics> routes, JsMap<JsonObject, List<JsonObject>> crossed, Func<string, string, bool> terminalUses)
    {
        if (crossed.Count == 0) yield break;
        var elbows = routes.Entries.Where(entry => DataflowTracks.Elbow(entry.Value.Points)).ToList();
        foreach (var (flow, route) in elbows)
        {
            if (!crossed.Has(flow) || HasPinnedFlowGeometry(flow)) continue;
            Box from = nodes.Get(flow.From())!, to = nodes.Get(flow.To())!;
            if (Math.Abs(from.Stage() - to.Stage()) != 1 || from.Row() == to.Row()) continue;
            if (!elbows.Any(entry => !new[] { flow.From(), flow.To() }.Any(id => id == entry.Key.From() || id == entry.Key.To())
                && !crossed.Get(flow)!.Any(other => ReferenceEquals(other, entry.Key))
                && CrossingElbows(route.Points, entry.Value.Points))) continue;
            foreach (var (outer, tip) in new[] { (from, to), (to, from) })
            {
                string side = outer.Cx < tip.Cx ? "left" : "right", end = outer.Cy < tip.Cy ? "bottom" : "top";
                if (terminalUses(outer.Id, side) || terminalUses(tip.Id, end)) continue;
                Pt a = Geometry.Anchor(outer, side), b = Geometry.Anchor(tip, end);
                // The last curve can consume a quarter of the approach. Leave
                // nine marker widths of straight shaft after the curve.
                var approach = Math.Ceiling(12 * route.MarkerScale);
                var x = a.X + (side == "left" ? -1 : 1) * Math.Max(18, ReferenceEquals(outer, to) ? approach : 0);
                var y = b.Y + (end == "top" ? -1 : 1) * Math.Max(20, ReferenceEquals(tip, to) ? approach : 0);
                var frame = compositionFrames[(int)outer.Stage()];
                if (x < frame.X + 6 || x > frame.X + frame.Width - 6) continue;
                List<Pt> points = [a, new(x, a.Y), new(x, y), new(b.X, y), b];
                var sides = ReferenceEquals(outer, from) ? (FromSide: side, ToSide: end) : (FromSide: end, ToSide: side);
                if (ReferenceEquals(outer, to)) points.Reverse();
                if (Length(points) > Math.Min(route.Length + 2 * Layout.StageW, 1.35 * Length([a, b]))
                    || IntrudesNode(flow, points) || !Geometry.RouteHonorsEndpointSides(points, sides.FromSide, sides.ToSide)
                    || routable.Any(peer => !ReferenceEquals(flow, peer) && IntersectionCount(points, routes.Get(peer)!.Points) > 0)) continue;
                yield return new(flow, points) { Sides = sides, Corner = true, LabelSegment = ReferenceEquals(outer, from) ? 1 : 2 };
            }
        }
    }

    // Long detours from the first routing pass can become unnecessary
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

    // geometryMatches over footprint: `JSON.stringify` equality of `[lx, ly, width, height, lines]` (undefined rect).
    static string Footprint(LabelRect? rect) => rect is null ? "\0undefined"
        : $"[{JsonNumber(rect.Lx)},{JsonNumber(rect.Ly)},{JsonNumber(rect.Width)},{JsonNumber(rect.Height)},"
            + (rect.Lines is null ? "null" : "[" + string.Join(",", rect.Lines.Select(line => System.Text.Json.JsonSerializer.Serialize(line))) + "]") + "]";


    bool BypassInkIsClear(JsMap<JsonObject, RouteMetrics> routes, JsMap<JsonObject, LabelRect> labels)
    {
        var baselineRoutes = probe!.Baseline.Routes!;
        var rounded = probe.Proposal.Caption is not null || probe.Proposal.Counterflow || probe.Proposal.Corner;
        var paths = new JsMap<JsonObject, RouteInk>();
        foreach (var (flow, route) in routes.Entries)
            paths.Set(flow, RouteProposalClearance.PrepareRouteInk(rounded ? ConnectorStyle.ConnectorPathSegments(route.Points) : Commands(route.Points), route.Stroke, route.MarkerScale));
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
            // Only the corner proposal places its own caption on the outer
            // shaft. Keep all foreign labels and arrowheads clear.
            var checkWholeRoute = inkChanged || labelMoved;
            var checkedLabels = checkWholeRoute ? labels.Entries.ToList() : movedLabels;
            if (!checkWholeRoute && checkedLabels.Count == 0) continue;
            var wasOnRoute = previous.Rect is { } previousRect && SegmentsOf(previous.Points).Any(segment => Geometry.SegmentIntersectsRect(segment, previousRect));
            var onRail = probe.Proposal.Corner && ReferenceEquals(flow, probe.Flow) && routes.Get(flow)!.Rect?.Lx == route.Points[probe.Proposal.LabelSegment!.Value].X;
            if (!RouteProposalClearance.RouteInkStaysClear(paths.Get(flow)!, flow.Str("from"), flow.Str("to"),
                checkWholeRoute ? components : [], checkWholeRoute ? compositionFrames : [],
                checkedLabels.Select(entry => new RouteInkLabel(entry.Value, ReferenceEquals(entry.Key, flow), ReferenceEquals(flow, probe.Flow) ? onRail : wasOnRoute)),
                viewBox, requireMarkerStub: routeMoved)) return false;
        }
        return true;
    }
}
