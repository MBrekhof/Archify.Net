namespace Archify.Net;

// architecture-route-refinement.mjs at v3.3.5 (createRouteRefinements): the route refinements after placement. PORT-031
// task C ports them here; until then each returns its input, which is what its upstream guard returns for a diagram
// without `layout.mode: "auto"`.
public sealed partial class ArchitectureCompiler
{
    // ponytail: route-refinement:58 (`!automaticPositions`), C13 (PORT-031 task C).
    Placed FreeLoopSpine(Placed finished) => finished;
    // ponytail: route-refinement:40 (`!state.automaticComposition`), C13 (PORT-031 task C).
    Placed RetryCompactFanOut(Placed finished) => finished;
    // ponytail: route-refinement:92 (`!whollyInferred`), C13 (PORT-031 task C).
    Placed RefineAuthoredSidePlacement(ArchScene initial, Router initialRouter) => new(initial, initialRouter);
    // ponytail: route-refinement:160 (`!auto`), C13 (PORT-031 task C).
    Placed ReducePinnedLabelCrossings(ArchScene initial, Router initialRouter) => new(initial, initialRouter);
    // ponytail: route-refinement:196 (`!whollyInferred`), C13 (PORT-031 task C).
    Placed RefineAuthoredFaceOrder(Placed finished) => finished;
    // ponytail: route-refinement:270 (`!whollyInferred`), C13 (PORT-031 task C).
    Placed ClearPinnedLabelRoutes(Placed finished) => finished;
}
