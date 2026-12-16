namespace Archify.Net;

// architecture-placement.mjs at v3.3.5: the initial automatic placement (chooseAutomaticPlacement, the
// fixedCanvasComposition auto arm, repairFixedCanvasLabels) and the structured passes (refineStructuredPlacement,
// harmonizeColumnWidths), plus the compiler's crossed-leaf block. PORT-031 task D1 ports them here; until then each
// returns its input after its upstream guard.
public sealed partial class ArchitectureCompiler
{
    // compiler:178-214, called when `automaticPositions && !arch.meta?.viewBox`: placeCrossedLeaf, placeCrossedSinks and
    // facingFramePlacements may move `components`, replace `router` and reassign `rawBoundaries`.
    // ponytail: C13 (PORT-031 task D1): no crossed-leaf placement yet.
    void PlaceCrossedLeaves(JsMap<string, Box> routable, List<Frame> routingFrames)
    {
    }

    // ponytail: chooseAutomaticPlacement (placement:55-236) returns null unless `auto`; its search is C13 (PORT-031 task D1).
    ArchScene? ChooseAutomaticPlacement() => null;

    ArchScene FixedCanvasComposition(ArchScene initial)
    {
        if (automaticPositions is null || !meta["viewBox"].Truthy()) return FinishAutomaticLabels(initial);
        // ponytail: the `automaticPositions && arch.meta?.viewBox` recovery (placement:240-333) is C13 (PORT-031 task D1).
        return FinishAutomaticLabels(initial);
    }

    ArchScene RepairFixedCanvasLabels(ArchScene scene)
    {
        if (!auto || !meta["viewBox"].Truthy() || connections.Any(relation => relation["labelAt"].Truthy())) return scene;
        // ponytail: the masked-approach repair (placement:338-377, router.RepairMaskedApproach) is C13 (PORT-031 task D1).
        return scene;
    }

    // ponytail: placement:822 (`!inferredStructure`), C13 (PORT-031 task D1).
    Placed RefineStructuredPlacement(Placed finished) => finished;
    // ponytail: placement:899 (`!state.automaticComposition`), C13 (PORT-031 task D1).
    Placed HarmonizeColumnWidths(Placed finished) => finished;
}
