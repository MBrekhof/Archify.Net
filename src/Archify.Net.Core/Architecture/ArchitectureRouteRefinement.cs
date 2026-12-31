using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-route-refinement.mjs at v3.5.0 (createRouteRefinements): the route refinements after placement.
public sealed partial class ArchitectureCompiler
{
    // A route that obscures pinned labels: `{ relation, points, blocked }`.
    sealed record ObscuringRoute(JsonObject Relation, List<Pt> Points, List<LabelRect> Blocked);

    static bool PreservesEdgeBudgets(ArchScene before, ArchScene after)
    {
        var budgets = new JsMap<JsonObject, RouteBudget>();
        foreach (var route in before.Routes) budgets.Set(route.Relation, SceneBudget([route]));
        return after.Routes.All(route => budgets.Has(route.Relation) && !ExceedsRouteBudget(budgets.Get(route.Relation)!, SceneBudget([route])));
    }

    Func<ArchScene, bool> FinishedLabelCheck(ArchScene scene) =>
        CandidateLabelCheck(scene, next => DrawnLabelProblems(next, checkDrawnOwnership: true, checkTitleStrokes: true));

    // Measure the settled widths, including columns widened for their text.
    // Try the existing port and grid search with a full bypass lane only when
    // needed. Keep the valid baseline if the graph has no such corridor.
    Placed ClearBypasses(Placed finished)
    {
        const double gap = RoutingGeometry.READABLE_FRAME_GAP;
        var (initial, candidate) = finished;
        bool ClearsCards(SceneRoute route) => RoutingGeometry.ClearsBypass(initial.Boxes, route.Relation, route.Points);
        static bool Inside(List<ArchBoundary> frames, JsonObject relation, List<Pt> points) => frames.All(frame =>
            !frame.Wraps.Contains(relation.Str("from")!) || !frame.Wraps.Contains(relation.Str("to")!)
            || points.All(p => p.X >= frame.X + gap && p.Y >= frame.Y + gap
                && p.X <= frame.X + frame.Width - gap && p.Y <= frame.Y + frame.Height - gap));
        bool Contained(List<ArchBoundary> frames) => initial.Routes.All(route => Inside(frames, route.Relation, route.Points));
        var clear = initial.Routes.All(ClearsCards);
        if (clear && Contained(initial.Titles.Boundaries)) return finished;
        var frames = BoundsFor(initial.Boxes, initial.Routes);
        var checkLabels = FinishedLabelCheck(initial);
        if (clear && Contained(frames) && !FrameConflicts(initial.Boxes, frames))
        {
            // Keep a clear path in its existing lane when only the enclosing rim
            // needs to move. Refit the title and legend before accepting the frame.
            var refitted = ResolveConnectionComposition(initial.Boxes, candidate.PathFor, frames);
            var next = initial with { Titles = refitted.Titles, ViewBox = refitted.ViewBox };
            if (MeetsDesktopTextFloor(next) && checkLabels(next) && ValidatesCandidateScene(next, RouteSource.Of(candidate))) return new(next, candidate);
        }
        // Preserve direct links when another edge needs to change faces.
        var reservedSides = new JsMap<JsonObject, Sides>();
        foreach (var route in initial.Routes)
            if (route.Points.Count == 2 && ClearsCards(route)) reservedSides.Set(route.Relation, new(
                candidate.ConnectionEndpointSide(route.Relation, "source"), candidate.ConnectionEndpointSide(route.Relation, "target")));
        var proposal = EvaluateCandidateScene(initial.Boxes, checkLabels, frames, (initial.RoutingOptions ?? new()) with
        {
            AcceptsBypass = (conn, points) => RoutingGeometry.ClearsBypass(initial.Boxes, conn, points) && Inside(frames, conn, points),
            ReservedSides = reservedSides,
        }, checkDesktopFloor: true, checkEnclosures: true, checkRoundedComponents: true, tryIncidentRepairs: true, earlyReject: true);
        if (proposal is null || AddsCrossings(PlacementCandidates.MeasuredCrossingPairs(initial.Routes), proposal.Crossings)
            || proposal.Next.Routes.Any(route => reservedSides.Has(route.Relation) && route.Points.Count > 2)
            || !PreservesEdgeBudgets(initial, proposal.Next) || !proposal.IsValid()) return finished;
        return proposal;
    }

