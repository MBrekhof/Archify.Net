using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-labels.mjs at v3.3.5, createDataflowLabels. A probe build keeps every baseline plate but the probe flow's and
// skips the corridor, alignment, rail, wrap and joint repairs (`automaticShowcase && !probe`).
internal sealed partial class DataflowCompilation
{
    static readonly string[] LabelPinKeys = ["labelAt", "labelDx", "labelDy", "labelSegment"];

    readonly JsMap<JsonObject, Pt> resolvedLabelPoints = new();
    readonly JsSet<JsonObject> twoLineOcclusions = new();
    List<LabelRect> initialLabelRects = [];
    List<Frame> compositionFrames = [];
    List<LabelRect> resolvedLabelRects = [];

    // :17-36 The legacy two-point anchor is relative to the source's y coordinate.
    // On an automatic vertical flow that places the label inside the source.
    // Start in the inter-node corridor; explicit offsets retain their old anchor.
    Pt LabelPointFor(JsonObject flow, IReadOnlyList<Pt> points)
    {
        if (probe is not null && ReferenceEquals(probe.Flow, flow) && probe.Side is "left" or "right")
        {
            var (width, height) = LabelCapacity.FlowLabelSize(flow);
            var sign = probe.Side == "left" ? 1 : -1;
            var gap = Math.Max(6, FlowStrokeWidth(flow) / 2 + 4);
            return new(probe.Rail + sign * (width / 2 + gap), (points[0].Y + points[^1].Y - height) / 2 + 11);
        }
        if (automaticShowcase && !Truthy(flow.Str("classification")) && points.Count == 2 && points[0].X == points[1].X
            && !LabelPinKeys.Any(flow.ContainsKey))
        {
            var anchor = new Pt(points[0].X, (points[0].Y + points[1].Y) / 2 - 10);
            var (width, height) = LabelCapacity.FlowLabelSize(flow);
            var rect = new Rect(anchor.X - width / 2, anchor.Y - 11, width, height);
            // Sibling flows share a fixed source-side corridor. Keep the old search
            // anchor if a sibling occupies the midpoint; interior routes from other
            // nodes can still move during the later label/corridor repair.
            if (routable.All(other => ReferenceEquals(other, flow) || other.Str("from") != flow.Str("from") || SegmentsOf(PathFor(other).Points)
                .All(segment => (Geometry.SegmentRectClearanceWithin(segment, rect, 4) ?? 0) + 0.0001 >= 4))) return anchor;
        }
        return Geometry.LabelPoint(flow, points);
    }

    // :38-43
    static bool ExtraLabelLineMasksRoute(LabelRect rect, IReadOnlyList<Pt> points)
    {
        if (rect.Height <= Layout.LabelH) return false;
        var segments = SegmentsOf(points);
        var oneLine = new Rect(rect.X, rect.Y, rect.Width, Layout.LabelH);
        return segments.Any(segment => Geometry.SegmentIntersectsRect(segment, rect)
            && !Geometry.SegmentIntersectsRect(segment, oneLine));
    }

    // :71-77 Routing depends on node geometry and canvas width, so its actual footprint
    // can determine height without another copy of routeVia's preset rules.
    double HeightForLabels(IReadOnlyList<LabelRect> labels)
    {
        var geometryBottom = Js.MaxOf([.. nodes.Values.Select(node => node.Y + node.Height), .. routable.SelectMany(flow => PathFor(flow).Points.Select(point => point.Y))], 0);
        var contentBottom = Js.MaxOf(labels.Select(rect => rect.Y + rect.Height), geometryBottom);
        return Math.Max(360, Math.Ceiling(contentBottom + 24 + Layout.StageBottomPad));
    }

    // :78-82
    void FitAutomaticWidthToLabels(IReadOnlyList<LabelRect> labels)
    {
        if (meta["viewBox"].Truthy()) return;
        var labelRight = Js.MaxOf(labels.Select(rect => rect.X + rect.Width), 0);
        viewBox[0] = Math.Max(viewBox[0], Math.Ceiling(labelRight + 24));
    }

    // :446, :464 `frame.height = …` in place; Frame is a record, so the element is replaced.
    void RefitFrameHeights()
    {
        for (var index = 0; index < compositionFrames.Count; index++)
            compositionFrames[index] = compositionFrames[index] with { Height = viewBox[1] - Layout.StageY - Layout.StageBottomPad };
    }

