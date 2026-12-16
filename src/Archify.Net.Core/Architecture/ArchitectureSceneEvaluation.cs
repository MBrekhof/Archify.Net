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

// architecture-placement.mjs at v3.3.5: candidateLabelCheck and evaluateCandidateScene, which the placement passes and the
// route refinements share.
public sealed partial class ArchitectureCompiler
{
    Func<ArchScene, bool> CandidateLabelCheck(ArchScene scene, Func<ArchScene, JsMap<string, double>>? measure = null)
    {
        measure ??= next => DrawnLabelProblems(next);
        JsMap<string, double>? baseline = null;
        return next => PreservesLabels(baseline ??= measure(scene), measure(next));
    }

    CandidateEvaluation EvaluateCandidateScene(JsMap<string, Box> boxes, Func<ArchScene, bool> checkLabels,
        List<ArchBoundary>? bounds = null, RouterOptions? routingOptions = null, bool useAllowance = false,
        bool repairFixedCanvas = true, Func<ArchScene, LabelOptions?>? labelOptions = null, bool checkDesktopFloor = false,
        bool checkEnclosures = false, bool checkRoundedComponents = false, bool tryIncidentRepairs = false,
        bool countAllCrossings = false)
    {
        bounds ??= BoundsFor(boxes);
        // The allowance is checked by the caller before it asks for a routed candidate.
        var candidate = useAllowance ? RoutePlacement(boxes, bounds, routingOptions)! : MakeRouter(boxes, bounds, routingOptions);
        var composed = ResolveConnectionComposition(boxes, candidate.PathFor, bounds);
        var options = labelOptions?.Invoke(composed);
        var placed = FinishAutomaticLabels(composed, repairFixedCanvas, options?.CanMove, options?.SideOnly ?? false,
            options?.RequiresSlot, options?.EnforceSlot ?? false);
        var next = SimplifyFinishedComposition(placed, candidate, tryIncidentRepairs) with { RoutingOptions = routingOptions };
        var crossings = PlacementCandidates.MeasuredCrossingPairs(next.Routes, countAllCrossings);
        return new(candidate, next, MeasureCandidateScene(next, crossings), () =>
            PreservesDirectedColumns(boxes)
            && (!checkDesktopFloor || MeetsDesktopTextFloor(next))
            && candidate.PlanIsClear(next.ViewBox, checkProvisionalLabels: false, checkRoundedComponents: checkRoundedComponents)
            && (!checkEnclosures || FrameEnclosures(boxes, next.Titles.Boundaries).Count == 0)
            && checkLabels(next) && ValidatesCandidateScene(next, RouteSource.Of(candidate)));
    }
}
