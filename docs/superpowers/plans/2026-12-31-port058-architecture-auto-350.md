# PORT-058: architecture `layout.mode: auto` at v3.5.0, the part every quality runs (chain card C9)

**Goal:** `compileArchitecture(arch)` for a `layout.mode: auto` diagram gives the scene upstream v3.5.0 gives, for every quality profile, when
none of the proposals of the showcase chooser is taken and no text or frame channel of PORT-059 applies. Branch `repin-350`, red by design. This card turns its 19 red tests green
(`.superpowers/sdd/2026-12-31-port049/red-list.md`, "C9") and turns no green test red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-31-port057-architecture-grid-350.md`.

**The upstream files are the list of work, not the table below.**

## Files

| # | Upstream (`renderers/architecture/`) | Port (`Architecture/`) | What |
|---|---|---|---|
| 1 | `automatic-placement.mjs` | `AutomaticPlacement.cs` | `frameComponentOrder`, `connectionPlan` with `prioritizeReciprocalPairs`; ranks by prevailing direction; `orderFrames`, `medianOrder`, `compactLayers`, `alternateAxis`; balanced regions; the visible row of a frame aligned with its rank; `boundaryHierarchy` with `strict` |
| 2 | `frame-row-order.mjs` | `FrameRowOrder.cs` | `directRouteInterference` (moved here), `orderFrameRows` |
| 3 | `hub-trunks.mjs` | `HubTrunks.cs` | two services with three common peers: banks, ports, lanes |
| 4 | `frame-spine.mjs` | `FrameSpine.cs` | up to eight paths through the frames, bands around them |
| 5 | `banded-frames.mjs`, `compress-frames.mjs` | `BandedFrames.cs`, `CompressFrames.cs` | grids of frames, stacked frames, rows slid into one span |
| 6 | `frame-attachment-lanes.mjs` | `FrameAttachmentLanes.cs` | a shared service between two frames, returns between frames, lanes along one frame |
| 7 | `frame-attachment-placement.mjs`, `frame-lane-placement.mjs`, `junction-placement.mjs`, `label-spacing-placement.mjs`, `structured-subtree-candidates.mjs`, `automatic-placement-candidates.mjs` | same names, and `StructuredCandidates.cs`, `PendantSubtreeCandidates.cs`, `ReflowCandidates.cs`, `SearchCandidates.cs` | the changed candidates; new: `peripheralFramePlacement`, `sharedFrameFanCandidates`, `spineFanOutCandidates`. `frameChannelPlacement` and `improvesOutlineRuns` wait for PORT-059 |
| 8 | `architecture-placement.mjs` | `ArchitectureInitialPlacement.cs`, `ArchitectureSceneEvaluation.cs`, `ArchitecturePlacement.cs`, `ArchitecturePasses.cs`, `ArchitectureStructuredPasses.cs` | the new passes before the local search; early rejection of a candidate; captions spaced and attached; `recoverWideFrames` |
| 9 | `architecture-route-refinement.mjs` | `ArchitectureRouteRefinement.cs` | `clearBypasses` |
| 10 | `architecture-composition.mjs` | `ArchitectureComposition.cs`, `ArchitectureMeasures.cs` | relationships in planning order; `frameConflicts`; `refitBoxesToMargin` with `maximumShift`; the text floor against a baseline scene |
| 11 | `architecture-compiler.mjs` | `ArchitectureCompiler.cs` | the plan, the first refit, `tryHubTrunks`, the last passes, declaration order in the result |
| 12 | `architecture-output.mjs` | `ArchitectureOutput.cs` | `data-reader-fit-cards` on a short drawing with notes (`layered-placement.mjs#automaticGeometry`) |

## Not in this card (PORT-059)

The chooser (`chooseArchitecture`), `prepared`, `placementStrategy`, `placementMemo`, the text channels (`needsTextChannels`,
`measuredChannels`, the banks), the tier planners and the frame channels. The options of `automaticComponentPositions` that only a strategy
sets are written here, because they sit inside the functions of row 1.

## Points to get right

- **Two orders of the relationships.** The router, the passes and the label search read the planning order; diagnostics, reports and output read
  the declaration order. `relationIndex` is always the declared one. `frameComponentOrder`, `connectionPlan`, `tryGridRoutes`,
  `tryHubTrunks` and the route refinements read the declaration order; `finishedLabels` starts from the scene in planning order.
- **The planning input is not the document**: `placementInput` holds the effective quality profile, the reordered components and connections.
- **`sort` changes its list in place** in several new functions (`row.sort`, `parents.sort`, `group.sort`): the order is visible afterwards.
- **A set or list that grows while it is read** (`for (const id of visited)`, `for (const entry of stack)`) visits the new entries.
- **An early rejection is not only a saving.** It skips the decrement of nothing, but it does skip label passes whose result a later step could
  reuse; the counters (`remainingPlacementRoutes`, `routedFrameLaneCandidates`, `routedStructuredCandidates`) must move as upstream moves them,
  since the layout report prints their sum.
- **Generators are lazy.** `fitFrameBands` reads `best` between two `yield`s of its own plan; candidates after a `break` are never made.
- **Comparisons with NaN** (`undefined` sizes, an empty `Math.max`) decide some guards.
- **The scene of the hub trunks carries `trunks`**: it switches off the frame channels and the last title pass.

## Proof

- The red rows of the red list.
- Documents compared with Node, with the chooser, the text channels and the frame channels switched off in Node by a loader hook, so that
  showcase diagrams compare too: the `auto` documents of the upstream tests, edits of them, and random ones aimed at the new frame passes.
- Each new condition switched once in one build; a small set of seeds in `tools/v350-seeds/C9.json`. Upstream functions that no document
  reached so far (README, "Not covered"): `packGrid`, `assignPorts`, `assignLanes`, the shared and stacked returns of
  `frame-attachment-lanes`, `placeIsolatedPeers`, `sweepColumns`, `strongestLayerOrder`. The random search aims at these first.
- The full suite without Browser against the state after PORT-057.

## Steps

- [ ] Rows 1 to 7 (candidates), then 8 to 11 (passes and compiler).
- [ ] The comparison with Node.
- [ ] Gemini plan round, decisions.
- [ ] The condition check; seeds where needed (one shared and one full capture).
- [ ] Full suite; Gemini implementation round; one commit; card, summary row, handoff.