    // :8-476 createDataflowLabels: its construction-time phases, in order.
    void CreateLabels()
    {
        // :47-68
        initialLabelRects = [];
        for (var relationIndex = 0; relationIndex < flows.Count; relationIndex++)
        {
            var flow = flows[relationIndex];
            if (!Truthy(flow.Str("label")) || !Has(flow.Str("from")) || !Has(flow.Str("to"))) continue;
            if (probe is not null && (!ReferenceEquals(flow, probe.Flow) || probe.Side == "top"))
            {
                if (probe.Baseline.Routes!.Get(flow)?.Rect is { } baselineRect)
                {
                    initialLabelRects.Add(Lowered(baselineRect));   // `{ ...rect, ly: rect.ly - 1 }`
                    continue;
                }
            }
            var (lx, ly) = LabelPointFor(flow, PathFor(flow).Points);
            var (width, height) = LabelCapacity.FlowLabelSize(flow);
            // The shared placer uses a 10px baseline inset; Dataflow masks use 11px.
            // Adapt the baseline so it tests exactly the rectangle we later render.
            var rect = new LabelRect
            {
                Relation = flow, RelationIndex = relationIndex, Label = flow.Str("label"),
                X = lx - width / 2, Y = ly - 11, Width = width, Height = height, Lx = lx, Ly = ly - 1,
            };
            // Only repair the additional footprint of an unpinned second line. A
            // single-line plate may intentionally interrupt its own route, especially
            // on a vertical segment; that established placement remains authoritative.
            if (Truthy(flow.Str("classification")) && !LabelPinKeys.Any(flow.ContainsKey))
            {
                if (ExtraLabelLineMasksRoute(rect, PathFor(flow).Points)) twoLineOcclusions.Add(flow);
            }
            initialLabelRects.Add(rect);
        }
        // Give the shared placer room for complete initial plates before its search;
        // width growth here does not recompute the measured nodes or cached routes.
        FitAutomaticWidthToLabels(initialLabelRects);
        if (automaticShowcase) viewBox[1] = HeightForLabels(initialLabelRects)
            + Js.MaxOf(initialLabelRects.Select(rect => rect.Height - Layout.LabelH), 0);

        compositionFrames = stages.Select(StageFrame).ToList();
        // :90-113
        resolvedLabelRects = (automaticShowcase
            ? AutomaticLabels.PlaceAutomaticLabels(initialLabelRects, RoutesForPlacement(), Components(), Titles(), viewBox,
                placementBottom: PlacementBottom, maxOwnRouteDistance: Layout.MaxOwnRouteDistance,
                canMove: rect => probe is null || ReferenceEquals(rect.Relation, probe.Flow))
            : initialLabelRects).Select(rect =>
        {
            // Dataflow has compact 16px plates. Permit one clearance gutter beyond
            // two plate heights (36px), which covers a label immediately above a node,
            // while rejecting a collision-free island far from the labelled route.
            var ownPoints = PathFor(rect.Relation).Points;
            var nearby = SegmentsOf(ownPoints).Any(segment =>
                (Geometry.SegmentRectClearanceWithin(segment, rect, Layout.MaxOwnRouteDistance) ?? 0) <= Layout.MaxOwnRouteDistance);
            var original = initialLabelRects.First(label => ReferenceEquals(label.Relation, rect.Relation));
            var kept = nearby ? rect : original;
            var resolved = Raised(kept);
            if (automaticShowcase) resolvedLabelPoints.Set(rect.Relation, AnchorOf(resolved));
            return resolved;
        }).ToList();

        RepairTwoLineLabels();

        // Labels may occupy the only useful part of an inter-stage corridor after
        // ordinary routing has finished. Try shifting one interior segment past the
        // actual plate, then re-place only the labels that this move obstructs. Valid
        // labels keep their positions. Endpoint geometry and authored controls remain
        // authoritative, and every accepted route clears all final foreign labels.
        if (automaticShowcase && probe is null) RepairLabelsAndCorridors();

        // Only after routes settle, try two complete rows for an unresolved wide
        // label. Keep the plate immediately beside its own arrow, with every other
        // route and label fixed; an empty island above a node is not a useful slot.
        if (automaticShowcase && probe is null) WrapBlockedLabels();

        // A shared placement search may retain an unpinned original plate when none
        // of its candidates fit the compact width. Include every final rendered plate
        // without moving nodes, routes or labels; an authored canvas remains fixed.
        FitAutomaticWidthToLabels(resolvedLabelRects);
        // A bounded label move may also extend below the initial route footprint.
        if (automaticShowcase)
        {
            viewBox[1] = HeightForLabels(resolvedLabelRects);
            RefitFrameHeights();
        }

        // Resolve a remaining label and its occupied corridors as one proposal.
        // Earlier valid placements and authored geometry remain authoritative.
        if (automaticShowcase && probe is null) RepairJointLabelRoutes();

        // :468-474 automatic/automatic proper crossings get halos.
        if (automaticShowcase)
        {
            for (var index = 0; index < routable.Count; index++)
            {
                var left = routable[index];
                foreach (var right in routable.Skip(index + 1))
                {
                    if (!Related(left, right) && SupportsAutomaticCrossover(left) && SupportsAutomaticCrossover(right) && Crosses(left, right))
                    {
                        resolvedCrossoverFlows.Add(left);
                        resolvedCrossoverFlows.Add(right);
                    }
                }
            }
        }
    }