    Placed RetryCompactFanOut(Placed finished)
    {
        var initial = finished.Next;
        if (automaticComposition is null || !whollyInferred) return finished;
        var oldBudget = SceneBudget(initial.Routes);
        if (oldBudget.RoutesOverSuggestedBends == 0) return finished;
        var proposal = EvaluateCandidateScene(initial.Boxes, FinishedLabelCheck(initial),
            routingOptions: (initial.RoutingOptions ?? new()) with { SeparateRuns = true, CompactFanOutChannels = true },
            checkDesktopFloor: true, checkEnclosures: true, checkRoundedComponents: true, tryIncidentRepairs: true)!;
        if (ExceedsRouteBudget(oldBudget, proposal.Budget)
            || (proposal.Budget.RoutesOverSuggestedBends == oldBudget.RoutesOverSuggestedBends
                && proposal.Bends >= PlacementCandidates.JunctionBends(initial).Bends)
            || AddsCrossings(PlacementCandidates.MeasuredCrossingPairs(initial.Routes), proposal.Crossings)
            || !PreservesEdgeBudgets(initial, proposal.Next) || !proposal.IsValid()) return finished;
        return proposal;
    }

    Placed FreeLoopSpine(Placed finished)
    {
        var (initial, candidate) = finished;
        if (automaticPositions is null || !connections.Any(conn => conn.Str("from") == conn.Str("to"))) return finished;
        var conflicts = candidate.LoopSpineConflicts();
        if (conflicts.Count == 0) return finished;
        var proposal = EvaluateCandidateScene(initial.Boxes, FinishedLabelCheck(initial),
            routingOptions: (initial.RoutingOptions ?? new()) with { MoveLoopsFromSpine = true },
            checkDesktopFloor: true, checkEnclosures: true, checkRoundedComponents: true)!;
        var clearsSpine = conflicts.Any(conflict =>
        {
            var (fromSide, toSide) = proposal.Candidate.ConnectionSides(conflict.Loop);
            return fromSide == toSide && fromSide != "top"
                && proposal.Candidate.ConnectionEndpointSide(conflict.Conn, conflict.Endpoint) == "top";
        });
        if (proposal.Candidate.LoopSpineConflicts().Count >= conflicts.Count
            || !clearsSpine
            || AddsCrossings(PlacementCandidates.MeasuredCrossingPairs(initial.Routes), proposal.Crossings)
            || !PreservesEdgeBudgets(initial, proposal.Next) || !proposal.IsValid()) return finished;
        return proposal;
    }

    static IEnumerable<Func<JsonObject, string, string?>> CrossingSidePreferences(IReadOnlyList<CrossingPair> crossings, Router candidate,
        bool allowExplicitAuto = true)
    {
        foreach (var conn in crossings.SelectMany(pair => new[] { pair.Relation, pair.Other }).Distinct())
        {
            if (!HasAutomaticRouteGeometry(conn)) continue;
            foreach (var (endpoint, field) in new[] { ("source", "fromSide"), ("target", "toSide") })
            {
                if (conn[field].Truthy() && (!allowExplicitAuto || conn.Str(field) != "auto")) continue;
                var current = candidate.ConnectionEndpointSide(conn, endpoint);
                foreach (var side in new[] { "right", "bottom", "left", "top" })
                {
                    if (side != current) yield return (other, end) => ReferenceEquals(other, conn) && end == endpoint ? side : null;
                }
            }
        }
    }

