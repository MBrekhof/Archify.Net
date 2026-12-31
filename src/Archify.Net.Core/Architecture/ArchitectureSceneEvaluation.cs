namespace Archify.Net;

// finishAutomaticLabels' options as a pass's `labelOptions(composed)` returns them.
sealed record LabelOptions(Func<LabelRect, bool>? CanMove = null, bool SideOnly = false, Func<LabelRect, bool>? RequiresSlot = null,
    bool EnforceSlot = false);

// evaluateCandidateScene's result: `{ candidate, next, ...measureCandidateScene(next, crossings), isValid }`. A pass that
// accepts it returns it as its `{ next, candidate }`.
sealed record CandidateEvaluation(Router Candidate, ArchScene Next, SceneMeasures Measures, Func<bool> IsValid)
{
    public List<CrossingPair> Crossings => Measures.Crossings;
    public RouteBudget Budget => Measures.Budget;
    public SpanMeasures Spans => Measures.Spans;
    public int Bends => Measures.Bends;
    public int Avoidable => Measures.Avoidable;
    public double Area => Measures.Area;
    public Imbalance Imbalance => Measures.Imbalance;
    public static implicit operator Placed(CandidateEvaluation evaluation) => new(evaluation.Next, evaluation.Candidate);
}

// architecture-placement.mjs at v3.5.0: candidateLabelCheck and evaluateCandidateScene, which the placement passes and the
// route refinements share.
public sealed partial class ArchitectureCompiler
{
    Func<ArchScene, bool> CandidateLabelCheck(ArchScene scene, Func<ArchScene, JsMap<string, double>>? measure = null)
    {
        measure ??= next => DrawnLabelProblems(next);
        JsMap<string, double>? baseline = null;
        return next => PreservesLabels(baseline ??= measure(scene), measure(next));
    }

    // Null when `earlyReject` or `repairLabels` turns the candidate down.
    CandidateEvaluation? EvaluateCandidateScene(JsMap<string, Box> boxes, Func<ArchScene, bool> checkLabels,
        List<ArchBoundary>? bounds = null, RouterOptions? routingOptions = null, bool useAllowance = false,
        bool repairFixedCanvas = true, Func<ArchScene, LabelOptions?>? labelOptions = null, bool checkDesktopFloor = false,
        bool checkEnclosures = false, bool checkRoundedComponents = false, bool tryIncidentRepairs = false,
        bool countAllCrossings = false, ArchScene? desktopFloorBaseline = null, Func<ArchScene, ArchScene?>? repairLabels = null,
        Func<ArchScene, bool>? canFinish = null, bool earlyReject = false)
    {
        bounds ??= BoundsFor(boxes);
        if (earlyReject && !useAllowance && !PreservesDirectedColumns(boxes)) return null;
        // The allowance is checked by the caller before it asks for a routed candidate.
        var candidate = useAllowance ? RoutePlacement(boxes, bounds, routingOptions)! : MakeRouter(boxes, bounds, routingOptions);
        var composed = ResolveConnectionComposition(boxes, candidate.PathFor, bounds);
        // finishAutomaticLabels and simplifyFinishedComposition never modify
        // viewBox, component boxes, boundary frame rects, or label/title font sizes.
        // Rejecting here avoids the expensive label-solver and finished-route
        // repair passes for candidates that already fail exact scene invariants.
        if (earlyReject && (
            !PreservesDirectedColumns(boxes)
            || (largeScene && TooManyBlockedRoutes(composed))
            || (checkEnclosures && FrameEnclosures(boxes, composed.Titles.Boundaries).Count > 0)
            || (checkDesktopFloor && !MeetsDesktopTextFloor(composed, baselineScene: desktopFloorBaseline))
            || (canFinish is not null && !canFinish(composed)))) return null;
        var options = labelOptions?.Invoke(composed);
        var placed = FinishAutomaticLabels(composed, repairFixedCanvas, options?.CanMove, options?.SideOnly ?? false,
            options?.RequiresSlot, options?.EnforceSlot ?? false);
        // Keep the reserved ports while trying the opposite side of a crowded shaft.
        if (routingOptions?.ReservedSides is not null && !checkLabels(placed)) placed = FinishAutomaticLabels(placed, repairFixedCanvas, sideOnly: true);
        // Shaft checks, validation and adoption must all see the same captions.
        var finished = SimplifyFinishedComposition(placed, candidate, tryIncidentRepairs) with { RoutingOptions = routingOptions };
        if ((repairLabels is null ? finished : repairLabels(finished)) is not { } next) return null;
        var crossings = PlacementCandidates.MeasuredCrossingPairs(next.Routes, countAllCrossings);
        return new(candidate, next, MeasureCandidateScene(next, crossings), () =>
            PreservesDirectedColumns(boxes)
            && (!whollyInferred || !FrameConflicts(boxes, next.Titles.Boundaries))
            && (!checkDesktopFloor || MeetsDesktopTextFloor(next, baselineScene: desktopFloorBaseline))
            && candidate.PlanIsClear(next.ViewBox, checkProvisionalLabels: false, checkRoundedComponents: checkRoundedComponents)
            && (!checkEnclosures || FrameEnclosures(boxes, next.Titles.Boundaries).Count == 0)
            && checkLabels(next) && ValidatesCandidateScene(next, RouteSource.Of(candidate)));
    }
}