    // :115-169 The ordinary shared placer allows a plate to interrupt its own connector.
    // For the second-line defect above, keep the complete plate beside the route
    // instead. This local search freezes all other labels and authored geometry,
    // and uses the same node/title/label/other-route checks as ordinary placement.
    void RepairTwoLineLabels()
    {
        for (var index = 0; index < resolvedLabelRects.Count; index++)
        {
            var rect = resolvedLabelRects[index];
            if (!twoLineOcclusions.Has(rect.Relation)) continue;
            var ownPoints = PathFor(rect.Relation).Points;
            if (!SegmentsOf(ownPoints).Any(segment => Geometry.SegmentIntersectsRect(segment, rect))) continue;
            var original = initialLabelRects.First(label => ReferenceEquals(label.Relation, rect.Relation));
            var extraHeight = original.Height - Layout.LabelH;
            var preferred = original.Clone();
            preferred.Y = original.Y - extraHeight;
            preferred.Ly = (original.Ly ?? double.NaN) - extraHeight;
            // `components: [...nodes.values(), ...ownRouteBands]`: the placer reads components as rects only.
            var ownRouteBands = SegmentsOf(ownPoints).Select(segment => new Box
            {
                Id = "", Source = new JsonObject(),
                X = Math.Min(segment.Start.X, segment.End.X) - 2, Y = Math.Min(segment.Start.Y, segment.End.Y) - 2,
                Width = Math.Abs(segment.End.X - segment.Start.X) + 4, Height = Math.Abs(segment.End.Y - segment.Start.Y) + 4,
            });
            var labels = resolvedLabelRects.Select((other, otherIndex) => otherIndex == index ? preferred : PinnedCopy(other)).ToList();
            var routes = RoutesForPlacement();
            var titles = Titles();
            var replacement = AutomaticLabels.PlaceAutomaticLabels(labels, routes, [.. nodes.Values, .. ownRouteBands], titles, viewBox,
                placementBottom: PlacementBottom, keepFallbackNearRoute: true, maxOwnRouteDistance: Layout.MaxOwnRouteDistance)[index];
            // An exhausted shared search returns its supplied preferred rect. That is
            // not proof of a safe replacement: preserve the previously accepted label
            // if the complete footprint cannot fit near its connector without collisions.
            var clear = replacement.X >= 0 && replacement.Y >= 0
                && replacement.X + replacement.Width <= viewBox[0]
                && replacement.Y + replacement.Height <= PlacementBottom
                && !nodes.Values.Select(node => (Rect)node).Concat(titles).Any(obstacle => Geometry.RectsOverlap(replacement, obstacle, 2))
                && !resolvedLabelRects.Where((_, otherIndex) => otherIndex != index).Any(other => Geometry.RectsOverlap(replacement, other, 2))
                && routes.All(route => SegmentsOf(route.Points).All(segment => (Geometry.SegmentRectClearanceWithin(segment, replacement, 4) ?? 0) >= 4))
                && SegmentsOf(ownPoints).Any(segment => (Geometry.SegmentRectClearanceWithin(segment, replacement, Layout.MaxOwnRouteDistance) ?? 0) <= Layout.MaxOwnRouteDistance);
            if (!clear) continue;
            var resolved = Raised(replacement);
            resolvedLabelRects[index] = resolved;
            resolvedLabelPoints.Set(rect.Relation, AnchorOf(resolved));
        }
    }