    Placed RefineAuthoredSidePlacement(ArchScene initial, Router initialRouter)
    {
        if (!whollyInferred || components.Count > 16 || connections.Count > 24 || rawBoundaries.Count > 6
            || !connections.All(conn => CanRoute(conn) && HasAutomaticRouteGeometry(conn) && !Geometry.HasAuthoredLabelPlacement(conn))
            || !connections.Any(conn => new[] { "fromSide", "toSide" }.Any(key => conn[key].Truthy() && conn.Str(key) != "auto")))
            return new(initial, initialRouter);
        var crossings = PlacementCandidates.MeasuredCrossingPairs(initial.Routes);
        var perpendicularDebt = PlacementCandidates.OverBudgetPerpendicularRoutes(initial.Routes);
        if (crossings.Count == 0 && perpendicularDebt.Count == 0) return new(initial, initialRouter);
        var baseline = MeasureCandidateScene(initial, crossings);
        var checkLabels = FinishedLabelCheck(initial);
        static double[] Score(CandidateEvaluation scene) => [scene.Crossings.Count, scene.Budget.RoutesOverSuggestedBends, scene.Spans.Length];
        var best = new CandidateEvaluation(initialRouter, initial, baseline, () => true);
        bool Acceptable(CandidateEvaluation proposal) => !ExceedsRouteBudget(baseline.Budget, proposal.Budget)
            && PreservesEdgeBudgets(initial, proposal.Next) && proposal.IsValid();
        var frames = initial.Titles.Boundaries;
        CandidateEvaluation RoutePlacementCandidate(JsMap<string, Box> boxes)
        {
            routedAuthoredSideCandidates += 1;
            return EvaluateCandidateScene(boxes, checkLabels, routingOptions: new RouterOptions(SeparateRuns: true),
                checkDesktopFloor: true, checkEnclosures: true, checkRoundedComponents: true)!;
        }
        if (crossings.Count > 0)
        {
            var affected = crossings.SelectMany(pair => new[] { pair.Relation, pair.Other })
                .SelectMany(relation => new[] { relation.Str("from"), relation.Str("to") }).OfType<string>().Distinct().ToList();
            var moves = new List<JsMap<string, Box>>();
            foreach (var proposals in new[] { PlacementCandidates.CrossingPlacementCandidates(initial.Boxes, connections, frames, crossings),
                PlacementCandidates.FrameAttachmentCandidates(initial.Boxes, connections, frames, crossings) })
            {
                foreach (var moved in proposals)
                {
                    if (moves.Count == 6) break;
                    moves.Add(moved);
                }
            }
            moves.AddRange(PlacementCandidates.FrameLanePlacements(initial, connections, affected, boxes => BoundsFor(boxes)).Take(4));
            foreach (var moved in moves)
            {
                var proposal = RoutePlacementCandidate(RefitBoxesToMargin(moved, BoundsFor(moved).Select(boundary => (Rect)boundary)));
                if (BetterScore(Score(proposal), Score(best)) && Acceptable(proposal)) best = proposal;
            }
        }
        var sideBaseline = best;
        var remainingSideMoves = 12;
        foreach (var sideFor in CrossingSidePreferences(sideBaseline.Crossings, sideBaseline.Candidate))
        {
            if (remainingSideMoves-- == 0 || best.Crossings.Count == 0) break;
            routedAuthoredSideCandidates += 1;
            var proposal = EvaluateCandidateScene(sideBaseline.Next.Boxes, checkLabels, routingOptions: new RouterOptions(SeparateRuns: true, SideFor: sideFor),
                checkDesktopFloor: true, checkEnclosures: true, checkRoundedComponents: true)!;
            if (proposal.Crossings.Count < best.Crossings.Count && Acceptable(proposal)) best = proposal;
        }
        static double[] FoldScore(CandidateEvaluation scene) =>
            [scene.Crossings.Count, scene.Budget.RoutesOverSuggestedBends, scene.Bends, scene.Spans.Length];
        var foldAttempts = 6;
        foreach (var moved in PlacementCandidates.PerpendicularSideFoldCandidates(initial, perpendicularDebt))
        {
            if (foldAttempts-- == 0) break;
            var proposal = RoutePlacementCandidate(RefitBoxesToMargin(moved, BoundsFor(moved).Select(boundary => (Rect)boundary)));
            if (BetterScore(FoldScore(proposal), FoldScore(best))
                && !AddsCrossings(crossings, proposal.Crossings) && Acceptable(proposal)) best = proposal;
        }
        var swapBaseline = best;
        var swapAttempts = 6;
        foreach (var moved in PlacementCandidates.CoordinatedFrameSwapCandidates(swapBaseline.Next.Boxes, connections,
            swapBaseline.Next.Titles.Boundaries, swapBaseline.Crossings))
        {
            if (swapAttempts-- == 0 || best.Crossings.Count == 0) break;
            var proposal = RoutePlacementCandidate(moved);
            if (proposal.Crossings.Count < best.Crossings.Count && !AddsCrossings(swapBaseline.Crossings, proposal.Crossings)
                && PreservesEdgeBudgets(swapBaseline.Next, proposal.Next) && Acceptable(proposal)) best = proposal;
        }
        return best;
    }

