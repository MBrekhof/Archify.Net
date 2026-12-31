using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-placement.mjs at v3.5.0: the local refinement passes of an automatic composition (alignNearlyFacingCards,
// improveFrameLanes, tryFacingLabelSpacing / reserveFacingLabelSpace, compactJunctions, reflowSmallDiagrams,
// reduceDenseCrossings, balanceFanOutPlacement, compactLateralSubtrees). `state.router = candidate` is `router = ...` and
// `components.set(id, box)` is `components.Set(...)`.
public sealed partial class ArchitectureCompiler
{
    static IEnumerable<Rect> FrameRects(IEnumerable<ArchBoundary> frames) => frames.Select(frame => (Rect)frame);

    static bool HasAuthoredSide(JsonObject conn) => conn.ContainsKey("fromSide") || conn.ContainsKey("toSide");

    ArchScene AlignNearlyFacingCards(ArchScene initial)
    {
        const double routeLengthTolerance = 0.0001;
        if (automaticComposition is null || !whollyInferred || remainingPlacementRoutes == 0 || components.Count > 24) return initial;
        var current = initial;
        var attempts = 6;
        while (attempts != 0 && remainingPlacementRoutes != 0)
        {
            var before = current;
            var previous = MeasureCandidateScene(before);
            var checkLabels = CandidateLabelCheck(before);
            foreach (var (relation, boxes) in PlacementCandidates.NearAlignmentCandidates(before))
            {
                if (attempts == 0 || remainingPlacementRoutes == 0) break;
                attempts -= 1;
                var evaluation = EvaluateCandidateScene(boxes, checkLabels, routingOptions: initial.RoutingOptions, useAllowance: true,
                    checkEnclosures: true, earlyReject: true,
                    canFinish: composed => !composed.ViewBox.Where((size, axis) => size > before.ViewBox[axis]).Any());
                if (evaluation is null) continue;
                var after = evaluation.Next;
                if (after.Routes.Find(route => ReferenceEquals(route.Relation, relation))!.Points.Count != 2
                    || after.Routes.Where((route, index) => route.Points.Count > before.Routes[index].Points.Count).Any()
                    || after.ViewBox.Where((size, axis) => size > before.ViewBox[axis]).Any()
                    || AddsCrossings(previous.Crossings, evaluation.Crossings)
                    || evaluation.Spans.Length > previous.Spans.Length + routeLengthTolerance
                    || evaluation.Budget.RoutesOverSuggestedStretch > previous.Budget.RoutesOverSuggestedStretch
                    || !evaluation.IsValid()) continue;
                current = after;
                router = evaluation.Candidate;
                foreach (var (id, box) in boxes.Entries) components.Set(id, box);
                break;
            }
            if (ReferenceEquals(current, before)) break;
        }
        return current;
    }

    ArchScene ImproveFrameLanes(ArchScene initial)
    {
        const double frameLaneExtentGrowthLimit = 1.025;
        const int frameLaneAttemptLimit = 4;
        const double routeLengthTolerance = 0.0001;
        var frames = initial.Titles.Boundaries;
        if (automaticComposition is null || frames.Count == 0 || frames.Count > 4
            || components.Count > 12 || planningOrder.Count > 18) return initial;
        var measured = MeasureCandidateScene(initial);
        var (baseline, pairs, before, initialArea) = (measured.Budget, measured.Crossings, measured.Spans, measured.Area);
        if (pairs.Count == 0 && baseline.RoutesOverSuggestedBends == 0) return initial;
        var affected = new JsSet<string>();
        foreach (var pair in pairs)
            foreach (var relation in new[] { pair.Relation, pair.Other })
            {
                affected.Add(relation.Str("from") ?? "undefined");
                affected.Add(relation.Str("to") ?? "undefined");
            }
        foreach (var route in initial.Routes)
        {
            if (SceneBudget([route]).RoutesOverSuggestedBends != 0)
            {
                affected.Add(route.Relation.Str("from") ?? "undefined");
                affected.Add(route.Relation.Str("to") ?? "undefined");
            }
        }
        // A detour can be caused by the position of an adjacent external card.
        var framed = new JsSet<string>();
        foreach (var frame in frames)
            foreach (var id in frame.Wraps) framed.Add(id);
        foreach (var conn in planningOrder)
        {
            var (from, to) = (conn.Str("from") ?? "undefined", conn.Str("to") ?? "undefined");
            if (framed.Has(from) && !framed.Has(to) && affected.Has(from)) affected.Add(to);
            if (framed.Has(to) && !framed.Has(from) && affected.Has(to)) affected.Add(from);
        }
        var incoming = new JsMap<string, int>();
        var outgoing = new JsMap<string, int>();
        foreach (var conn in planningOrder)
        {
            var (from, to) = (conn.Str("from") ?? "undefined", conn.Str("to") ?? "undefined");
            incoming.Set(to, (incoming.Has(to) ? incoming.Get(to) : 0) + 1);
            outgoing.Set(from, (outgoing.Has(from) ? outgoing.Get(from) : 0) + 1);
        }
        bool IsChainStep(string id) => incoming.Has(id) && incoming.Get(id) == 1 && outgoing.Has(id) && outgoing.Get(id) == 1;
        var straightChainLinks = new List<int>();
        for (var index = 0; index < initial.Routes.Count; index++)
        {
            var relation = initial.Routes[index].Relation;
            if (before.Spans[index].Bends == 0 && (IsChainStep(relation.Str("from") ?? "undefined") || IsChainStep(relation.Str("to") ?? "undefined")))
                straightChainLinks.Add(index);
        }
        var best = initial;
        Router? bestRouter = null;
        double[] score = [pairs.Count, baseline.RoutesOverSuggestedBends, before.Length];
        var (checkLabels, repairLabels) = CompactionLabels(initial, scene => LabelProblems(scene));
        // Keep a separate routing allowance for small framed scenes.
        // Moving the last card out of the first row can leave that entire
        // row empty. Reclaim the space before routing and checking the move.
        var margin = PlacementOrigin(initial.Boxes, FrameRects(frames));
        foreach (var moved in PlacementCandidates.FrameLanePlacements(initial, planningOrder, affected, boxes => BoundsFor(boxes)).Take(frameLaneAttemptLimit))
        {
            var boxes = inferredStructure ? RefitBoxesToMargin(moved, FrameRects(BoundsFor(moved)), margin, minimumShift: Layout.Margin) : moved;
            routedFrameLaneCandidates += 1;
            var evaluation = EvaluateCandidateScene(boxes, checkLabels, repairFixedCanvas: false, checkEnclosures: true, repairLabels: repairLabels,
                earlyReject: true, canFinish: composed => composed.ViewBox[0] * composed.ViewBox[1] <= initialArea
                    && !composed.ViewBox.Where((size, axis) => size > initial.ViewBox[axis] * frameLaneExtentGrowthLimit).Any());
            if (evaluation is null) continue;
            var (next, nextBudget, spans) = (evaluation.Next, evaluation.Budget, evaluation.Spans);
            var (length, nextSpans) = (spans.Length, spans.Spans);
            if (evaluation.Area > initialArea || next.ViewBox.Where((size, axis) => size > initial.ViewBox[axis] * frameLaneExtentGrowthLimit).Any()
                || straightChainLinks.Any(index => nextSpans[index].Bends != 0
                    || nextSpans[index].Length > before.Spans[index].Length + routeLengthTolerance)) continue;
            var crossings = evaluation.Crossings.Count;
            var order = Js.Or(Js.Or(crossings - score[0], nextBudget.RoutesOverSuggestedBends - score[1]), length - score[2]);
            if (order >= 0 || crossings > pairs.Count || length > before.Length
                || nextBudget.RoutesOverSuggestedBends > baseline.RoutesOverSuggestedBends
                || nextBudget.RoutesOverSuggestedStretch > baseline.RoutesOverSuggestedStretch || !evaluation.IsValid()) continue;
            best = next;
            bestRouter = evaluation.Candidate;
            score = [crossings, nextBudget.RoutesOverSuggestedBends, length];
        }
        if (bestRouter is not null)
        {
            router = bestRouter;
            foreach (var (id, box) in best.Boxes.Entries) components.Set(id, box);
        }
        return best;
    }

    Placed? TryFacingLabelSpacing(ArchScene current, FacingLabelSpacing spacing, List<ArchBoundary> bounds, RouterOptions? routingOptions)
    {
        const double portDebtTolerance = 0.0001;
        var (moved, relations) = (spacing.Moved, spacing.Relations);
        var hasSideFor = routingOptions?.SideFor is not null;
        var evaluation = EvaluateCandidateScene(moved, CandidateLabelCheck(current), bounds, routingOptions, useAllowance: true,
            // Even ordinary gap expansion can shrink fitted text below the desktop floor.
            checkDesktopFloor: true, desktopFloorBaseline: current,
            labelOptions: composed =>
            {
                var routes = new JsMap<JsonObject, SceneRoute>();
                foreach (var route in composed.Routes) routes.Set(route.Relation, route);
                return new LabelOptions(
                    RequiresSlot: label => !relations.Has(label.Relation)
                        || PlacementCandidates.LabelBesideStraightShaft(routes.Get(label.Relation), label),
                    EnforceSlot: hasSideFor);
            })!;
        var next = evaluation.Next;
        var labels = new JsMap<JsonObject, LabelRect>();
        foreach (var label in next.Labels) labels.Set(label.Relation, label);
        var oldLabels = new JsMap<JsonObject, LabelRect>();
        foreach (var label in current.Labels) oldLabels.Set(label.Relation, label);
        if (next.Routes.Where((route, index) =>
            {
                var before = current.Routes[index];
                var relation = route.Relation;
                return route.Points.Count > before.Points.Count
                    || ((relations.Has(relation) || PlacementCandidates.LabelBesideStraightShaft(before, oldLabels.Get(relation)))
                        && !PlacementCandidates.LabelBesideStraightShaft(route, labels.Get(relation)));
            }).Any()) return null;
        if (AddsCrossings(PlacementCandidates.MeasuredCrossingPairs(current.Routes), evaluation.Crossings)
            || evaluation.Budget.RoutesOverSuggestedStretch > SceneBudget(current.Routes).RoutesOverSuggestedStretch
            || (hasSideFor && SpacingDebt(next).PortDebt > SpacingDebt(current).PortDebt + portDebtTolerance)
            || !evaluation.IsValid()) return null;
        return evaluation;
    }

    ArchScene ReserveFacingLabelSpace(ArchScene initial)
    {
        if (!whollyInferred || remainingPlacementRoutes == 0 || initial.Labels.Count == 0
            || planningOrder.Any(conn => !CanRoute(conn) || !HasAutomaticRouteGeometry(conn)
                || HasAuthoredSide(conn) || Geometry.HasAuthoredLabelPlacement(conn))) return initial;
        var current = initial;
        bool ApplySpacing(FacingLabelSpacing? spacing, RouterOptions? options)
        {
            if (spacing is null) return false;
            var moved = spacing.Moved;
            var bounds = BoundsFor(moved);
            if (FrameEnclosures(moved, bounds).Count > 0) return false;
            var accepted = TryFacingLabelSpacing(current, spacing, bounds, options);
            if (accepted is null) return false;
            router = accepted.Candidate;
            foreach (var (id, box) in moved.Entries) components.Set(id, box);
            current = accepted.Next;
            return true;
        }
        var horizontal = PlacementCandidates.FacingLabelSpacingCandidate(current, true);
        var widened = ApplySpacing(horizontal, initial.RoutingOptions);
        var extended = remainingPlacementRoutes != 0
            && ApplySpacing(PlacementCandidates.FacingLabelSpacingCandidate(current, false), initial.RoutingOptions);
        // Keep the ordinary proposals first. A side-card retry can use a spare
        // routing attempt without taking it away from a vertical label slot.
        if (horizontal is not null && !widened && remainingPlacementRoutes != 0)
        {
            var spacing = extended ? PlacementCandidates.FacingLabelSpacingCandidate(current, true) : horizontal;
            var sideFor = spacing is not null ? PlacementCandidates.SideCardPortPreferences(current, spacing.Relations) : null;
            if (sideFor is not null) ApplySpacing(spacing, (initial.RoutingOptions ?? new RouterOptions()) with { SideFor = sideFor });
        }
        return current;
    }

    ArchScene CompactJunctions(ArchScene initial)
    {
        const double borderDebtTolerance = 0.0001;
        const double corridorLengthTolerance = 0.0001;
        // Compare with the finished ordinary layout so a rejected placement
        // cannot spend the routing attempts used by other repairs.
        if (automaticComposition is null || components.Count > 16 || planningOrder.Count > 24
            || planningOrder.Any(HasAuthoredSide)) return initial;
        var proposals = PlacementCandidates.JunctionCandidates(initial, 16);
        if (proposals.Count == 0) return initial;
        var baseline = MeasureCandidateScene(initial);
        var oldCorridors = CorridorMeasures(initial);
        var best = initial;
        Router? bestRouter = null;
        var bestLength = baseline.Spans.Length;
        var labels = new JsMap<JsonObject, LabelRect>();
        foreach (var label in initial.Labels) labels.Set(label.Relation, label);
        var labelSlots = new JsSet<JsonObject>();
        foreach (var route in initial.Routes)
            if (PlacementCandidates.LabelBesideStraightShaft(route, labels.Get(route.Relation))) labelSlots.Add(route.Relation);
        var (checkLabels, repairLabels) = CompactionLabels(initial);
        foreach (var (moved, junction, sideFor) in proposals)
        {
            var originalBounds = BoundsFor(moved);
            // Keep the left inset unless it has at least another margin of unused space.
            var boxes = RefitBoxesToMargin(moved, FrameRects(originalBounds), axes: [0], minimumShift: Layout.Margin);
            var bounds = ReferenceEquals(boxes, moved) ? originalBounds : BoundsFor(boxes);
            if (FrameEnclosures(boxes, bounds).Count > 0) continue;
            if (!PreservesDirectedColumns(boxes) || MinimumFinalViewBox(boxes, bounds).Area > baseline.Area) continue;
            var evaluation = EvaluateCandidateScene(boxes, checkLabels, bounds, new RouterOptions(SeparateRuns: true, SideFor: sideFor),
                checkDesktopFloor: true, repairLabels: repairLabels, earlyReject: true,
                canFinish: composed => composed.ViewBox[0] * composed.ViewBox[1] <= baseline.Area);
            if (evaluation is null) continue;
            var next = evaluation.Next;
            var corridors = CorridorMeasures(next);
            var newLabels = new JsMap<JsonObject, LabelRect>();
            foreach (var label in next.Labels) newLabels.Set(label.Relation, label);
            if (evaluation.Spans.Length > baseline.Spans.Length - 32 || evaluation.Spans.Length >= bestLength || evaluation.Area > baseline.Area
                || evaluation.Bends > baseline.Bends || evaluation.Avoidable > baseline.Avoidable
                || ExceedsRouteBudget(baseline.Budget, evaluation.Budget) || evaluation.Crossings.Count > baseline.Crossings.Count
                || corridors.Length > oldCorridors.Length + corridorLengthTolerance || corridors.Border > oldCorridors.Border + borderDebtTolerance
                || next.Routes.Where((route, i) =>
                {
                    var relation = route.Relation;
                    return (relation.Str("from") != junction && relation.Str("to") != junction
                            && initial.Routes[i].Points.Count == 2 && route.Points.Count > 2)
                        || (labelSlots.Has(relation) && !PlacementCandidates.LabelBesideStraightShaft(route, newLabels.Get(relation)));
                }).Any()
                || !evaluation.IsValid()) continue;
            best = next;
            bestRouter = evaluation.Candidate;
            bestLength = evaluation.Spans.Length;
        }
        if (bestRouter is not null)
        {
            router = bestRouter;
            foreach (var (id, box) in best.Boxes.Entries) components.Set(id, box);
        }
        return best;
    }

    ArchScene ReflowSmallDiagrams(ArchScene initial, bool direct = false)
    {
        const double maxReflowWidth = 1100;
        const double maxReflowHeight = 680;
        if (automaticComposition is null || initial.Titles.Boundaries.Count > 0 || components.Count > 12 || planningOrder.Count > 24
            || planningOrder.Any(HasAuthoredSide)) return initial;
        var proposals = new List<ReflowProposal>();
        if (direct)
        {
            foreach (var proposal in PlacementCandidates.DirectLinkCandidates(initial))
            {
                proposals.Add(proposal);
                if (proposals.Count == 24) break;
            }
        }
        else
        {
            proposals.AddRange(PlacementCandidates.SharedSinkColumnCandidates(initial));
            proposals.AddRange(PlacementCandidates.ChainReflowCandidates(initial));
        }
        if (proposals.Count == 0) return initial;
        var oldBlocked = direct ? PlacementCandidates.BlockedLinkCount(initial) : 0;
        var baseline = MeasureCandidateScene(initial);
        var checkLabels = CandidateLabelCheck(initial);
        var best = initial;
        Router? bestRouter = null;
        double[]? score = null;
        static bool ShortFacingRoute(List<Pt> points, double length)
        {
            var (x, y) = (points[0].X, points[0].Y);
            var (u, v) = (points[^1].X, points[^1].Y);
            var (nextX, nextY) = (points[1].X, points[1].Y);
            var toward = (nextX - x) * (u - x) + (nextY - y) * (v - y) > 0;
            return toward && length <= Math.Abs(x - u) + Math.Abs(y - v) + 64;
        }
        foreach (var (moved, sideFor, fan, axis, links) in proposals)
        {
            var boxes = direct ? RefitBoxesToMargin(moved, []) : moved;
            if (!PreservesDirectedColumns(boxes)) continue;
            var bounds = BoundsFor(boxes);
            var (axisLimit, otherLimit) = (initial.ViewBox[axis] * 0.8, axis != 0 ? maxReflowWidth : maxReflowHeight);
            var checksReflowExtent = !direct && fan is null;
            if (checksReflowExtent)
            {
                var least = MinimumFinalViewBox(boxes, bounds);
                if ((axis != 0 ? least.Height : least.Width) >= axisLimit || (axis != 0 ? least.Width : least.Height) > otherLimit) continue;
            }
            var evaluation = EvaluateCandidateScene(boxes, checkLabels, bounds, new RouterOptions(SeparateRuns: true, SideFor: sideFor),
                checkDesktopFloor: true, earlyReject: true, canFinish: checksReflowExtent
                    ? composed => composed.ViewBox[axis] < axisLimit && composed.ViewBox[1 - axis] <= otherLimit : null);
            if (evaluation is null) continue;
            var (next, spans) = (evaluation.Next, evaluation.Spans);
            if (evaluation.Crossings.Count > baseline.Crossings.Count || evaluation.Avoidable > baseline.Avoidable
                || ExceedsRouteBudget(baseline.Budget, evaluation.Budget)) continue;
            var blocked = direct ? PlacementCandidates.BlockedLinkCount(next) : 0;
            if (fan is not null)
            {
                if (spans.Length >= baseline.Spans.Length - 32 || next.Routes.Where((route, i) =>
                    fan.Has(route.Relation) && !ShortFacingRoute(route.Points, spans.Spans[i].Length)).Any()) continue;
            }
            else if (direct)
            {
                if (evaluation.Bends > baseline.Bends || spans.Length >= baseline.Spans.Length
                    || blocked > oldBlocked
                    || next.Routes.Where((route, index) => links!.Contains(route.Relation) && spans.Spans[index].Bends != 0).Any()) continue;
            }
            else if (evaluation.Bends > baseline.Bends || next.ViewBox[axis] >= axisLimit || next.ViewBox[1 - axis] > otherLimit) continue;
            double[] nextScore = [evaluation.Crossings.Count, direct ? blocked : fan is not null ? spans.Length : next.ViewBox[axis],
                evaluation.Bends, spans.Length, evaluation.Imbalance.Score];
            if ((score is not null && !BetterScore(nextScore, score)) || !evaluation.IsValid()) continue;
            best = next;
            bestRouter = evaluation.Candidate;
            score = nextScore;
        }
        if (bestRouter is not null)
        {
            router = bestRouter;
            foreach (var (id, box) in best.Boxes.Entries) components.Set(id, box);
        }
        return best;
    }

    // reduceDenseCrossings' `current`: `{ next, candidate }`, then spread with the measures of its scene and, once a proposal
    // is taken, its `terminal`.
    sealed record DenseCrossingState(ArchScene Next, Router Candidate, SceneMeasures? Measures = null, string? Terminal = null);

    Placed ReduceDenseCrossings(ArchScene initial, ArchScene? beforeDirect, Router? initialRouter = null)
    {
        var reduced = DenseCrossings(initial, beforeDirect, initialRouter ?? router);
        return new(reduced.Next, reduced.Candidate);
    }

    DenseCrossingState DenseCrossings(ArchScene initial, ArchScene? beforeDirect, Router initialRouter)
    {
        const int denseCrossingPassLimit = 3;
        const int denseTerminalCandidateLimit = 16;
        const double uncrossedAreaGrowthLimit = 1.08;
        const double uncrossedWidthAllowance = 48;
        var current = new DenseCrossingState(initial, initialRouter);
        if (automaticComposition is null || !whollyInferred || initial.Titles.Boundaries.Count > 4
            || components.Count < 5 || components.Count > 16 || planningOrder.Count < 6 || planningOrder.Count > 24
            || planningOrder.Any(HasAuthoredSide)) return current;
        var pairs = PlacementCandidates.MeasuredCrossingPairs(initial.Routes);
        if (pairs.Count == 0) return current;
        var baseline = MeasureCandidateScene(initial, pairs);
        var checkLabels = CandidateLabelCheck(initial);
        if (pairs.Count >= 2 && beforeDirect is null)
        {
            var attempts = 0;
            foreach (var boxes in PlacementCandidates.SharedFrameFanCandidates(initial, pairs))
            {
                if (attempts == 2) break;
                if (!PlacementCandidates.CardsHaveClearance(boxes) || boxes.Values.Any(box => box.X < Layout.Margin || box.Y < Layout.Margin)) continue;
                var bounds = BoundsFor(boxes);
                if (FrameConflicts(boxes, bounds) || MinimumFinalViewBox(boxes, bounds).Area > baseline.Area) continue;
                attempts++;
                routedFrameLaneCandidates++;
                var proposal = EvaluateCandidateScene(boxes, checkLabels, bounds, checkDesktopFloor: true, checkEnclosures: true, earlyReject: true,
                    tryIncidentRepairs: true);
                if (proposal is null || proposal.Crossings.Count > 0 || proposal.Area > baseline.Area || proposal.Bends > baseline.Bends
                    || proposal.Spans.Length >= baseline.Spans.Length || ExceedsRouteBudget(baseline.Budget, proposal.Budget)
                    || !proposal.IsValid()) continue;
                if (ReferenceEquals(current.Next, initial) || proposal.Bends < current.Measures!.Bends
                    || (proposal.Bends == current.Measures.Bends && proposal.Spans.Length < current.Measures.Spans.Length))
                    current = new(proposal.Next, proposal.Candidate, proposal.Measures);
            }
        }
        if (!ReferenceEquals(current.Next, initial) || initial.Titles.Boundaries.Count > 2) return current;
        var oldBlocked = beforeDirect is not null ? PlacementCandidates.BlockedLinkCount(initial) : 0;
        JsSet<JsonObject>? straightened = null;
        if (beforeDirect is not null)
        {
            straightened = new JsSet<JsonObject>();
            for (var i = 0; i < initial.Routes.Count; i++)
                if (baseline.Spans.Spans[i].Bends == 0 && beforeDirect.Routes[i].Points.Count > 2) straightened.Add(initial.Routes[i].Relation);
        }
        static double[] ScoreFor(SceneMeasures measures) =>
            [measures.Crossings.Count, measures.Avoidable, measures.Bends, measures.Spans.Length];
        current = current with { Measures = baseline };
        for (var step = 0; step < denseCrossingPassLimit && current.Measures!.Crossings.Count > 0; step++)
        {
            DenseCrossingState? best = null;
            var score = ScoreFor(current.Measures);
            var maxWidth = Math.Max(initial.ViewBox[0], current.Next.ViewBox[0]);
            var proposals = PlacementCandidates.DenseTerminalCandidates(current.Next, current.Measures.Crossings, denseTerminalCandidateLimit,
                current.Measures.Avoidable != 0 ? current.Terminal : null);
            foreach (var (moved, terminal, compactedSink) in proposals)
            {
                if (compactedSink && score[0] == 0) break;
                if (!PreservesDirectedColumns(moved)) continue;
                var boxes = RefitBoxesToMargin(moved, FrameRects(BoundsFor(moved)));
                var bounds = BoundsFor(boxes);
                double WidthLimit(double area) => maxWidth + (area <= baseline.Area * uncrossedAreaGrowthLimit ? uncrossedWidthAllowance : 0);
                var sunkenRoots = current.Measures.Imbalance.SunkenRoots;
                var least = MinimumFinalViewBox(boxes, bounds);
                if (least.Width > WidthLimit(least.Area)) continue;
                if (PlacementCandidates.CompositionImbalance(initial with { Boxes = boxes, ViewBox = [least.Width, least.Height] }).SunkenRoots
                    > sunkenRoots) continue;
                var proposal = EvaluateCandidateScene(boxes, checkLabels, bounds,
                    new RouterOptions(SeparateRuns: true), checkDesktopFloor: true, checkEnclosures: true, earlyReject: true,
                    canFinish: composed => composed.ViewBox[0] <= WidthLimit(composed.ViewBox[0] * composed.ViewBox[1])
                        && PlacementCandidates.CompositionImbalance(composed).SunkenRoots <= sunkenRoots);
                if (proposal is null) continue;
                var (next, crossings, spans) = (proposal.Next, proposal.Crossings, proposal.Spans);
                var nextScore = ScoreFor(proposal.Measures);
                var widthLimit = maxWidth + (crossings.Count == 0 && proposal.Area <= baseline.Area * uncrossedAreaGrowthLimit ? uncrossedWidthAllowance : 0);
                if ((step == 0 && crossings.Count >= pairs.Count)
                    || (compactedSink && crossings.Count >= current.Measures.Crossings.Count) || next.ViewBox[0] > widthLimit
                    || proposal.Avoidable > baseline.Avoidable || ExceedsRouteBudget(baseline.Budget, proposal.Budget)
                    || proposal.Imbalance.SunkenRoots > current.Measures.Imbalance.SunkenRoots || !BetterScore(nextScore, score)
                    || (straightened is not null && (PlacementCandidates.BlockedLinkCount(next) > oldBlocked
                        || next.Routes.Where((route, i) => straightened.Has(route.Relation) && spans.Spans[i].Bends != 0).Any()))
                    || !proposal.IsValid()) continue;
                best = new(next, proposal.Candidate, proposal.Measures, terminal);
                score = nextScore;
            }
            if (best is null) break;
            current = best;
        }
        return current;
    }

    Placed BalanceFanOutPlacement(ArchScene initial, Placed ordinary)
    {
        const double balancedFanOutWidth = 1060;
        const double leadingVoidPrecision = 1000;
        if (automaticComposition is null || !whollyInferred || components.Count > 16
            || planningOrder.Any(HasAuthoredSide)) return ordinary;
        // A spine through the first or last local branch leaves a corner empty
        // and sends longer links through that branch's row. Compare the whole
        // incoming chain and its external peers on a centered set of ranks.
        var frames = initial.Titles.Boundaries;
        if (frames.Count > 0 && !inferredStructure) return ordinary;
        var offset = FramedFanOffset(initial);
        var initialOffset = offset(initial.Boxes);
        if (frames.Count > 0 && initialOffset == 0) return ordinary;
        var pairs = PlacementCandidates.MeasuredCrossingPairs(initial.Routes);
        var initialImbalance = PlacementCandidates.CompositionImbalance(initial);
        if (initialOffset == 0 && initialImbalance.Score == 0 && pairs.Count < 2) return ordinary;
        var boxes = MeasuredAt(AutomaticPlacement.AutomaticComponentPositions(placementInput!, balanceFanOut: true));
        if (frames.Count > 0)
        {
            boxes = RefitBoxesToMargin(boxes, FrameRects(BoundsFor(boxes)), PlacementOrigin(initial.Boxes, FrameRects(frames)));
            if (offset(boxes) >= initialOffset || FrameConflicts(boxes, BoundsFor(boxes))) return ordinary;
        }
        if (boxes.Entries.All(entry => entry.Value.X == initial.Boxes.Get(entry.Key)!.X && entry.Value.Y == initial.Boxes.Get(entry.Key)!.Y))
            return ordinary;
        var checkLabels = CandidateLabelCheck(ordinary.Next);
        var proposal = EvaluateCandidateScene(boxes, checkLabels, routingOptions: new RouterOptions(SeparateRuns: true), checkDesktopFloor: true)!;
        if (!proposal.IsValid()) return ordinary;
        var reduced = proposal.Crossings.Count > 0 ? DenseCrossings(proposal.Next, null, proposal.Candidate) : null;
        // `reduced.next === proposal.next ? proposal : reduced`: a reduction that moved on carries its proposal's measures.
        var balanced = reduced is null || ReferenceEquals(reduced.Next, proposal.Next)
            ? new DenseCrossingState(proposal.Next, proposal.Candidate, proposal.Measures)
            : reduced;
        var measures = balanced.Measures!;
        var imbalance = measures.Imbalance;
        var improvesBalance = (initialImbalance.SunkenRoots > 0 && imbalance.SunkenRoots == 0)
            || (initialImbalance.LeadingVoid > 0 && imbalance.LeadingVoid == 0);
        var widthLimit = improvesBalance ? Math.Max(initial.ViewBox[0], balancedFanOutWidth) : initial.ViewBox[0];
        // ponytail: `ordinary.crossings ? ordinary : measureCandidateScene(ordinary.next)`; Placed carries no measures, and
        // reduceDenseCrossings' measures are measureCandidateScene of its `next`, so measuring again gives the same values.
        var ordinaryMetrics = MeasureCandidateScene(ordinary.Next);
        double[] ScoreFor(SceneMeasures measures, ArchScene scene) => [measures.Crossings.Count, measures.Imbalance.SunkenRoots,
            Js.Round(measures.Imbalance.LeadingVoid * leadingVoidPrecision), measures.Avoidable, offset(scene.Boxes), measures.Bends, measures.Spans.Length];
        if (balanced.Next.ViewBox[0] > widthLimit || measures.Avoidable > ordinaryMetrics.Avoidable
            || ExceedsRouteBudget(ordinaryMetrics.Budget, measures.Budget)
            || (frames.Count > 0 && balanced.Next.ViewBox[1] > ordinary.Next.ViewBox[1])
            || !BetterScore(ScoreFor(measures, balanced.Next), ScoreFor(ordinaryMetrics, ordinary.Next))) return ordinary;
        return new(balanced.Next, balanced.Candidate);
    }

    ArchScene CompactLateralSubtrees(ArchScene initial)
    {
        const double reducedBendAreaGrowthLimit = 1.04;
        const double unchangedBendAreaGrowthLimit = 1.0001;
        const double borderDebtTolerance = 0.0001;
        if (automaticComposition is null || !whollyInferred || components.Count > 16 || planningOrder.Count > 24
            || planningOrder.Any(HasAuthoredSide)) return initial;
        var current = initial;
        for (var step = 0; step < 2; step += 1)
        {
            var proposals = new List<JsMap<string, Box>>();
            foreach (var proposal in PlacementCandidates.PendantSubtreeCandidates(current))
            {
                proposals.Add(proposal);
                if (proposals.Count == 8) break;
            }
            if (proposals.Count == 0) break;
            var baseline = MeasureCandidateScene(current);
            var oldCorridors = CorridorMeasures(current);
            var oldLabels = new JsMap<JsonObject, LabelRect>();
            foreach (var label in current.Labels) oldLabels.Set(label.Relation, label);
            var labelSlots = new JsSet<JsonObject>();
            foreach (var route in current.Routes)
                if (PlacementCandidates.LabelBesideStraightShaft(route, oldLabels.Get(route.Relation))) labelSlots.Add(route.Relation);
            var checkLabels = CandidateLabelCheck(current);
            var best = current;
            Router? bestRouter = null;
            double[] bestScore = [baseline.Crossings.Count, baseline.Bends, baseline.Spans.Length];
            foreach (var moved in proposals)
            {
                var boxes = RefitBoxesToMargin(moved, FrameRects(BoundsFor(moved)));
                var bounds = BoundsFor(boxes);
                if (FrameEnclosures(boxes, bounds).Count > 0) continue;
                if (!PreservesDirectedColumns(boxes) || MinimumFinalViewBox(boxes, bounds).Area > baseline.Area * reducedBendAreaGrowthLimit) continue;
                var evaluation = EvaluateCandidateScene(boxes, checkLabels, bounds, new RouterOptions(SeparateRuns: true), checkDesktopFloor: true,
                    checkEnclosures: true, earlyReject: true,
                    canFinish: composed => composed.ViewBox[0] * composed.ViewBox[1] <= baseline.Area * reducedBendAreaGrowthLimit);
                if (evaluation is null) continue;
                var (next, crossings, spans, bends) = (evaluation.Next, evaluation.Crossings, evaluation.Spans, evaluation.Bends);
                var corridors = CorridorMeasures(next);
                var newLabels = new JsMap<JsonObject, LabelRect>();
                foreach (var label in next.Labels) newLabels.Set(label.Relation, label);
                double[] score = [crossings.Count, bends, spans.Length];
                var maxArea = baseline.Area * (bends < baseline.Bends ? reducedBendAreaGrowthLimit : unchangedBendAreaGrowthLimit);
                if (crossings.Count > baseline.Crossings.Count || AddsCrossings(baseline.Crossings, crossings)
                    || bends > baseline.Bends || evaluation.Avoidable > baseline.Avoidable
                    || spans.Length > baseline.Spans.Length - 32 || evaluation.Area > maxArea
                    || spans.Spans.Where((span, i) => span.Length > baseline.Spans.Spans[i].Length + 64).Any()
                    || ExceedsRouteBudget(baseline.Budget, evaluation.Budget)
                    || corridors.Border > oldCorridors.Border + borderDebtTolerance
                    || next.Routes.Where((route, i) => (current.Routes[i].Points.Count == 2 && route.Points.Count > 2)
                        || (labelSlots.Has(route.Relation) && !PlacementCandidates.LabelBesideStraightShaft(route, newLabels.Get(route.Relation)))).Any()
                    || !BetterScore(score, bestScore) || !evaluation.IsValid()) continue;
                best = next;
                bestRouter = evaluation.Candidate;
                bestScore = score;
            }
            if (bestRouter is null) break;
            router = bestRouter;
            foreach (var (id, box) in best.Boxes.Entries) components.Set(id, box);
            current = best;
        }
        return current;
    }
}