    // :176-422 the corridor, alignment and rail repairs (`automaticShowcase && !probe`).
    void RepairLabelsAndCorridors()
    {
        var titles = Titles();
        const double labelGap = 4;
        // Bound the complete candidate checks, including rejected geometry, across
        // the diagram. Each accepted move clears one route's label collisions.
        var attempts = 0;
        bool NearOwnRoute(LabelRect rect, IReadOnlyList<Pt> points) => SegmentsOf(points)
            .Any(segment => (Geometry.SegmentRectClearanceWithin(segment, rect, Layout.MaxOwnRouteDistance) ?? 0) <= Layout.MaxOwnRouteDistance);
        bool MasksLabel(IReadOnlyList<Pt> points, LabelRect rect) => SegmentsOf(points)
            .Any(segment => (Geometry.SegmentRectClearanceWithin(segment, rect, labelGap) ?? 0) + 0.0001 < labelGap);
        bool OverlapsNode(LabelRect rect) => nodes.Values.Any(node => Geometry.RectsOverlap(rect, node, -2));
        // A label left inside a node does not mask the route occupying its usable
        // slot. Probe a nearby node-clear slot with the other labels fixed. These
        // are search targets only: accept a corridor move after placing every label
        // against the real routes, including resolving the original node overlap.
        var slotProbes = 0;
        var blockedLabelSlots = new List<LabelRect>();
        for (var index = 0; index < resolvedLabelRects.Count; index++)
        {
            var rect = resolvedLabelRects[index];
            if (slotProbes >= 16 || LabelPinKeys.Any(rect.Relation.ContainsKey) || !OverlapsNode(rect)) continue;
            slotProbes++;
            var labels = resolvedLabelRects.Select((other, otherIndex) => otherIndex == index ? Lowered(other) : PinnedCopy(other)).ToList();
            var placedProbe = AutomaticLabels.PlaceAutomaticLabels(labels, [new LabelRoute(rect.RelationIndex!.Value, PathFor(rect.Relation).Points)],
                Components(), titles, viewBox, placementBottom: PlacementBottom, maxOwnRouteDistance: Layout.MaxOwnRouteDistance)[index];
            if (!ReferenceEquals(placedProbe, labels[index])) blockedLabelSlots.Add(placedProbe);
        }
        foreach (var flow in routable)
        {
            if (attempts >= 16) break;
            if (!SupportsAutomaticCrossover(flow) || LabelPinKeys.Any(flow.ContainsKey)) continue;
            var current = Geometry.NormalizeRoutePoints(PathFor(flow).Points);
            var pendingSlots = blockedLabelSlots.Where(slot => OverlapsNode(
                resolvedLabelRects.First(rect => ReferenceEquals(rect.Relation, slot.Relation)))).ToList();
            var blocked = resolvedLabelRects.Concat(pendingSlots)
                .Where(rect => !ReferenceEquals(rect.Relation, flow) && MasksLabel(current, rect)).ToList();
            if (blocked.Count == 0) continue;
            var candidates = new JsMap<string, List<Pt>>();
            foreach (var rect in blocked)
            {
                for (var index = 1; index < current.Count - 2; index++)
                {
                    var (start, end) = (current[index], current[index + 1]);
                    if ((Geometry.SegmentRectClearanceWithin(new(start, end), rect, labelGap) ?? 0) + 0.0001 >= labelGap) continue;
                    var axis = start.X == end.X ? 0 : start.Y == end.Y ? 1 : -1;
                    if (axis == -1) continue;
                    var (low, size) = axis == 0 ? (rect.X, rect.Width) : (rect.Y, rect.Height);
                    foreach (var coordinate in new[] { low - labelGap, low + size + labelGap })
                    {
                        var points = current.ToList();
                        points[index] = With(points[index], axis, coordinate);
                        points[index + 1] = With(points[index + 1], axis, coordinate);
                        // Do not reverse either neighbouring segment into a doubled-back
                        // path. A zero-length neighbour can be removed by normalization.
                        if (new[] { index - 1, index + 1 }.Any(k =>
                            (current[k + 1].X - current[k].X) * (points[k + 1].X - points[k].X)
                            + (current[k + 1].Y - current[k].Y) * (points[k + 1].Y - points[k].Y) < 0)) continue;
                        var normalized = Geometry.NormalizeRoutePoints(points);
                        candidates.Set(PointsKey(normalized), normalized);   // first key position wins
                    }
                }
            }
            var (fromSide, toSide) = FlowSides(flow);
            var oldCrossings = Unrelated(flow).Select(other => (Other: other, Count: IntersectionCount(current, PathFor(other).Points))).ToList();
            var oldCost = ReadingCost(flow, current);
            var ranked = candidates.Values.Select(points => (Points: points, Cost: ReadingCost(flow, points))).ToList();
            Js.Sort(ranked, (a, b) => a.Cost - b.Cost);
            foreach (var (points, cost) in ranked)
            {
                if (attempts >= 16) break;
                attempts++;
                // At most two bend-costs of extra distance; never add bends, crossings,
                // self-overlaps, shared corridors or a new route through a node.
                if (points.Count > current.Count || cost > oldCost + 96 || FoldsBack(points)
                    || !Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                    || points.Any(p => p.X < 0 || p.Y < 0 || p.X > viewBox[0] || p.Y > PlacementBottom)
                    || IntrudesNode(flow, points) || SharesCorridor(flow, points)
                    || Geometry.CollectRouteRhythmIssues([new RoutedRelation(points)]).Count > 0
                    || Geometry.CollectBorderRuns([new RoutedRelation(points)], compositionFrames).Count > 0
                    || oldCrossings.Any(entry =>
                    {
                        var nextCount = IntersectionCount(points, PathFor(entry.Other).Points);
                        return nextCount > entry.Count || (nextCount > 0 && !SupportsAutomaticCrossover(entry.Other));
                    })) continue;
                var labels = resolvedLabelRects.Select(Lowered).ToList();
                var routes = flows.Select((other, relationIndex) => (other, relationIndex))
                    .Where(e => Has(e.other.Str("from")) && Has(e.other.Str("to")))
                    .Select(e => new LabelRoute(e.relationIndex, ReferenceEquals(e.other, flow) ? points : PathFor(e.other).Points)).ToList();
                var placed = AutomaticLabels.PlaceAutomaticLabels(labels, routes, Components(), titles, viewBox,
                    placementBottom: PlacementBottom, maxOwnRouteDistance: Layout.MaxOwnRouteDistance);
                if (placed.Any(rect => !ReferenceEquals(rect.Relation, flow) && MasksLabel(points, rect))) continue;
                if (blocked.Any(slot => pendingSlots.Any(pending => ReferenceEquals(pending, slot)) && OverlapsNode(
                    placed.First(rect => ReferenceEquals(rect.Relation, slot.Relation))))) continue;
                if (placed.Where((rect, index) =>
                {
                    var oldPoints = PathFor(rect.Relation).Points;
                    var ownPoints = ReferenceEquals(rect.Relation, flow) ? points : oldPoints;
                    return ((ReferenceEquals(rect.Relation, flow) || !ReferenceEquals(rect, labels[index])) && !NearOwnRoute(rect, ownPoints))
                        || (ExtraLabelLineMasksRoute(rect, ownPoints) && !ExtraLabelLineMasksRoute(labels[index], oldPoints));
                }).Any()) continue;
                pathCache.Set(flow, Routed(points));
                for (var index = 0; index < placed.Count; index++)
                {
                    var resolved = Raised(placed[index]);
                    resolvedLabelRects[index] = resolved;
                    resolvedLabelPoints.Set(placed[index].Relation, AnchorOf(resolved));
                }
                break;
            }
        }
        // Once labels and routes are settled, align only the free endpoint of a
        // short port bridge. Keep other routes and labels fixed so a local straight
        // line cannot trigger a longer detour or hide a neighbouring label.
        var alignmentProbes = 0;
        foreach (var flow in routable)
        {
            if (alignmentProbes >= 16) break;
            if (!SupportsAutomaticCrossover(flow) || LabelPinKeys.Any(flow.ContainsKey)) continue;
            var current = Geometry.NormalizeRoutePoints(PathFor(flow).Points);
            if (current.Count <= 2) continue;
            var index = resolvedLabelRects.FindIndex(rect => ReferenceEquals(rect.Relation, flow));
            if (index < 0) continue;
            var from = NodeOf(flow.Str("from"))!;
            var to = NodeOf(flow.Str("to"))!;
            var (fromSide, toSide) = FlowSides(flow);
            LabelRect? placedLabel = null;
            var aligned = Geometry.AlignAutomaticFacingPorts(flow, from, to, current[0], current[^1], fromSide, toSide, automaticPorts.Get(flow), accept: points =>
            {
                if (alignmentProbes >= 16 || IntrudesNode(flow, points)
                    || Unrelated(flow).Any(other => IntersectionCount(points, PathFor(other).Points) > IntersectionCount(current, PathFor(other).Points))
                    || resolvedLabelRects.Any(rect => !ReferenceEquals(rect.Relation, flow) && MasksLabel(points, rect))) return false;
                foreach (var (node, side, point, original) in new[] { (from, fromSide, points[0], current[0]), (to, toSide, points[1], current[^1]) })
                {
                    if (Js.Hypot(point.X - original.X, point.Y - original.Y) < 0.0001) continue;
                    foreach (var other in routable)
                    {
                        foreach (var field in new[] { "from", "to" })
                        {
                            if (ReferenceEquals(other, flow) || other.Str(field) != node.Id) continue;
                            var otherSides = FlowSides(other);
                            if ((field == "from" ? otherSides.FromSide : otherSides.ToSide) != side) continue;
                            var occupied = field == "from" ? PathFor(other).Points[0] : PathFor(other).Points[^1];
                            if (Js.Hypot(point.X - occupied.X, point.Y - occupied.Y) < 18 - 0.0001) return false;
                        }
                    }
                }
                if (routable.Any(other => !ReferenceEquals(other, flow) && Geometry.CollectAmbiguousCorridors(
                    [new RoutedRelation(points, flow), new RoutedRelation(PathFor(other).Points, other)],
                    includeSharedEndpoints: (_, _) => true).Count > 0)) return false;
                alignmentProbes++;
                var (lx, ly) = LabelPointFor(flow, points);
                var rect = resolvedLabelRects[index];
                var labels = resolvedLabelRects.Select((other, i) =>
                {
                    if (i != index) return PinnedCopy(other);
                    var own = other.Clone();
                    own.X = lx - other.Width / 2;
                    own.Y = ly - 11;
                    own.Lx = lx;
                    own.Ly = ly - 1;
                    return own;
                }).ToList();
                var routes = routable.Select(other => new LabelRoute(FlowIndex(other), ReferenceEquals(other, flow) ? points : PathFor(other).Points)).ToList();
                var candidate = AutomaticLabels.PlaceAutomaticLabels(labels, routes, Components(), titles, viewBox,
                    placementBottom: PlacementBottom, maxOwnRouteDistance: Layout.MaxOwnRouteDistance)[index];
                if (candidate.X < 0 || candidate.Y < 0 || candidate.X + candidate.Width > viewBox[0]
                    || candidate.Y + candidate.Height > PlacementBottom
                    || nodes.Values.Select(node => (Rect)node).Concat(titles).Any(obstacle => Geometry.RectsOverlap(candidate, obstacle, 2))
                    || resolvedLabelRects.Where((_, i) => i != index).Any(other => Geometry.RectsOverlap(candidate, other, 2))
                    || routes.Any(route => route.RelationIndex != rect.RelationIndex && MasksLabel(route.Points, candidate))
                    || !NearOwnRoute(candidate, points)
                    || (ExtraLabelLineMasksRoute(candidate, points) && !ExtraLabelLineMasksRoute(rect, current))) return false;
                placedLabel = Raised(candidate);
                return true;
            });
            if (placedLabel is null) continue;
            pathCache.Set(flow, Routed([aligned.Start, aligned.End]));
            resolvedLabelRects[index] = placedLabel;
            resolvedLabelPoints.Set(flow, AnchorOf(placedLabel));
        }

        MoveChannelRails(titles, NearOwnRoute, MasksLabel);
    }