    static string DiagnosticCode(Diagnostic diagnostic) =>
        diagnostic.Message.StartsWith("[composition/desktop-readability]", StringComparison.Ordinal) ? "composition/desktop-readability" : diagnostic.Code;

    Placed ReducePinnedLabelCrossings(ArchScene initial, Router initialRouter)
    {
        Placed best = new(initial, initialRouter);
        if (!auto || components.Count > 16 || connections.Count > 24
            || !connections.Any(conn => conn.ContainsKey("labelAt"))) return best;
        var crossings = PlacementCandidates.MeasuredCrossingPairs(initial.Routes);
        if (crossings.Count == 0) return best;
        var errors = new HashSet<string>(SceneValidationDiagnostics(initial, RouteSource.Of(initialRouter))
            .Where(diagnostic => diagnostic.Severity == Severity.Error).Select(DiagnosticCode), StringComparer.Ordinal);
        if (errors.Any(code => code != "composition/desktop-readability")) return best;
        var baselineBudget = SceneBudget(initial.Routes);
        var checkLabels = FinishedLabelCheck(initial);
        var bounds = BoundsFor(initial.Boxes);
        var authored = initial.Routes.Where(route => !HasAutomaticRouteGeometry(route.Relation)).ToList();
        var bestCrossings = crossings;
        var remainingCrossingMoves = 12;
        foreach (var sideFor in CrossingSidePreferences(crossings, initialRouter, false))
        {
            if (remainingCrossingMoves-- == 0 || bestCrossings.Count == 0) break;
            var routingOptions = (initial.RoutingOptions ?? new()) with { SideFor = sideFor };
            var candidate = MakeRouter(initial.Boxes, bounds, routingOptions);
            var composed = ResolveConnectionComposition(initial.Boxes, candidate.PathFor, bounds, initial);
            var next = FinishAutomaticLabels(composed, true, canMove: label => !label.Relation.ContainsKey("labelAt"));
            var nextCrossings = PlacementCandidates.MeasuredCrossingPairs(next.Routes);
            if (nextCrossings.Count >= bestCrossings.Count || AddsCrossings(bestCrossings, nextCrossings)
                || ExceedsRouteBudget(baselineBudget, SceneBudget(next.Routes)) || !PreservesEdgeBudgets(initial, next)
                || authored.Any(route => Router.PointsKey(candidate.PathFor(route.Relation).Points) != Router.PointsKey(route.Points))
                || !candidate.PlanIsClear(next.ViewBox, checkProvisionalLabels: false, checkRoundedComponents: true)
                || !checkLabels(next) || !PinnedLabelsPreserved(initial, next)
                || !ValidatesCandidateScene(next, RouteSource.Of(candidate), diagnostic =>
                    diagnostic.Severity != Severity.Error || errors.Contains(DiagnosticCode(diagnostic)))) continue;
            best = new(next, candidate);
            bestCrossings = nextCrossings;
        }
        return best;
    }

