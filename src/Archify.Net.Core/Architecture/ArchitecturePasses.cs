namespace Archify.Net;

// architecture-placement.mjs at v3.3.5: the local refinement passes of an automatic composition (alignNearlyFacingCards,
// improveFrameLanes, tryFacingLabelSpacing / reserveFacingLabelSpace, compactJunctions, reflowSmallDiagrams,
// reduceDenseCrossings, balanceFanOutPlacement, compactLateralSubtrees). PORT-031 task D2 ports them here; until then each
// returns its input, which is what its upstream guard returns without an automatic composition.
public sealed partial class ArchitectureCompiler
{
    // ponytail: placement:512, C13 (PORT-031 task D2).
    ArchScene AlignNearlyFacingCards(ArchScene initial) => initial;
    // ponytail: placement:546 (`!state.automaticComposition`), C13 (PORT-031 task D2).
    ArchScene ImproveFrameLanes(ArchScene initial) => initial;
    // ponytail: placement:632 (`!whollyInferred`), C13 (PORT-031 task D2).
    ArchScene ReserveFacingLabelSpace(ArchScene initial) => initial;
    // ponytail: placement:665 (`!state.automaticComposition`), C13 (PORT-031 task D2).
    ArchScene CompactJunctions(ArchScene initial) => initial;
    // ponytail: placement:714 (`!state.automaticComposition`), both calls, C13 (PORT-031 task D2).
    ArchScene ReflowSmallDiagrams(ArchScene initial, bool direct = false) => initial;
    // ponytail: placement:775 (`!state.automaticComposition`), C13 (PORT-031 task D2).
    Placed ReduceDenseCrossings(ArchScene initial, ArchScene? beforeDirect, Router? initialRouter = null) => new(initial, initialRouter ?? router);
    // ponytail: placement:864 (`!state.automaticComposition`) returns `ordinary`, C13 (PORT-031 task D2).
    Placed BalanceFanOutPlacement(ArchScene initial, Placed ordinary) => ordinary;
    // ponytail: placement:1032 (`!state.automaticComposition`), C13 (PORT-031 task D2).
    ArchScene CompactLateralSubtrees(ArchScene initial) => initial;
}