    sealed record MovableChannel(JsonObject Flow, double LeftStage, double LeftBorder, double RightBorder);

    // :340-421 Only an unpinned preset may move. Every vertical segment in the gap
    // occupies space, including authored rails and waypoints.
    void MoveChannelRails(List<Rect> titles, Func<LabelRect, IReadOnlyList<Pt>, bool> nearOwnRoute, Func<IReadOnlyList<Pt>, LabelRect, bool> masksLabel)
    {
        var movableChannels = new List<MovableChannel>();
        foreach (var flow in routable)
        {
            if (flow.Str("route") != "vertical-channel" || flow["via"].Truthy() || flow.ContainsKey("channelX") || flow.ContainsKey("channelY")
                || LabelPinKeys.Any(flow.ContainsKey)) continue;
            var from = NodeOf(flow.Str("from"))!;
            var to = NodeOf(flow.Str("to"))!;
            var leftStage = Math.Min(StageOf(from), StageOf(to));
            var points = PathFor(flow).Points;
            if (Math.Abs(StageOf(from) - StageOf(to)) != 1 || points.Count != 4 || points[1].X != points[2].X) continue;
            // `compositionFrames[leftStage]` / `[leftStage + 1]`: undefined off the stage list.
            if (!(leftStage >= 0 && leftStage == Math.Floor(leftStage) && leftStage + 1 < compositionFrames.Count)) continue;
            var leftFrame = compositionFrames[(int)leftStage];
            var rightFrame = compositionFrames[(int)leftStage + 1];
            var leftBorder = leftFrame.X + leftFrame.Width;
            var rightBorder = rightFrame.X;
            if (points[1].X < leftBorder || points[1].X > rightBorder) continue;
            movableChannels.Add(new(flow, leftStage, leftBorder, rightBorder));
        }
        // Plan decision 6: `localeCompare` is Js.LocaleCompare (GLOB-001), not an ordinal compare.
        Js.Sort(movableChannels, (a, b) => Js.Or(a.LeftStage - b.LeftStage,
            Js.Or(PathFor(a.Flow).Points[0].Y - PathFor(b.Flow).Points[0].Y,
            Js.Or(PathFor(a.Flow).Points[^1].Y - PathFor(b.Flow).Points[^1].Y,
            Js.Or(Js.LocaleCompare(a.Flow.Str("from")!, b.Flow.Str("from")!),
            Js.Or(Js.LocaleCompare(a.Flow.Str("to")!, b.Flow.Str("to")!),
            Js.Or(Js.LocaleCompare(a.Flow.Str("id") ?? "", b.Flow.Str("id") ?? ""),
            Js.Or(Js.LocaleCompare(a.Flow.Str("label") ?? "", b.Flow.Str("label") ?? ""),
            Js.LocaleCompare(a.Flow.Str("classification") ?? "", b.Flow.Str("classification") ?? "")))))))));
        foreach (var (flow, _, leftBorder, rightBorder) in movableChannels)
        {
            List<Pt> rail = PathFor(flow).Points.GetRange(1, 2);
            var (railX, y1, y2) = (rail[0].X, rail[0].Y, rail[1].Y);
            var halfStroke = FlowStrokeWidth(flow) / 2;
            var occupiedRails = routable.Where(other => !ReferenceEquals(other, flow)).SelectMany(other =>
                SegmentsOf(PathFor(other).Points).Where(segment =>
                    segment.Start.X == segment.End.X && segment.Start.Y != segment.End.Y && segment.Start.X >= leftBorder && segment.Start.X <= rightBorder)
                .Select(segment => new OccupiedRail(other, [segment.Start, segment.End],
                    halfStroke + FlowStrokeWidth(other) / 2 + 2,
                    Math.Min(Math.Max(y1, y2), Math.Max(segment.Start.Y, segment.End.Y))
                        - Math.Max(Math.Min(y1, y2), Math.Min(segment.Start.Y, segment.End.Y)))))
                .Where(other => other.Overlap > 0).ToList();
            var overlaps = occupiedRails.Any(other =>
                (other.Overlap >= 8 && Math.Abs(railX - other.Points[0].X) < other.Clearance)
                || Geometry.CollectAmbiguousCorridors([new RoutedRelation(rail, flow), new RoutedRelation(other.Points, other.Relation)]).Count > 0);
            if (!overlaps) continue;
            var labelIndex = resolvedLabelRects.FindIndex(rect => ReferenceEquals(rect.Relation, flow));
            var borderClearance = halfStroke + 4;
            double[] railBounds = [leftBorder + borderClearance, rightBorder - borderClearance];
            var candidates = CompactCorridors(flow, compositionFrames, railBounds, occupiedRails);
            Js.Sort(candidates, (a, b) => Math.Abs(b[1].X - railX) - Math.Abs(a[1].X - railX));
            foreach (var points in candidates)
            {
                if (points.Count != 4 || points[1].X != points[2].X
                    || routable.Any(other => !ReferenceEquals(other, flow) && IntersectionCount(points, PathFor(other).Points) > 0)
                    || resolvedLabelRects.Any(rect => !ReferenceEquals(rect.Relation, flow) && masksLabel(points, rect))) continue;
                if (labelIndex >= 0)
                {
                    var (lx, ly) = LabelPointFor(flow, points);
                    var rect = resolvedLabelRects[labelIndex];
                    var placementBottom = PlacementBottom;
                    bool LabelFits(LabelRect candidate) => candidate.X >= 0 && candidate.Y >= 0
                        && candidate.X + candidate.Width <= viewBox[0] && candidate.Y + candidate.Height <= placementBottom
                        && !nodes.Values.Select(node => (Rect)node).Concat(titles).Any(obstacle => Geometry.RectsOverlap(candidate, obstacle, 2))
                        && !resolvedLabelRects.Where((_, index) => index != labelIndex).Any(other => Geometry.RectsOverlap(candidate, other, 2))
                        && !routable.Any(other => !ReferenceEquals(other, flow) && masksLabel(PathFor(other).Points, candidate))
                        && nearOwnRoute(candidate, points) && !ExtraLabelLineMasksRoute(candidate, points);
                    var candidateRect = rect.Clone();   // `{ ...rect, x, y, lx, ly }`
                    candidateRect.X = lx - rect.Width / 2;
                    candidateRect.Y = ly - 11;
                    candidateRect.Lx = lx;
                    candidateRect.Ly = ly;
                    if (!LabelFits(candidateRect))
                    {
                        // Moving the rail may leave the default label on its neighbour.
                        // Keep a clear existing plate or search near the moved route.
                        if (LabelFits(rect)) candidateRect = rect;
                        else
                        {
                            var seed = candidateRect.Clone();
                            seed.Ly = ly - 1;
                            var placed = AutomaticLabels.PlaceAutomaticLabels([seed], [new LabelRoute(rect.RelationIndex!.Value, points)],
                                Components(), titles, viewBox, placementBottom: placementBottom, maxOwnRouteDistance: Layout.MaxOwnRouteDistance,
                                requiresPlacement: placedRect => !LabelFits(placedRect), allowsPlacement: LabelFits)[0];
                            candidateRect = Raised(placed);
                            if (!LabelFits(candidateRect)) continue;
                        }
                    }
                    resolvedLabelRects[labelIndex] = candidateRect;
                    resolvedLabelPoints.Set(flow, AnchorOf(candidateRect));
                }
                pathCache.Set(flow, Routed(points));
                break;
            }
        }
    }