    Placed RefineAuthoredFaceOrder(Placed finished)
    {
        if (!whollyInferred || components.Count > 16 || connections.Count > 24
            || connections.Any(conn => !CanRoute(conn) || !HasAutomaticRouteGeometry(conn) || Geometry.HasAuthoredLabelPlacement(conn))
            || !connections.Any(conn => new[] { "fromSide", "toSide" }.All(key => conn[key].Truthy() && conn.Str(key) != "auto"))) return finished;
        var best = finished;
        // Set once best is a proposal: `best === finished ? measureCandidateScene(...) : best`.
        SceneMeasures? bestMeasures = null;
        const double routeLengthTolerance = 0.0001;
        const double spanRatioTolerance = 0.0001;
        var remainingFaceOrders = 12;
        while (remainingFaceOrders > 0)
        {
            var initial = best.Next;
            var measured = bestMeasures ?? MeasureCandidateScene(initial, PlacementCandidates.MeasuredCrossingPairs(initial.Routes, countAll: true));
            if (measured.Budget.RoutesOverSuggestedBends == 0) break;
            var checkLabels = FinishedLabelCheck(initial);
            using var placements = PlacementCandidates.AuthoredFacePlacementCandidates(initial).GetEnumerator();
            while (remainingFaceOrders > 0)
            {
                if (!placements.MoveNext()) break;
                var boxes = placements.Current;
                remainingFaceOrders -= 1;
                routedAuthoredSideCandidates += 1;
                var proposal = EvaluateCandidateScene(boxes, checkLabels,
                    routingOptions: (initial.RoutingOptions ?? new()) with { SeparateRuns = true }, checkDesktopFloor: true,
                    checkEnclosures: true, checkRoundedComponents: true, tryIncidentRepairs: true, countAllCrossings: true)!;
                if (proposal.Budget.RoutesOverSuggestedBends >= measured.Budget.RoutesOverSuggestedBends
                    || proposal.Budget.RoutesOverSuggestedStretch > measured.Budget.RoutesOverSuggestedStretch
                    || proposal.Budget.ShortInteriorSegmentCount > measured.Budget.ShortInteriorSegmentCount
                    || proposal.Budget.MicroSegmentCount > measured.Budget.MicroSegmentCount
                    || AddsCrossings(measured.Crossings, proposal.Crossings)
                    || proposal.Next.ViewBox.Select((size, axis) => size > initial.ViewBox[axis]).Any(larger => larger)
                    || proposal.Spans.Length > measured.Spans.Length + routeLengthTolerance
                    || proposal.Spans.Longest > measured.Spans.Longest + spanRatioTolerance
                    || !PreservesEdgeBudgets(initial, proposal.Next) || !proposal.IsValid()) continue;
                if (!ReferenceEquals(best.Next, initial) && !BetterScore(
                    [proposal.Budget.RoutesOverSuggestedBends, proposal.Spans.Length],
                    [bestMeasures!.Budget.RoutesOverSuggestedBends, bestMeasures.Spans.Length])) continue;
                best = proposal;
                bestMeasures = proposal.Measures;
            }
            if (ReferenceEquals(best.Next, initial)) break;
        }
        return best;
    }

