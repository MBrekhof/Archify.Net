# PORT-031 (C13): architecture `layout.mode: "auto"` at v3.3.5

Card CARD-3580, branch `repin-335`. Needs C4 (PORT-022, done). Upstream `C:\projects\archify` at v3.3.5 (read only).

## Goal

`layout.mode: "auto"` renders byte-identical to upstream v3.3.5. Today the compiler throws
`NotSupportedException("layout.mode \"auto\" is ported by PORT-031")` on its first line (`ArchitectureCompiler.cs:47`).

## Reach

The call graph from the auto branches of `compileArchitecture` is mapped in
`.superpowers/sdd/2026-12-16-port031/function-map.md` (git-ignored; every function with file:line, line count, callers,
its C# counterpart or `C13` marker). About 6,100 upstream lines are auto-only:

| Area | Lines |
|---|---|
| compiler auto branches, composition measures, boundaries/output/validation auto bits | ~280 |
| `automatic-placement.mjs` + parallel-path, straight-chain, frame-attachment placement | ~1,230 |
| the 15 placement passes, `chooseAutomaticPlacement`, `fixedCanvasComposition` auto arm | ~1,050 |
| candidate generators (`automatic-placement-candidates`, `structured-subtree-candidates`, junction, label-spacing, frame-lane, crossed-leaf) | ~2,050 |
| router options left out by C4, router API (`crossingPairs`, `loopSpineConflicts`, `planIsClear`, `pinnedLabelRouteCandidates`), readability passes, incident repairs, `repairMaskedApproach`, route refinement | ~1,470 |

Not in C13 (C14, repair): validation's `reflowAutoPositions` and the `automaticComponentPositions` re-placement
(validation:244, :310-329) sit inside `probeBoxSeparation`, behind `offerOverlapRepairs = discoverFixes`; output's
`verifyFixedHeight`; everything listed in section 4 of the map. `routingMetrics` (routing:1449) has no caller: left out.

## Test bar

- The three red `v335-auto*` rows (`ParityTests.V335_render_is_byte_identical_to_upstream`).
- 18 new rows from `tools/v335-seeds/C13.json` (`6dc0761`): the nine upstream architecture examples rewritten as first
  drafts the way `references/authoring-defaults.md:15` tells an author to start one (`layout.mode: "auto"`, no `pos`,
  `row`, `col`, `size`, no `meta.viewBox`), as `-draft` (no connection geometry), `-sides` (authored sides/routes/label
  placement kept) and two `-pinned` (first component's `pos` kept). Upstream renders 9 (SVG rows) and rejects 9
  (diagnostics rows: code, message, evidence; `supportedFixes` are C14).
- Nothing else turns red: Core, Cli, Mcp against the C9 numbers (Core 268, Cli 82, Mcp 2) minus the rows above.

Deviation from the card text: the card asked for rows from `architecture-auto-directed`, `-automatic-labels` and
`-canvas-repair` tests. The example drafts are realistic input (what the skill makes a model write) and cover inferred
structure, authored sides, a pinned card, frames, brands and drilldowns; Martin asked for small seed sets (2026-12-16).

## Tasks

Split along C# files so the four parallel tasks never edit the same file (map, section 3). Each task ends with its
module compiling and the end-to-end rows as the check once all have merged; a task may write a throwaway Node harness
in the scratchpad that calls the exported upstream function to compare intermediate output (not committed).

### Task P: plumbing, measures, shared generators (first, main tree)

- Compiler: remove the throw; `auto`, `whollyInferred`, `fitInferredBoundaryNesting`, `inferredStructure`,
  `inferredBoxes`, `columnGroups`, `sharedSinks`, `preservesDirectedColumns` computed as upstream (compiler:66-77,
  :134-142); `automaticComponentSize` (:46-64); `measureComponent`'s positions arm; `makeRouter` with
  `automaticPlacement` and `routingOptions` (:143-158); route budget, counters and `routePlacement` (:162-177); the
  `auto` arms of the pass chain (:259-299); `countRoutedPlacementCandidates` (:412-419).
- Composition: `spacingDebt`, `corridorMeasures`, `placementOrigin`, `refitBoxesToMargin`, `sceneBudget`,
  `measureCandidateScene`, `addsCrossings`, `exceedsRouteBudget`, `betterScore`, `pinnedLabelsPreserved`,
  `drawnLabelProblems`; the existing `whollyInferred` / `auto` branches start running.
- Boundaries `containNestedBoundaryFrames`; output `mode: 'auto'` and `routedPlacementCandidates` (output:81-85),
  `reflowAutoPositions` in `renderLegend` (:207, :230, without `verifyFixedHeight`); validation :94 and :171-191.
- Shared helpers used by two tasks: `evaluateCandidateScene`, `candidateLabelCheck`, `measuredCrossingPairs`,
  `compositionImbalance`, `routeSpanMeasures`, `cardsHaveClearance`, `move`, `layerOrder`, `alignedLeafPositions`,
  `crossingPlacementCandidates`, `frameAttachmentCandidates`, `junctionBends`, `labelBesideStraightShaft`,
  `frameLanePlacements`.
- `ArchScene` gains `RouterOptions? RoutingOptions`: `chooseAutomaticPlacement` returns
  `{ ...best.scene, routingOptions }` (placement:235), `finishAutomaticLabels` keeps it (composition:603), and D2 and C
  passes build their candidate routers from `initial.routingOptions` (placement:523, :650; route-refinement:44, :62,
  :109, :134, :177, :218, :345); `evaluateCandidateScene`'s `next` carries it (placement:501). (Review F1.)
- `rawBoundaries` loses `readonly`: the facing-frame branch reassigns `state.rawBoundaries` (compiler:208), and later
  `makeRouter` calls default to it. (Review F2.)
- The `C13` markers at `ArchitectureOutput.cs:6` and :176-177 (`verifyFixedHeight`) are C14: re-label them. (Review F3.)
- Splits the pass stubs of `ArchitecturePlacement.cs` into `ArchitectureInitialPlacement.cs` (D1),
  `ArchitecturePasses.cs` (D2) and `ArchitectureRouteRefinement.cs` (C) as `partial` parts of the same class;
  `SimplifyFinishedComposition` stays in `ArchitecturePlacement.cs` (D1 edits it).
- Signature stubs that the later tasks fill: `AutomaticPlacement.AutomaticComponentPositions`, `DirectedColumns` (B);
  `Router.CrossingPairs`, `LoopSpineConflicts`, `PlanIsClear`, `PinnedLabelRouteCandidates`, `RepairMaskedApproach` and
  the new `RouterOptions` fields (C).
- Done: builds; all non-auto rows unchanged (full Core run against C9's 268); the router fixture's asserts on the
  options the compiler passes still hold for non-auto input.

### Task B: automatic component positions (worktree, new files only)

`automatic-placement.mjs` except `boundaryInsets`, `parallel-path-placement`, `straight-chain-placement`, the
`placeFrameAttachments` family of `frame-attachment-placement` (~1,230 lines). Files: `AutomaticPlacement.cs`,
`ParallelPathPlacement.cs`, `StraightChainPlacement.cs`, `FrameAttachmentPlacement.cs`.

### Task C: router options, router API, route refinement (worktree)

The seven router options (`repairAutomaticPorts`, `readablePorts`, `spreadLanes`, `frameClearance`, `separateRuns`,
`compactFanOutChannels`, `moveLoopsFromSpine`) at the C4 markers; the readability passes (`straightenParallelCorridors`,
`uncrossEndpointPorts`, `simplifyResidualRoutes`, `separateNearbyLanes`, `separateParallelRuns`, the endpoint-turn branch
of `improveComplexRoutes`); `tryIncidentRepairs` and `repairMaskedApproach` in `routing-finished`; the router API;
`architecture-route-refinement.mjs` whole with `overBudgetPerpendicularRoutes`, `perpendicularSideFoldCandidates`,
`coordinatedFrameSwapCandidates`, `authoredFacePlacementCandidates` (~1,470 lines). Files: `Routing.cs`,
`RoutingReadability.cs`, `RoutingFinished.cs`, `RoutingGeometry.cs` if needed, `ArchitectureRouteRefinement.cs`, new
`AuthoredPlacementCandidates.cs`. Class and ERD rows (C5's router) must stay green.

### Task D1: initial placement and structured passes (worktree)

`chooseAutomaticPlacement`, the `fixedCanvasComposition` auto arm, `repairFixedCanvasLabels`, the title slide and
`tryIncidentRepairs` flag in `simplifyFinishedComposition`, the compiler's crossed-leaf block (compiler:178-214),
`refineStructuredPlacement`, `harmonizeColumnWidths`, and their generators (`centeredFanOut`, `terminalBranch`,
`sharedNeighbor`, `foldedChain`, group-move helpers, `compactTerminalPlacement`, `strongestLayerOrder`,
`frameEnclosureCandidates`, `directedColumnCandidates`, `spineShortcutCandidates`, `dualHubBipartiteCandidates`,
`sharedFrameTargetPlacements`, crossed-leaf placement) (~1,410 lines). Files: `ArchitectureInitialPlacement.cs`,
`ArchitecturePlacement.cs` (`SimplifyFinishedComposition` only), new `ArchitectureStructuredPasses.cs`,
`CrossedLeafPlacement.cs`, `SearchCandidates.cs`, `StructuredCandidates.cs`. The compiler block lands as a call into
`CrossedLeafPlacement` from the spot P leaves marked (P's file, one line).

### Task D2: local refinement passes (worktree)

`alignNearlyFacingCards`, `improveFrameLanes`, `tryFacingLabelSpacing` / `reserveFacingLabelSpace`, `compactJunctions`,
`reflowSmallDiagrams`, `reduceDenseCrossings`, `balanceFanOutPlacement`, `compactLateralSubtrees`, with
`nearAlignment`, `sharedSinkColumn`, `chainReflow`, `obstructedAxis` / `blockedLinkCount` / `directLink`,
`pendantSubtreeCandidates`, `junction-placement` and `label-spacing-placement` (~1,340 lines). Files:
`ArchitecturePasses.cs`, new `JunctionPlacement.cs`, `LabelSpacingPlacement.cs`, `ReflowCandidates.cs`,
`PendantSubtreeCandidates.cs`.

### Task E: merge, full run, review (main tree)

Merge B, C, D1, D2 onto `repin-335`; the 21 auto rows; then debug the reds row by row against upstream (the scratch
harnesses). Full Core / Cli / Mcp; one Vibe implementation round.

## Decisions taken in this plan (veto any)

1. Parallel worktrees made by hand from `repin-335` after P lands (an `isolation: "worktree"` agent cuts from master).
2. No new committed intermediate fixture (no `automaticComponentPositions` table): the 21 end-to-end rows are the bar;
   intermediate comparison is a scratch harness per task. Reason: pragmatism (Martin, 2026-12-16); the C4 router fixture
   took a day.
3. The router fixture keeps skipping auto inputs (`arRouterRows`): its option assert changes with auto input, and the
   end-to-end rows cover the router there.

## C# traps

As in the PORT-022 plan, section "C# traps": `Js.Sort` for `.sort(`; `JsMap` / `JsSet` for `Map` / `Set` (insertion
order); generators stay lazy (`IEnumerable` + `yield return`; candidate generators are consumed with early exits);
`Number.EPSILON` arithmetic order; `Js.Hypot` / `Js.Round` / `Js.Num`; identity of `relation` objects; spread copies are
new objects; `Js.Stringify` for JSON keys. New here: `new Map(boxes).set(id, moved)` keeps the key's position (every
candidate move); closures over `state` in `createPlacementPasses` are fields of the C# class.

## Outcome (2026-12-16)

- Commits on `repin-335`: `6dc0761` (fixtures), `271c318` (plan, review), `0b0261d` (Task P); the merges `6571625`
  (D2), `b635b50` (B, with `BoundaryInsets` made internal), `80a0f5c` (D1), `6b8fb6b` (C); `c3255ee` (merge wiring:
  `tryIncidentRepairs` passed to `RepairFinishedRoutes`, scene routes keep the router's `labelAt`); the review fix and
  these docs follow.
- All 21 auto rows are byte-identical: the three `v335-auto*` and the 18 `v335-c13-*` (9 SVG, 9 diagnostics).
- Red after C13: Core 265 of 7,144 (268 at C9; the three `v335-auto*` rows turned green, the 18 new rows went in green),
  Cli 82, Mcp 2. No test turned red.
- Task B also compared `automaticComponentPositions` and `directedColumns` with upstream on 342 inputs × 5 option sets
  (every upstream architecture fixture and example, as written, unpinned, and without geometry): 2,052 of 2,052
  identical (scratch harness, not committed).
- Deviations kept (review: unobservable): `balanceFanOutPlacement` and `harmonizeColumnWidths` re-measure a scene instead
  of carrying measures; two group keys are joined strings instead of `JSON.stringify`; `pinnedLabelTranslations` is
  built eagerly; `Router.WithPathFor` stands in for `{ ...previous, pathFor }`.
- Reviews: `docs/reviews/2026-12-16-PORT-031/`: plan, Vibe 0/3/1 (all taken); implementation, Vibe 1/1/3 (the blocking
  one not reproduced, the should-fix fixed).

## Assumptions

- A1. `shared/automatic-labels.mjs` has no auto-only branch beyond the options C4 ported (the plan review found no
  `auto` / `whollyInferred` identifier in it).
- A2. A successful auto render never reaches validation's probes (C4's A3 holds for auto too: the reflow sits in
  `probeBoxSeparation`, which runs after a gate fails).
