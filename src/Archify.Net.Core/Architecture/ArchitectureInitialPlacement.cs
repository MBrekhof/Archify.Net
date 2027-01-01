using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-placement.mjs at v3.5.0: the initial automatic placement (chooseAutomaticPlacement, the
// fixedCanvasComposition auto arm, repairFixedCanvasLabels), plus the compiler's crossed-leaf block (compiler:178-214).
// The structured passes (refineStructuredPlacement, harmonizeColumnWidths) are in ArchitectureStructuredPasses.cs.
public sealed partial class ArchitectureCompiler
{
    const double spanRatioTolerance = 0.0001;
    const double routeLengthTolerance = 0.0001;
    const double borderDebtTolerance = 0.0001;
    const double corridorLengthTolerance = 0.0001;
    const double corridorDebtTolerance = 0.0001;
    const double portDebtTolerance = 0.0001;
    const int enclosureAttemptLimit = 4;

    // compiler:178-214, called when `automaticPositions && !arch.meta?.viewBox`: placeCrossedLeaf, placeCrossedSinks and
    // facingFramePlacements may move `components`, replace `router` and reassign `rawBoundaries`. `routingFrames` is
    // forRouting(rawBoundaries); the placement reads their wraps and pad from rawBoundaries.
    void PlaceCrossedLeaves(JsMap<string, Box> routable, List<Frame> routingFrames)
    {
        var frames = rawBoundaries;
        var leaf = CrossedLeafPlacement.PlaceCrossedLeaf(routable, planningOrder, frames, router, boxes => RoutePlacement(boxes));
        var sinks = CrossedLeafPlacement.PlaceCrossedSinks(routable, planningOrder, frames, router, boxes => RoutePlacement(boxes),
            (boxes, before, after) => PreservesDirectedColumns(boxes) && PreservesLabels(
                LabelProblems(ResolveConnectionComposition(routable, before)),
                LabelProblems(ResolveConnectionComposition(boxes, after))));
        if (leaf is not null || sinks is not null)
        {
            foreach (var box in leaf is { } placedLeaf ? [placedLeaf.Box] : sinks!.Value.Boxes) components.Set(box.Id, box);
            router = leaf?.Router ?? sinks!.Value.Router;
        }
        else if (routingFrames.Count == 2)
        {
            var right = Math.Max(Js.MaxOf(routingFrames.Select(frame => frame.X + frame.Width)),
                Js.MaxOf(routable.Values.Select(box => box.X + box.Width)));
            foreach (var moved in CrossedLeafPlacement.FacingFramePlacements(routable, planningOrder, frames, right))
            {
                var bounds = BoundsFor(moved);
                if (FrameConflicts(moved, bounds)) continue;
                var candidate = RoutePlacement(moved, bounds);
                if (candidate is null) break;
                var previous = ResolveConnectionComposition(routable, router.PathFor);
                var next = ResolveConnectionComposition(moved, candidate.PathFor, bounds);
                if (FrameConflicts(moved, next.Titles.Boundaries)) continue;
                var before = SceneBudget(previous.Routes);
                var after = SceneBudget(next.Routes);
                if (candidate.CrossingPairs().Count < router.CrossingPairs().Count
                    && after.RoutesOverSuggestedBends <= before.RoutesOverSuggestedBends
                    && after.RoutesOverSuggestedStretch <= before.RoutesOverSuggestedStretch
                    && next.ViewBox.Select((extent, axis) => extent <= previous.ViewBox[axis]).All(fits => fits)
                    && candidate.PlanIsClear(previous.ViewBox, checkProvisionalLabels: false)
                    && PreservesLabels(LabelProblems(previous), LabelProblems(next)))
                {
                    foreach (var (id, box) in moved.Entries) components.Set(id, box);
                    rawBoundaries = bounds;
                    router = candidate;
                    break;
                }
            }
        }
    }

    // chooseAutomaticPlacement's `measure(scene)`: `{ bends, stretch, ...spans, area, avoidable, imbalance, crossings }`.
    sealed record SearchMeasure(int Bends, int Stretch, SpanMeasures SpanSet, double Area, int Avoidable, Imbalance Imbalance,
        List<CrossingPair> Crossings)
    {
        public List<RouteSpan> Spans => SpanSet.Spans;
        public double Length => SpanSet.Length;
        public double Longest => SpanSet.Longest;
    }

    // `best`: `{ ...measure, enclosures, scene, router, routingOptions }`, compared by identity (`start === best`).
    sealed record SearchBest(SearchMeasure Measure, List<(ArchBoundary Frame, Box Box)> Enclosures, ArchScene Scene, Router Router,
        RouterOptions? RoutingOptions);

    ArchScene? ChooseAutomaticPlacement()
    {
        if (!auto || meta["viewBox"].Truthy() || components.Count > 40 || planningOrder.Count > 64 || rawBoundaries.Count > 24
            || components.Values.Any(box => box.Source["pos"].Truthy())
            || planningOrder.Any(conn => !CanRoute(conn) || !HasAutomaticRouteGeometry(conn)
                || new[] { "fromSide", "toSide" }.Any(key => conn[key].Truthy() && conn.Str(key) != "auto")
                || Geometry.HasAuthoredLabelPlacement(conn))) return null;
        var initial = ResolveConnectionComposition(components, PathFor, rawBoundaries);
        var enclosures = qualityProfile == "showcase"
            ? FrameEnclosures(components, initial.Titles.Boundaries) : [];
        const double spacingRouteGrowthLimit = 1.025;
        const double spacingSpanRatioAllowance = 0.025;
        const int terminalBranchPassLimit = 3;
        const int terminalBranchAttemptLimit = 6;
        const int terminalBranchAttemptsPerAttachment = 3;
        const int sharedNeighborAttemptLimit = 4;
        var small = components.Count <= 24 && planningOrder.Count <= 36;
        var crossings = PlacementCandidates.MeasuredCrossingPairs(initial.Routes);
        // Bound speculative work on congested multi-frame plans. Once each
        // edge averages over four crossing peers, rerouting every column for
        // cosmetic width changes is expensive. Finish the original labels
        // and let validation report any remaining conflicts.
        if (inferredStructure && rawBoundaries.Count > 1 && planningOrder.Count > 24
            && crossings.Count > 2 * planningOrder.Count && LabelProblems(initial).Count > 3)
        {
            placementSettled = true;
            return FinishAutomaticLabels(initial);
        }
        if (PlaceWholeFrames(initial, crossings, small) is { } placedFrames) return placedFrames;
        var canShorten = small && enclosures.Count == 0;
        var compactTerminals = largeScene && rawBoundaries.Count == 0 && !MeetsDesktopTextFloor(initial)
            ? PlacementCandidates.CompactTerminalPlacement(components, planningOrder) : null;
        if (enclosures.Count == 0 && crossings.Count == 0 && !canShorten && compactTerminals is null) return initial;
        var labels = LabelProblems(initial);
        static SearchMeasure Measure(ArchScene scene, List<CrossingPair>? pairs = null)
        {
            var measures = MeasureCandidateScene(scene, pairs);
            return new(measures.Budget.RoutesOverSuggestedBends, measures.Budget.RoutesOverSuggestedStretch, measures.Spans,
                measures.Area, measures.Avoidable, measures.Imbalance, measures.Crossings);
        }
        var baseline = Measure(initial, crossings);
        var best = new SearchBest(baseline, enclosures, initial, router, null);

        bool FitsFold(double height, double area) => height < best.Scene.ViewBox[1] * 0.75 && area <= best.Measure.Area * 1.25;
        Func<ArchScene, bool>? checkFoldLabels = null;
        bool KeepsLabels(ArchScene scene, string kind)
        {
            if (kind != "fold") return PreservesLabels(labels, LabelProblems(scene));
            // Compare settled labels on both sides. A label may cover its own straight shaft.
            checkFoldLabels ??= CandidateLabelCheck(FinishAutomaticLabels(best.Scene), placed => DrawnLabelProblems(placed, allowOwnShaftMask: true));
            return checkFoldLabels(scene);
        }

        void Consider(JsMap<string, Box> moved, int enclosureLimit = 0, string kind = "", RouterOptions? routingOptions = null)
        {
            if (remainingPlacementRoutes == 0 || !PreservesDirectedColumns(moved)) return;
            var bounds = BoundsFor(moved);
            // Only enclosure recovery may need several moves to clear all scopes.
            if (enclosureLimit == 0 && FrameConflicts(moved, bounds)) return;
            if (kind == "fold" && MinimumFinalViewBox(moved, bounds) is var least && !FitsFold(least.Height, least.Area)) return;
            var candidate = RoutePlacement(moved, bounds, routingOptions)!;
            var composed = ResolveConnectionComposition(moved, candidate.PathFor, bounds);
            // Compare the finished labels on rearranged branches and their new corridors.
            var scene = kind is "fan-out" or "terminal" or "fold" ? FinishAutomaticLabels(composed) : composed;
            var next = Measure(scene);
            var nextCrossings = next.Crossings;
            if (next.Bends > baseline.Bends || next.Stretch > baseline.Stretch) return;
            var b = best.Measure;
            var order = Js.Or(nextCrossings.Count - b.Crossings.Count, Js.Or(next.Bends - b.Bends,
                Js.Or(next.Length - b.Length, Js.Or(next.Area - b.Area,
                Js.Or(next.Avoidable - b.Avoidable, next.Imbalance.Score - b.Imbalance.Score)))));
            var nextEnclosures = enclosureLimit != 0 ? FrameEnclosures(moved, scene.Titles.Boundaries) : [];
            if (enclosureLimit != 0)
            {
                if (nextCrossings.Count > crossings.Count || nextEnclosures.Count >= enclosureLimit
                    || Js.Or(nextEnclosures.Count - best.Enclosures.Count, order) >= 0) return;
            }
            else if (kind == "group")
            {
                if (nextCrossings.Count > b.Crossings.Count || next.Bends > b.Bends || next.Stretch > b.Stretch
                    || next.Longest > b.Longest + spanRatioTolerance || next.Area > b.Area || next.Length >= b.Length - routeLengthTolerance
                    || !PlacementCandidates.GroupMovePreservesRoutes(b.Spans, next.Spans)) return;
            }
            else if (kind is "span" or "fan-out")
            {
                // Both normalizations matter: shrinking a mostly empty canvas must
                // still leave the longest route shorter relative to the whole view.
                if (nextCrossings.Count > b.Crossings.Count || next.Bends > b.Bends || next.Stretch > b.Stretch
                    || next.Length >= b.Length - routeLengthTolerance || next.Area > b.Area || next.Longest > b.Longest + spanRatioTolerance
                    || CenterRatioSum(next.Spans) > CenterRatioSum(b.Spans) + spanRatioTolerance) return;
            }
            else if (kind == "terminal")
            {
                if (nextCrossings.Count > b.Crossings.Count || next.Length >= b.Length
                    || scene.ViewBox.Select((size, axis) => size > initial.ViewBox[axis]).Any(grows => grows) || !MeetsDesktopTextFloor(scene)) return;
            }
            else if (kind == "spacing")
            {
                var old = SpacingDebt(best.Scene);
                var debt = SpacingDebt(scene);
                if (nextCrossings.Count > b.Crossings.Count || next.Bends > b.Bends || next.Stretch > b.Stretch
                    || next.Length > b.Length * spacingRouteGrowthLimit || next.Area > b.Area || next.Longest > b.Longest + spacingSpanRatioAllowance
                    || debt.PortDebt > old.PortDebt || debt.BorderDebt > old.BorderDebt + borderDebtTolerance
                    || (debt.PortDebt == old.PortDebt && debt.BorderDebt >= old.BorderDebt - borderDebtTolerance)) return;
            }
            else if (kind == "corridor")
            {
                var old = CorridorMeasures(best.Scene);
                var debt = CorridorMeasures(scene);
                if (nextCrossings.Count > b.Crossings.Count || next.Bends > b.Bends || next.Stretch > b.Stretch
                    || next.Length > b.Length * spacingRouteGrowthLimit || next.Area > b.Area
                    || debt.Length > old.Length + corridorLengthTolerance || debt.Border > old.Border + borderDebtTolerance || debt.Debt > old.Debt + corridorDebtTolerance
                    || (debt.Debt >= old.Debt - corridorDebtTolerance && debt.Border >= old.Border - borderDebtTolerance)) return;
            }
            else if (kind == "fold")
            {
                if (AddsCrossings(b.Crossings, nextCrossings) || next.Bends > b.Bends || next.Stretch > b.Stretch
                    || !FitsFold(scene.ViewBox[1], next.Area) || !MeetsDesktopTextFloor(scene)) return;
            }
            else if (order >= 0 || nextCrossings.Count >= crossings.Count || next.Length > baseline.Length + routeLengthTolerance
                || scene.ViewBox.Select((size, axis) => size > initial.ViewBox[axis]).Any(grows => grows)) return;
            // Fitting readable titles can extend the frames beyond their routing bounds.
            if ((nextEnclosures.Count == 0 && FrameConflicts(moved, scene.Titles.Boundaries))
                || !candidate.PlanIsClear(scene.ViewBox, checkProvisionalLabels: false)
                || !KeepsLabels(scene, kind)) return;
            if (!ValidatesCandidateScene(scene, RouteSource.Of(candidate), d => nextEnclosures.Count > 0
                && d.Code == "layout/boundary-encloses-non-member")) return;
            best = new SearchBest(next, nextEnclosures, scene, candidate, routingOptions);
        }

        if (compactTerminals is not null)
        {
            Consider(RefitBoxesToMargin(compactTerminals, [], PlacementOrigin(components)), 0, "terminal");
        }
        if (!small)
        {
            // Route only the strongest projected order on larger scenes. The same
            // composition and validation checks decide whether it is kept.
            if (enclosures.Count == 0 && best.Measure.Crossings.Count > 0)
            {
                var moved = PlacementCandidates.StrongestLayerOrder(components, planningOrder, rawBoundaries);
                if (moved is not null) Consider(moved);
            }
        }
        else if (enclosures.Count > 0)
        {
            while (remainingPlacementRoutes > 0 && best.Enclosures.Count > 0)
            {
                var start = best;
                // Rank moves on frame geometry before spending any routing work.
                var proposals = PlacementCandidates.FrameEnclosureCandidates(start.Scene.Boxes, start.Enclosures)
                    .Select(moved => (Moved: moved, Count: FrameEnclosures(moved, BoundsFor(moved)).Count)).ToList();
                Js.Sort(proposals, (a, b) => a.Count - b.Count);
                foreach (var (moved, _) in proposals.Take(Math.Min(remainingPlacementRoutes, enclosureAttemptLimit)))
                    Consider(moved, start.Enclosures.Count);
                if (ReferenceEquals(start, best)) break;
            }
            if (best.Enclosures.Count > 0) return initial;
        }
        else if (best.Measure.Crossings.Count > 0)
        {
            void TryCrossingMoves(IEnumerable<JsMap<string, Box>> candidates)
            {
                foreach (var moved in candidates)
                {
                    if (remainingPlacementRoutes <= 0) break;
                    Consider(moved);
                }
            }
            TryCrossingMoves(PlacementCandidates.CrossingPlacementCandidates(components, planningOrder, rawBoundaries, crossings));
            if (remainingPlacementRoutes != 0 && best.Measure.Crossings.Count > 0)
                TryCrossingMoves(PlacementCandidates.FrameAttachmentCandidates(best.Scene.Boxes, planningOrder, best.Scene.Titles.Boundaries,
                    best.Measure.Crossings));
            // Around a single frame, local moves still have room on all sides.
            // Keep an improving layout available for the subsequent lane pass.
            if (rawBoundaries.Count == 1 && ReferenceEquals(best.Router, router)
                && OrderedFramePlacement(initial, crossings) is { } ordered) return ordered;
        }
        if (canShorten)
        {
            foreach (var moved in PlacementCandidates.CenteredFanOutCandidates(best.Scene))
            {
                if (remainingPlacementRoutes == 0) break;
                Consider(moved, 0, "fan-out");
            }
            // Reserve an alternative when the accepted scene has competing lanes.
            var corridor = CorridorMeasures(best.Scene);
            var reserve = best.Measure.Crossings.Count > 0 ? 0 : (Truthy(corridor.Length) || Truthy(corridor.Border) ? 2 : 1);
            // The last branch can vacate an entire row. Restore only the original
            // upper inset before routing, so the score describes the final canvas.
            (double X, double Y)? origin = qualityProfile == "showcase" && rawBoundaries.Count == 0 && AutomaticGeometry(arch)
                ? PlacementOrigin(components) : null;
            for (var pass = 0; pass < terminalBranchPassLimit && remainingPlacementRoutes > reserve; pass += 1)
            {
                var start = best;
                var moves = PlacementCandidates.TerminalBranchCandidates(start.Scene, start.Measure.Spans);
                var attempts = 0;
                var tried = new JsMap<string, int>();
                foreach (var move in moves)
                {
                    if (remainingPlacementRoutes <= reserve || attempts >= terminalBranchAttemptLimit) break;
                    if (tried.Get(move.Attach) >= terminalBranchAttemptsPerAttachment) continue;
                    tried.Set(move.Attach, tried.Get(move.Attach) + 1);
                    attempts += 1;
                    Consider(origin is not null ? RefitBoxesToMargin(move.Moved, [], origin, [1], 0) : move.Moved, 0, "span");
                }
                if (ReferenceEquals(start, best)) break;
            }
        }
        if (canShorten)
        {
            var debt = SpacingDebt(best.Scene);
            if (Truthy(debt.PortDebt))
            {
                Consider(best.Scene.Boxes, 0, "spacing", new RouterOptions(SpreadLanes: true));
                if (remainingPlacementRoutes > 1)
                    Consider(best.Scene.Boxes, 0, "spacing", new RouterOptions(ReadablePorts: true, SpreadLanes: true));
            }
            if (Truthy(debt.BorderDebt))
            {
                Consider(best.Scene.Boxes, 0, "spacing", new RouterOptions(FrameClearance: 8));
                if (Truthy(debt.PortDebt)) Consider(best.Scene.Boxes, 0, "spacing", new RouterOptions(FrameClearance: 8, ReadablePorts: true));
            }
            var peripheral = FrameAttachmentPlacement.PeripheralFramePlacement(best.Scene);
            if (peripheral is not null && PlacementCandidates.CardsHaveClearance(peripheral))
                Consider(RefitBoxesToMargin(peripheral, FrameRects(BoundsFor(peripheral))), 0, "fold");
            var unfolded = best;
            foreach (var moved in PlacementCandidates.FoldedChain(unfolded.Scene))
            {
                if (remainingPlacementRoutes == 0) break;
                Consider(moved, 0, "fold");
                if (!ReferenceEquals(best, unfolded)) break;
            }
            var corridor = CorridorMeasures(best.Scene);
            if (Truthy(corridor.Length) || Truthy(corridor.Border))
                Consider(best.Scene.Boxes, 0, "corridor", (best.RoutingOptions ?? new RouterOptions()) with { SeparateRuns = true });
        }
        if (canShorten && remainingPlacementRoutes != 0)
        {
            // Judge grouped moves against the finished ordinary placement. Spending
            // this budget earlier can prevent a later branch or spacing repair.
            var origin = PlacementOrigin(best.Scene.Boxes);
            foreach (var move in PlacementCandidates.SharedNeighborCandidates(best.Scene, best.Measure.Spans).Take(sharedNeighborAttemptLimit))
            {
                if (remainingPlacementRoutes == 0) break;
                if (!PlacementCandidates.GroupMoveCanPreserveRoutes(move.Moved, best.Scene.Routes, best.Measure.Spans)) continue;
                // Moving the only cards on an outer band can strand leading space.
                // Keep the existing outer inset by translating the inferred scene.
                var compact = RefitBoxesToMargin(move.Moved, [], origin, minimumShift: 0);
                Consider(compact, 0, "group", best.RoutingOptions);
            }
        }
        if (!ReferenceEquals(best.Router, router))
        {
            router = best.Router;
            foreach (var (id, box) in best.Scene.Boxes.Entries) components.Set(id, box);
        }
        return best.Scene with { RoutingOptions = best.RoutingOptions };

        static double CenterRatioSum(List<RouteSpan> spans)
        {
            // `span.centerRatio` is null when the centers coincide; `sum + null` adds 0.
            double sum = 0;
            foreach (var span in spans) sum += span.CenterRatio ?? 0;
            return sum;
        }
        static bool Truthy(double value) => value != 0 && !double.IsNaN(value);
    }

    // layered-placement.mjs#automaticGeometry(arch, allowOffsets).
    internal static bool AutomaticGeometry(JsonObject arch, bool allowOffsets = false) =>
        arch["layout"].Str("mode") == "auto" && !arch["meta"]!["viewBox"].Truthy()
        && ((JsonObject)arch["layout"]!).All(entry => entry.Key == "mode")
        && !arch["boundaries"].AsArrayOrEmpty().Any(frame => ((JsonObject)frame!).ContainsKey("pad"))
        && !arch["components"].AsArrayOrEmpty().Any(node => node is JsonObject c
            && (c["pos"].Truthy() || c["size"].Truthy() || c.ContainsKey("row") || c.ContainsKey("col")))
        && arch["connections"].AsArrayOrEmpty().All(node => node is JsonObject e && HasAutomaticRouteGeometry(e)
            && new[] { "fromSide", "toSide" }.All(key => !e[key].Truthy() || e.Str(key) == "auto")
            && !new[] { "width", "labelAt", "labelSegment" }.Any(e.ContainsKey) && (allowOffsets || !Geometry.HasAuthoredLabelPlacement(e)));

    // fixedCanvasComposition's `passing` and `fewestErrors` entries.
    sealed record CanvasAssessment(ArchScene Scene, Router Candidate, int Errors);
    sealed record CanvasPassing(ArchScene Scene, Router Candidate, double[] Score, double[] LeadingScore);

    ArchScene FixedCanvasComposition(ArchScene initial)
    {
        if (automaticPositions is null || !meta["viewBox"].Truthy()) return FinishAutomaticLabels(initial);
        const double scoreTieTolerance = 0.0001;
        static double Compare(double[] left, double[] right)
        {
            for (var index = 0; index < left.Length; index++)
            {
                var value = left[index];
                var other = index < right.Length ? right[index] : double.NaN;
                if (Math.Abs(value - other) > scoreTieTolerance) return value - other;
            }
            return 0;
        }
        int ErrorsFor(ArchScene scene, Router candidate) =>
            SceneValidationDiagnostics(scene, RouteSource.Of(candidate)).Count(diagnostic => diagnostic.Severity == Severity.Error);
        CanvasPassing? passing = null;
        CanvasAssessment? fewestErrors = null;
        var labelRescues = 2;
        var hasInferredCards = arch["components"].AsArrayOrEmpty().Any(component => !((component as JsonObject)?["pos"]).Truthy());
        var deferredLabelRescues = new List<(ArchScene Scene, Router Candidate)>();
        CanvasAssessment Assess(ArchScene scene, Router candidate, bool retryEnclosed = false)
        {
            var errors = ErrorsFor(scene, candidate);
            var rescueLabels = errors != 0 && labelRescues != 0 && scene.Labels.Count > 0
                && ErrorsFor(scene with { Labels = [] }, candidate) == 0;
            if (rescueLabels && !retryEnclosed && hasInferredCards && FrameEnclosures(scene.Boxes, scene.Titles.Boundaries).Count > 0)
            {
                // Prefer repairing an enclosure when placement can move. In profiles
                // that allow it, a structurally valid candidate can still use label recovery.
                deferredLabelRescues.Add((scene, candidate));
            }
            else if (errors == 0 || rescueLabels)
            {
                var budget = SceneBudget(scene.Routes);
                double[] leadingScore = [PlacementCandidates.MeasuredCrossingPairs(scene.Routes).Count, budget.RoutesOverSuggestedBends,
                    budget.RoutesOverSuggestedStretch];
                if (passing is null || Compare(leadingScore, passing.LeadingScore) <= 0)
                {
                    if (errors != 0) labelRescues -= 1;
                    var finished = FinishAutomaticLabels(scene);
                    errors = ReferenceEquals(finished, scene) ? errors : ErrorsFor(finished, candidate);
                    scene = finished;
                    if (errors == 0)
                    {
                        var labels = LabelProblems(scene with { Arrowheads = RouteArrowheads(scene.Routes) }, automaticLabelOwnershipMargin);
                        var length = PlacementCandidates.RouteSpanMeasures(scene.Routes, scene.Boxes, scene.ViewBox).Length;
                        double problemSum = 0;
                        foreach (var value in labels.Values) problemSum += value;
                        double[] score = [.. leadingScore, labels.Count, problemSum, length, scene.ViewBox[0] * scene.ViewBox[1]];
                        if (passing is null || Compare(score, passing.Score) < 0)
                            passing = new(scene, candidate, score, leadingScore);
                    }
                }
            }
            var result = new CanvasAssessment(scene, candidate, errors);
            if (fewestErrors is null || errors < fewestErrors.Errors) fewestErrors = result;
            return result;
        }

        var first = Assess(initial, router);
        if (!hasInferredCards) return passing?.Scene ?? first.Scene;
        var seen = new JsSet<string> { PlacementCandidates.PositionSignature(components) };
        CanvasAssessment? Consider(JsMap<string, Box> boxes)
        {
            var key = PlacementCandidates.PositionSignature(boxes);
            if (seen.Has(key)) return null;
            seen.Add(key);
            var bounds = BoundsFor(boxes);
            var candidate = RoutePlacement(boxes, bounds);
            return candidate is not null ? Assess(ResolveConnectionComposition(boxes, candidate.PathFor, bounds), candidate) : null;
        }

        // Compare the original card-bounded placement with the initial placement.
        // Inset and packing alternatives are only needed to recover an invalid canvas.
        foreach (var fixedCanvasRecovery in new[] { "card-bounds", "insets", "packing" })
        {
            if (remainingPlacementRoutes == 0 || (passing is not null && fixedCanvasRecovery != "card-bounds")) break;
            Consider(MeasuredAt(AutomaticPlacement.AutomaticComponentPositions(placementInput!, null, fixedCanvasRecovery)));
        }
        // The first placement may have an enclosure we can repair even when a
        // different invalid placement has fewer errors. Keep that starting point.
        var repair = first;
        while (passing is null && remainingPlacementRoutes != 0 && components.Count <= 40 && rawBoundaries.Count <= 24)
        {
            var start = repair;
            var enclosures = FrameEnclosures(start.Scene.Boxes, start.Scene.Titles.Boundaries);
            var proposals = PlacementCandidates.FrameEnclosureCandidates(start.Scene.Boxes, enclosures)
                .Where(moved => moved.Values.All(box => !box.Source["pos"].Truthy()
                    || (box.X == J.PtOf(box.Source["pos"]).X && box.Y == J.PtOf(box.Source["pos"]).Y)))
                .Select(moved => (Moved: moved, Count: FrameEnclosures(moved, BoundsFor(moved)).Count)).ToList();
            Js.Sort(proposals, (a, b) => a.Count - b.Count);
            foreach (var (moved, _) in proposals.Take(Math.Min(enclosureAttemptLimit, remainingPlacementRoutes)))
            {
                var attempt = Consider(moved);
                if (passing is not null) break;
                if (attempt is not null && attempt.Errors < repair.Errors) repair = attempt;
            }
            if (ReferenceEquals(start, repair)) break;
        }
        foreach (var (scene, candidate) in deferredLabelRescues.ToList())
        {
            if (passing is not null || labelRescues == 0) break;
            Assess(scene, candidate, true);
        }

        var (bestScene, bestCandidate) = passing is not null ? (passing.Scene, passing.Candidate) : (fewestErrors!.Scene, fewestErrors.Candidate);
        router = bestCandidate;
        foreach (var (id, box) in bestScene.Boxes.Entries) components.Set(id, box);
        return bestScene;
    }

    ArchScene RepairFixedCanvasLabels(ArchScene scene)
    {
        if (!auto || !meta["viewBox"].Truthy() || planningOrder.Any(relation => relation["labelAt"].Truthy())) return scene;
        var repaired = FinishAutomaticLabels(scene, true);
        var boxes = scene.Boxes.Values.ToList();
        static ArrowheadMarker? OwnMarker(ArchScene composition, LabelRect label) =>
            composition.Arrowheads.Find(marker => marker.RelationIndex == label.RelationIndex)?.Marker;
        var count = repaired.Labels.Count;
        for (var index = 0; index < count; index++)
        {
            var before = repaired;
            var label = before.Labels[index];
            var blocked = qualityProfile == "showcase" && boxes.Any(box => Geometry.RectsOverlap(label, box, -2));
            if (!blocked && !Arrowhead.MaskCoversArrowhead(label, OwnMarker(before, label))) continue;
            var baseline = LabelProblems(before, automaticLabelOwnershipMargin);
            // A short facing dogleg can leave no legal plate position. Try another
            // route with a full shaft slot and keep the usual collision checks.
            router.RepairMaskedApproach(label.Relation, before.ViewBox, (next, sides, shorter) =>
            {
                var routes = before.Routes.Select(route => ReferenceEquals(route.Relation, label.Relation) ? route.Rerouted(next) : route).ToList();
                var arrowheads = RouteArrowheads(routes);
                var slots = blocked ? LabelShaftSlots(next.Points, label) : null;
                if (slots is { Count: 0 }) return false;
                Func<LabelRect, bool>? requiresSlot = slots is not null ? rect => slots.Any(slot => LabelFitsShaft(rect, slot)) : null;
                var labels = blocked ? before.Labels.Select((rect, i) =>
                {
                    if (i != index) return rect;
                    var moved = RoutingGeometry.ConnectionLabelBoxAt(label.Relation, Geometry.LabelPoint(label.Relation, next.Points), adaptiveGrid);
                    moved.RelationIndex = rect.RelationIndex;
                    moved.Label = rect.Label;
                    return moved;
                }).ToList() : before.Labels;
                var candidate = FinishAutomaticLabels(before with { Labels = labels, Routes = routes, Arrowheads = arrowheads }, true,
                    blocked ? (Func<LabelRect, bool>)(rect => ReferenceEquals(rect.Relation, label.Relation)) : null, sideOnly: blocked,
                    requiresSlot: blocked ? requiresSlot : null);
                var placed = candidate.Labels[index];
                var path = RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(next.Points));
                var halfWidth = RoutingGeometry.RouteStrokeWidth(label.Relation) / 2;
                if (ReferenceEquals(placed, label) || (requiresSlot is not null && !requiresSlot(placed))
                    || Arrowhead.MaskCoversArrowhead(placed, OwnMarker(candidate, placed))
                    || candidate.Labels.Any(rect => (!ReferenceEquals(rect, placed) || blocked || !shorter)
                        && RouteCrossings.DrawnPathRectClearance(path, rect, halfWidth) < halfWidth)
                    || !PreservesLabels(baseline, LabelProblems(candidate, automaticLabelOwnershipMargin))) return false;
                var proposedRouter = new RouteSource(
                    relation => ReferenceEquals(relation, label.Relation) ? next : router.PathFor(relation),
                    (relation, end) => ReferenceEquals(relation, label.Relation)
                        ? sides.Of(end == "source" ? "fromSide" : "toSide") : router.ConnectionEndpointSide(relation, end));
                if (!ValidatesCandidateScene(candidate, proposedRouter)) return false;
                repaired = candidate;
                return true;
            }, blocked);
        }
        return repaired;
    }
}