    static List<ObscuringRoute> RoutesObscuringPinnedLabels(ArchScene scene, IReadOnlyList<LabelRect> pins)
    {
        var routes = new List<ObscuringRoute>();
        foreach (var route in scene.Routes)
        {
            if (!HasAutomaticRouteGeometry(route.Relation)) continue;
            var path = RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(route.Points));
            var clearance = RoutingGeometry.PinnedLabelClearance(route.Relation);
            var blocked = pins.Where(pin => !ReferenceEquals(pin.Relation, route.Relation)
                && RouteCrossings.DrawnPathViolatesClearance(path, pin, clearance)).ToList();
            if (blocked.Count > 0) routes.Add(new(route.Relation, route.Points, blocked));
        }
        return routes;
    }

    static List<(double Dx, double Dy)> PinnedLabelTranslations(List<ObscuringRoute> blockedRoutes)
    {
        double[][] offsets = [[0, 0], [0, 0]];
        foreach (var (relation, points, blocked) in blockedRoutes)
        {
            foreach (var (index, axis, low, high, clearance) in RoutingGeometry.PinnedLabelLaneObstacles(relation, points, blocked.Select(pin => (Rect)pin)))
            {
                var lane = RoutingGeometry.Coord(points[index], axis);
                offsets[axis][0] = Math.Min(offsets[axis][0], Math.Floor(low - clearance - lane));
                offsets[axis][1] = Math.Max(offsets[axis][1], Math.Ceiling(high + clearance - lane));
            }
        }
        // Try the smallest move first. A small perpendicular shift can keep the
        // displaced frame or a second lane clear of a fixed mask.
        var moves = offsets.SelectMany((range, axis) => range.Where(delta => delta != 0 && Math.Abs(delta) <= 64).SelectMany(delta =>
            new double[] { 0, -8, 8 }.Select(cross => axis == 0 ? (delta, cross) : (cross, delta)))).ToList();
        Js.Sort(moves, (a, b) => Js.Hypot(a.Item1, a.Item2) - Js.Hypot(b.Item1, b.Item2));
        return moves;
    }

    Placed ClearPinnedLabelRoutes(Placed finished)
    {
        var (initial, initialRouter) = finished;
        if (!whollyInferred || components.Count > 16 || connections.Count > 24
            || connections.Any(conn => !conn.ContainsKey("labelAt")
                && new[] { "labelDx", "labelDy", "labelSegment" }.Any(conn.ContainsKey))) return finished;
        var pins = initial.Labels.Where(label => label.Relation.ContainsKey("labelAt")).ToList();
        if (pins.Count == 0) return finished;
        var blockedRoutes = RoutesObscuringPinnedLabels(initial, pins);
        if (blockedRoutes.Count == 0) return finished;

        var crossings = PlacementCandidates.MeasuredCrossingPairs(initial.Routes, countAll: true);
        bool PreservesComposition(ArchScene next) => !AddsCrossings(crossings, PlacementCandidates.MeasuredCrossingPairs(next.Routes, countAll: true))
            && PreservesEdgeBudgets(initial, next) && PinnedLabelsPreserved(initial, next);
        var bounds = BoundsFor(initial.Boxes);
        var pinIndices = new HashSet<string>(pins.Select(pin => Js.Num(pin.RelationIndex!.Value)), StringComparer.Ordinal);
        JsMap<string, double> MeasureLabelProblems(ArchScene scene, double pinnedOwnershipTieTolerance) =>
            DrawnLabelProblems(scene, checkDrawnOwnership: true, checkTitleStrokes: true, pinnedOwnershipTieTolerance: pinnedOwnershipTieTolerance);
        const double competingPinTieTolerance = 0.0001;
        JsMap<string, double>? initialProblems = null;
        bool CheckLabels(ArchScene scene, HashSet<string>? detachedPins = null)
        {
            initialProblems ??= MeasureLabelProblems(initial, 0);
            var problems = MeasureLabelProblems(scene, competingPinTieTolerance);
            // Deleting the visited key during a Map iteration leaves the other keys to visit: a snapshot reads the same.
            foreach (var key in problems.Keys.ToList())
            {
                var parts = key.Split('/');
                var (kind, index) = (parts[0], parts.Length > 1 ? parts[1] : null);
                if ((kind != "ownership" && kind != "drawn-ownership") || index is null || !pinIndices.Contains(index)) continue;
                // Reject new ownership problems per pin and competing route, including ties.
                if (!initialProblems.Has(key)) return false;
                if (detachedPins?.Contains(index) == true) problems.Delete(key);
            }
            return PreservesLabels(initialProblems, problems);
        }
        var best = finished;
        var remaining = new HashSet<JsonObject>(blockedRoutes.Select(route => route.Relation));
        var remainingDetours = 8;
        foreach (var (relation, _, blocked) in blockedRoutes)
        {
            var previous = best.Candidate;
            foreach (var path in previous.PinnedLabelRouteCandidates(relation, blocked.Select(pin => (Rect)pin).ToList(), initial.ViewBox, previous.PathFor))
            {
                if (remainingDetours == 0) break;
                remainingDetours -= 1;
                var candidate = previous.WithPathFor(conn => ReferenceEquals(conn, relation) ? path : previous.PathFor(conn));
                var composed = ResolveConnectionComposition(initial.Boxes, candidate.PathFor, bounds, initial);
                var next = FinishAutomaticLabels(composed, true);
                var stillBlocked = RoutesObscuringPinnedLabels(next, pins);
                if (stillBlocked.Count >= remaining.Count
                    || stillBlocked.Any(route => ReferenceEquals(route.Relation, relation) || !remaining.Contains(route.Relation))
                    || !PreservesComposition(next) || !CheckLabels(next)) continue;
                if (stillBlocked.Count == 0)
                {
                    if (ValidatesCandidateScene(next, RouteSource.Of(candidate))) return new(next, candidate);
                    continue;
                }
                best = new(next, candidate);
                remaining = new HashSet<JsonObject>(stillBlocked.Select(route => route.Relation));
                break;
            }
            if (remainingDetours <= 0) break;
        }

        if (!ReferenceEquals(best, finished) && !ValidatesCandidateScene(best.Next, RouteSource.Of(best.Candidate))) best = finished;
        if (rawBoundaries.Any(boundary => boundary.Source["rect"].Truthy() || boundary.Source["pos"].Truthy() || boundary.Source["size"].Truthy())
            || initial.Routes.Any(route => !HasAutomaticRouteGeometry(route.Relation))) return best;
        // A compact plan can have several pinned masks across its routing lanes.
        // Translate the inferred arrangement while keeping nearby relationships
        // attached to their labels and preserving the rest of the label checks.
        var detachedPins = new HashSet<string>(pins.Where(pin =>
        {
            var points = initialRouter.PathFor(pin.Relation).Points;
            return RouteCrossings.DrawnPathRectClearance(RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(points)), pin, 20) > 20;
        }).Select(pin => Js.Num(pin.RelationIndex!.Value)), StringComparer.Ordinal);
        const int translationAttemptLimit = 8;
        foreach (var (dx, dy) in PinnedLabelTranslations(blockedRoutes))
        {
            if (routedPinnedLabelCandidates >= translationAttemptLimit) break;
            var boxes = new JsMap<string, Box>();
            foreach (var (id, box) in initial.Boxes.Entries) boxes.Set(id, PlacementCandidates.At(box, box.X + dx, box.Y + dy, box.Cx + dx, box.Cy + dy));
            if (boxes.Values.Any(box => box.X < 0 || box.Y < 0)) continue;
            var translatedBounds = BoundsFor(boxes);
            routedPinnedLabelCandidates += 1;
            var candidate = MakeRouter(boxes, translatedBounds, initial.RoutingOptions);
            var composed = ResolveConnectionComposition(boxes, candidate.PathFor, translatedBounds);
            var next = FinishAutomaticLabels(composed, true);
            if (MeetsDesktopTextFloor(next) && FrameEnclosures(boxes, next.Titles.Boundaries).Count == 0
                && candidate.PlanIsClear(next.ViewBox, checkProvisionalLabels: false, checkRoundedComponents: true)
                && RoutesObscuringPinnedLabels(next, pins).Count == 0 && PreservesComposition(next)
                && CheckLabels(next, detachedPins) && ValidatesCandidateScene(next, RouteSource.Of(candidate))) return new(next, candidate);
        }
        return best;
    }
}