    // :427-437 wrapBlockedFlowLabels.
    void WrapBlockedLabels()
    {
        var wrapped = LabelCapacity.WrapBlockedFlowLabels(resolvedLabelRects,
            routable.Select(flow => new LabelRoute(FlowIndex(flow), PathFor(flow).Points)).ToList(),
            Components(), Titles(), viewBox, PlacementBottom);
        for (var index = 0; index < wrapped.Count; index++)
        {
            var rect = wrapped[index];
            if (ReferenceEquals(rect, resolvedLabelRects[index])) continue;
            resolvedLabelRects[index] = rect;
            resolvedLabelPoints.Set(rect.Relation, AnchorOf(rect));
        }
    }

    // :451-466 repairLabelRoutes and the height refit.
    void RepairJointLabelRoutes()
    {
        var (labels, routes) = JointLabelRouting.RepairLabelRoutes(resolvedLabelRects,
            routable.Select(flow => new RoutedRelation(PathFor(flow).Points, flow, FlowIndex(flow))).ToList(),
            Components(), Titles(), compositionFrames, viewBox, PlacementBottom,
            sideFor: flow => { var sides = FlowSides(flow); return (sides.FromSide, sides.ToSide); });
        if (ReferenceEquals(labels, resolvedLabelRects)) return;   // `proposal.labels !== resolvedLabelRects`: list identity
        // `{ points, d }` per route; an unchanged route keeps its points array, so its record (and authored via indices) stays.
        foreach (var route in routes)
            pathCache.Set(route.Relation!, ReferenceEquals(route.Points, PathFor(route.Relation!).Points) ? PathFor(route.Relation!) : Routed(route.Points!));
        for (var index = 0; index < labels.Count; index++)
        {
            var rect = labels[index];
            resolvedLabelRects[index] = rect;
            resolvedLabelPoints.Set(rect.Relation, AnchorOf(rect));
        }
        viewBox[1] = HeightForLabels(resolvedLabelRects);
        RefitFrameHeights();
    }
}
