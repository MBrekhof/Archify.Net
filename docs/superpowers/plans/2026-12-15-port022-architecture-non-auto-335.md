# PORT-022: architecture without `layout.mode: "auto"` at v3.3.5 (chain card C4)

**Goal:** every architecture input that upstream v3.3.5 renders without `layout.mode: "auto"` renders to the same bytes
in the port, and every such input that v3.3.5 rejects is rejected with the v3.3.5 code, message and evidence (without
repair bundles, C14). Branch `repin-335`, red by design; this card must not turn any green test red.

**Chain:** `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (row C4, and the round-1 settlement F1: C4 takes
the functions of C13's files that the non-auto path calls). **Survey:** `.superpowers/sdd/2026-12-14-port014/survey-architecture.md`
(git-ignored; written by a subagent, measured with Node at both tags). **Card:** PORT-022 (CARD-3571), 64 red rows.

**What the survey measured:** of the 21 architecture inputs that render at both tags, none is byte-identical; 17 differ
in text size only (component title 11 to up to 14 px, sublabel 9 to 10.5 px, edge labels 8 to 10 px with weight 500 and
`textLength`), 4 also re-route one connection. Upstream moved the 1,239-line `render-architecture.mjs` into 25 modules
(about 7,500 significant lines new or changed), so this card is a re-port from the v3.3.5 sources, not a diff on the
v3.2.0 port.

## The non-auto path (read from the call graph at v3.3.5)

`compileArchitecture` (`architecture-compiler.mjs:33`) with `auto = false`: `automaticPositions`, `placementInput`,
`whollyInferred`, `inferredStructure`, `inferredBoxes` are null / false, `columnGroups` is `[]`, and
`chooseAutomaticPlacement` returns null (`architecture-placement.mjs:56`), so `state.automaticComposition` is null. The
compiler then runs (`:261-299`):

```
composition = simplifyFinishedComposition(
                fixedCanvasComposition(resolveConnectionComposition(components, pathFor, rawBoundaries)))
```

because every other pass returns its input on its first line when `auto` / `whollyInferred` /
`state.automaticComposition` / `automaticPositions` / `inferredStructure` is false:

| Pass (file:line of the guard) | Non-auto result |
|---|---|
| `fixedCanvasComposition` (placement:239) | `finishAutomaticLabels(initial)`, which itself returns `initial` unless `canMove` (composition, `!auto && !canMove`) |
| `repairFixedCanvasLabels` (placement:337) | input (`!auto`) |
| `simplifyFinishedComposition` (placement:380) | **runs in full**: blocked straight labels (`finishAutomaticLabels` with `canMove`), `router.simplifyFinishedRoutes` twice (plain, then detached labels), `router.repairFinishedRoutes`; each accepted change passes `labelProblems` / `preservesLabels` and `validatesCandidateScene` (scene validation in an isolated recording) |
| `alignNearlyFacingCards` 512, `improveFrameLanes` 546, `reserveFacingLabelSpace` 632, `compactJunctions` 665, `reflowSmallDiagrams` 714 (both calls), `reduceDenseCrossings` 775, `balanceFanOutPlacement` 864 (returns `ordinary`), `harmonizeColumnWidths` 899, `compactLateralSubtrees` 1032, `refineStructuredPlacement` 822 | input |
| `freeLoopSpine`, `retryCompactFanOut`, `refineAuthoredSidePlacement`, `reducePinnedLabelCrossings`, `refineAuthoredFaceOrder`, `clearPinnedLabelRoutes` (route-refinement 38-275) | input; the second `simplifyFinishedComposition(…, {tryIncidentRepairs: true})` at compiler:292 runs only when `auto` |

Reach into C13's files, by call site:

| Function (file) | Card | Why |
|---|---|---|
| `fixedCanvasComposition` (its `!automaticPositions` arm only), `repairFixedCanvasLabels` (guard), `simplifyFinishedComposition` (whole; its `clearsFrame && auto` title slide at placement:409 is unreachable non-auto) | C4 | compiler:262-265 |
| guard lines of the other 15 passes above, as `return input` with a `ponytail:` comment naming C13 | C4 | compiler:264-299 |
| `boundaryInsets` (automatic-placement.mjs) | C4 | `architecture-boundaries.mjs:88`, every framed diagram |
| `measuredCrossingPairs`, `routeSpanMeasures`, `compositionImbalance` (automatic-placement-candidates.mjs), `junctionBends` (junction-placement.mjs), and `measureCandidateScene` (composition:253) that calls them | **C13** | only callers are `measureCandidateScene`, whose only callers are passes in `architecture-placement.mjs` and `architecture-route-refinement.mjs` behind the guards above (grep over the architecture dir). The chain plan named the first three for C4 from the import list; the call graph moves them to C13 |
| `automaticComponentPositions` (validation:323) | C13 | under `reflowAutoPositions = auto && …` (validation:244) |
| `directedColumns`, crossed-leaf, facing-frame placement (compiler:138, 178-214) | C13 | `inferredBoxes` null / `automaticPositions` null |
| `chooseAutomaticPlacement`, `candidateLabelCheck`, `evaluateCandidateScene`, the bodies of the 15 passes | C13 | |

`layout.mode: "auto"` input until C13: the compiler throws `NotSupportedException("layout.mode \"auto\" is ported by PORT-031")`
on its first line. The three C13 rows stay red; no green row has `auto` (checked against `v335-manifest.json` in Task 1).

## Scope

| Upstream (v3.3.5) | Port file (new unless noted) | In C4 |
|---|---|---|
| `routing-geometry.mjs` (178) | `Architecture/RoutingGeometry.cs` | whole |
| `routing.mjs` (1,463) | `Architecture/Routing.cs` (rewritten) | `createRouter` with the options the architecture router sets: `distinctAutomaticPorts`, `countSharedEndpointCrossings`, `preferReadableRoutes`, `readabilityBottomMargin`, `frames`, `labelRectFor`, `acceptSimplification`; every other option at its default (see "Router options left out"); `createArchitectureRouter` with `fixedCanvas`, `automaticPlacement = false` |
| `routing-readability.mjs` (1,036) | `Architecture/RoutingReadability.cs` | `improveReadability` for the options above; `repairAutomaticPorts` branches (296, 911, 1027) left out (C13) |
| `routing-finished.mjs` (561) | `Architecture/RoutingFinished.cs` | `simplifyFinishedRoutes`, `repairFinishedRoutes`; `tryIncidentRepairs` is always false non-auto, its branches left out (C13); `repairMaskedApproach` is C13 (its only caller, placement:349, sits behind `repairFixedCanvasLabels`' `!auto` guard; review F1) |
| `architecture-boundaries.mjs` (313) + `boundaryInsets` | `Architecture/ArchitectureBoundaries.cs` | whole; change-mark badge width is the inactive constant 0 (C8) |
| `architecture-composition.mjs` (675) | `Architecture/ArchitectureComposition.cs` | everything but `measureCandidateScene` (C13): text rows and fits, `connectionLabelTextFit`, `resolveConnectionComposition`, `finishAutomaticLabels`, `drawnLabelProblems`, `labelProblems`, `preservesLabels`, `routeArrowheads`, `routeMarkerScale`, `endpointLabelZones`, `legendFits`, `meetsDesktopTextFloor`, `pinnedLabelsPreserved`, `frameEnclosures`; change markers inactive (C8) |
| `architecture-placement.mjs` | `Architecture/ArchitecturePlacement.cs` | the C4 rows of the reach table |
| `architecture-validation.mjs` (913) | `Architecture/ArchitectureValidation.cs` | every gate with v3.3.5 code, message and evidence (28 to 38 codes, survey item H); `offerOverlapRepairs` / `discoverFixes` probing and every `supportedFixes` left out (C14, decision 2) |
| `architecture-output.mjs` (285) | `Architecture/ArchitectureOutput.cs` | `renderSvg`, `renderComponent`, `renderBoundaryLabel`, `renderConnectionLabel`, `renderLegend`, `routeMarkerScale` markers, centred brand badges, `buildLayoutReport` as far as C4's rows need it (the `ok` / `diagram_type` keys and `--layout-json` for every type stay C9); drilldown `<a>`, `data-change*`, explanation passport inactive (C8) |
| `architecture-compiler.mjs` (464) | `Architecture/ArchitectureCompiler.cs` | the non-auto flow above; `componentCapacitySize`, `labelRepairDiagnostics`, `verifyLabelAnchorRelease`, `frameRepairSceneFits`, `referenceLabelGeometry`, `endpointRoute`, `finishedLabels`, `repairDiagnostics`, `enclosures`, `predictedEnclosures` are repair-only (C14) |
| `grid.mjs` (64), `labels.mjs` | `Grid.cs`, `Labels.cs` (existing) | the `defaultGridCellWidth` refactor (no behaviour change) |
| `render-architecture.mjs` (55) + `validateWithRepairs` | `ArchitectureRenderer.cs` (shrinks to the entry) | `validateWithRepairs` reduced to "validate, throw the diagnostics" (C14 adds repairs) |
| `shared/automatic-labels.mjs`: the architecture-only options C2 left out (`protectedEndpoints`, `onlyProtectedEndpoints`, `arrowheads`, `clearanceBorders`, `coversFrame`, `coversRouteStroke`, `ownershipMargin`, `repairOwnership`, `searchBand`, `coversOwnShaft`, `preferShaftAttachment`, and the code only they reach, listed on the card) | `Shared/AutomaticLabels.cs` (existing) | all; reached non-auto through `simplifyFinishedComposition` (`finishAutomaticLabels` with `canMove`) |

### Router options left out

| Option | Set by | Card |
|---|---|---|
| `repairAutomaticPorts` (`automaticPlacement`), `readablePorts`, `spreadLanes`, `frameClearance`, `separateRuns`, `sideFor`, `portOrderFor`, `compactFanOutChannels`, `moveLoopsFromSpine` | auto passes only (`routingOptions` in `architecture-placement.mjs` / `architecture-route-refinement.mjs`, and compiler:146) | C13 |
| `interiorSegmentPx`, `microSegmentPx` (non-default values), `maxPortSpacing`, `minimumPortSpacing`, `preferredCandidates`, `compositionFloors: false`, `crossingFreeGridFirst`, `componentGapPx`, `minimumTerminalSegmentPx` | class (`render-class.mjs`) and ERD (`erd-routing.mjs`) | C5 |

Each left-out branch keeps upstream's condition with a `ponytail:` comment naming the card, so the later card finds
the spot; the option is not in the C# options record until its card adds it.

## Decisions taken in this plan (Martin may veto)

1. **Two routers until C5.** The port's `Architecture/Routing.cs` (v3.2.0) also serves class (`ClassRenderer.cs:567`) and
   ERD (`ErdRenderer.cs:420`), whose callers are C5's. Rewriting it in place would move class rows that are green after
   C3. So the v3.2.0 router is renamed to `Routing320.cs` (`Routing320`, `Router320`, `RouterOptions320`; class and ERD
   call sites renamed, nothing else), and the v3.3.5 router takes upstream's names. C5 moves class and ERD to the new
   router and deletes `Routing320.cs`.
2. **Gates land with code, message and evidence, without repair bundles** (as C3 decision 1). The overlap and label-anchor
   probes (`offerOverlapRepairs`, validation:246-420 and 777-860, including the `compileArchitecture(…, {discoverFixes:
   false})` re-compile) and every `supportedFixes` / `Suggested fix:` text are C14. Where a message text embeds a probe
   result, the port writes the no-probe text (the text upstream produces with `discoverFixes: false`); the fault-receipt
   rows stay red until C14.
3. **`process.env.ARCHIFY_QUALITY_PROFILE` becomes the effective profile the caller passes** (the port's ruling, as the
   existing `ArchitectureRenderer.cs:116`).
4. **One class per upstream module, closures as fields.** Upstream's factories (`createArchitectureComposition`,
   `createBoundaryLayout`, `createPlacementPasses`, `createArchitectureValidator`, `createArchitectureOutput`) share the
   compiler's locals through closures; the port makes `ArchitectureCompiler` a `partial class` with one file per upstream
   module and the shared locals as fields. The router is a `sealed class Router` with `partial` files for
   `routing-readability` and `routing-finished`. The v3.2.0 `ArchitectureRenderer.Scene` is deleted.
5. **Intermediate fixtures before the end-to-end goldens**, so the router can be verified before composition exists:
   - `tests/fixtures/js/architecture-router.json`: for each architecture input of the corpus and of the C4 rows, the
     measured boxes, routing frames and connections, then `pathFor(conn).points` and both endpoint sides of the first
     router (`state.router`, compiler:160) and of the router after `simplifyFinishedComposition`. `acceptSimplification`
     and the `simplifyFinishedRoutes` / `repairFinishedRoutes` accept callbacks are recorded as call sequences with their
     answers (the `alNote` pattern of C2); the C# test replays the answers in call order and fails on a sequence mismatch.
   - `tests/fixtures/js/automatic-labels.json`: the C2 variants extended with the architecture options (14 more variants).
   Both captures sit above the `--shared-only` exit of `tools/capture-fixtures.mjs` (review F2), so
   `node tools/capture-fixtures.mjs --shared-only` re-captures them; they are read by `SharedLayerTests` / a new
   `ArchitectureRouterTests`.
6. **Order:** Task 1 (fixtures) in the main session; Tasks 2 and 3 in parallel worktrees (labels; router); Tasks 4 and 5
   sequential in the main tree (composition and output need both; validation needs composition).

## Tasks

### Task 1: fixtures (main session)

- `tools/v335-seeds/C4.json`: non-auto inputs from upstream's tests that reach v3.3.5 branches the corpus does not, each
  with its reach regex (C3 decision 4 pattern). Candidates, to be confirmed by reading each test:
  `architecture-readable-routing*.test.mjs`, `architecture-route-regressions`, `architecture-route-bends`,
  `architecture-return-margin`, `architecture-curve-crossings`, `authored-straight-routes`,
  `architecture-canvas-repair` (fixed `meta.viewBox`), `architecture-frame-recovery`, `architecture-component-diagnostics`
  (the new text-overflow codes), `architecture-aesthetic-composition`, `automatic-label-slots`. Targets: a blocked
  straight label (`simplifyFinishedComposition` first branch), a detached label re-attach, a `repairFinishedRoutes` change,
  `movable`'s authored-sides disjunct (`routing-finished.mjs:168`), a Showcase frame enclosure early return, a quality-profile boundary title slide, a fixed canvas
  with `sideOnly` standard early return, the three-row text fallback, a CJK title, a mono edge label with `textLength`,
  each new diagnostic code once (failure rows compare code, message, evidence only).
- The two `tests/fixtures/js/` captures of decision 5.
- One full `node tools/capture-fixtures.mjs` twice (byte-identical), `git status` showing only new files and manifests,
  and the list of new rows red in the port.

### Task 2: `AutomaticLabels` architecture options (worktree)

Port the options and the code only they reach from `shared/automatic-labels.mjs` v3.3.5. Done when every
`automatic-labels.json` cell is green. `RouteCrossings.HasNewPinnedLabelCompetitor` / `PinnedLabelFitsNewRoute` (card
note from the PORT-020 review): the architecture router passes route objects; the C# key is the route reference
(`ReferenceEquals`), not `Equals`.

### Task 3: router (worktree)

Rename to `Routing320` (decision 1), then port `routing-geometry`, `routing`, `routing-readability`, `routing-finished`
from v3.3.5 with the options in scope. Done when every `architecture-router.json` row is green, with the callback answers
replayed, and the class and ERD rows are unchanged.

### Task 4: compiler, boundaries, composition, placement subset, output (main tree, after 2 and 3)

Port in that order; delete `ArchitectureRenderer.Scene`. Done when the corpus rows of the card (`Render_is_byte_identical…`
6, `Evidence_render…` 1, `Grid_layout…` 1, `No_profile_fixture_is_advisory` 1, `V335_render…` `v335-no-feedback`, the five
explainer rows with an architecture child) and the C4 success rows are green.

### Task 5: validation (main tree)

Port `architecture-validation.mjs` without the probes (decision 2). Done when the C4 failure rows match code, message and
evidence, the CLI rows of the card (deliver 10, check provenance 5, finalize 18, render/demo 8, validate 5, evidence 1,
explainer receipt 1) and `RenderTool_WritesHtml…` are green, and `Invalid_diagram_diagnostics_match_upstream_receipt`
differs from upstream only in repair text.

### Task 6: full run, reviews

Full capture once more (no change), Core / Cli / Mcp against the PORT-021 numbers (Core 527, Cli 172, Cli browser 43,
Mcp 3): expected 15 Core, 48 Cli, 1 Mcp fewer, plus the new C4 rows green, none more red. Then the implementation review
(Mistral Vibe) and the final review (Fable subagent).

## C# traps (from the survey, section 6)

- `Js.Sort` (stable, V8's comparator tolerance) for about 100 `.sort(` calls; `Js.SortDefault` for `[first, second].sort()`.
- `JsMap` / `JsSet` for every `Map` / `Set` (insertion order drives tie-breaks; `new Map(boxes).set(id, moved)` keeps the
  key's position).
- Generators (`function*`) stay lazy (`IEnumerable` + `yield return`): `pinnedLabelLaneObstacles`, `closeParallelRuns`,
  `closeReciprocalLanes` in `routing-geometry`; consumers stop early.
- `Number.EPSILON` arithmetic in the router and `route-crossings`: keep the operation order, no reassociation.
- `scalableComponentText` (`/^[ -~·←↑→↓、。！？：；「」，“”\p{Unified_Ideograph}ぁ-ゖァ-ヺ가-힣]+$/u`)
  and the CJK test of `connectionLabelTextFit`: hand-written over runes with a `Unified_Ideograph` range table generated
  from Node like the existing tables in `JsText.cs`.
- Identity: `relation` objects key `Map`s and are compared with `===` (`label.relation === route.relation`); the C# keys
  are the `JsonObject` references. Spread copies (`{ ...route, ...routed }`) are new objects: copy, never mutate.
- Exceptions as control flow: `sceneValidationDiagnostics` catches a diagnostic error and rethrows anything else;
  `Diagnostics.WithIsolatedRecording` (C2) is the scope.
- `Math.hypot` through `Js.Hypot`; `Math.round` through `Js.Round`; numbers to strings through `Js.Num`.
- `JSON.stringify` of number arrays as `Set` / `Map` keys (`routing-finished.mjs:117`, `:229`, `architecture-validation.mjs:266`):
  `Js.Stringify`, never System.Text.Json (review F3).
- The `WeakMap` crossing-path cache keyed by the points array (`routing.mjs:1155-1160`): a reference-keyed memo.
- The new router calls the public `Geometry.HasAuthoredLabelPlacement` (`Shared/Geometry.cs`), not the private copy in
  today's `Routing.cs`.

## Assumptions

- A1. Non-auto inputs reach no code of C13's files beyond the reach table (read from the guards and the grep above; the
  C4 rows and the 21 corpus inputs are the check).
- A2. Without `change` / `emphasis` / `drilldowns` / `href` / `explanation`, the change-mark and drilldown code adds no byte
  (C3 A1, the same guards).
- A3. Validation's probes run only after a gate has failed, so a successful render never depends on them (validation:244-253
  and 777: every probe sits inside a failing branch). To confirm while porting Task 5.
- A4. The router options left out are never set on the non-auto path, so leaving them at their defaults is exact
  (`createArchitectureRouter` sets only the seven in scope plus the auto ones at their defaults when
  `routingOptions` is `{}`, compiler:143-158).
- A5. Recording the accept callbacks' answers and replaying them makes the router fixture independent of composition
  (decision 5); a router that calls the callback in a different order or count fails the row, which is the intended check.

## Outcome (2026-12-15)

- Commits on `repin-335`: `d97293f` (Task 1 fixtures), `95901f0` (Task 2), `00529b0` and `8eafe99` (Task 3), `7a2b480`
  (Task 4), `ef6db0e` (Task 5), `fc5018b` (diagnostics captured inside a recording), `ebb4e18` (review coverage seeds).
- Red after C4: Core 508 of 6,800 (527 at the start of the card; Task 1 added 32 red rows, all now green), Cli 150
  (215 at the start, all categories), Mcp 2 (3). No test turned red. Every C4 row is green: router 62/62, automatic labels,
  16 SVG seeds, 31 diagnostic seeds. The three `v335-auto*` rows throw the PORT-031 `NotSupportedException` (C13).
- Task 1: seed `repair-evidence-cb2931` keeps its reach `composition/label-route-clearance`. The first capture validated
  outside a diagnostic recording, which drops the shared gates' codes (`layout/constraint` fallback); `fc5018b` runs it
  inside a capturing recording as upstream's `validateWithRepairs` does.
- Codes without a row: `architecture/invalid-component-size` (the schema rejects the input first);
  `composition/label-arrowhead-mask`, `composition/label-route-ownership` and `composition/desktop-readability` as a
  structured diagnostic are `check-render-output`'s (C11). Router span `routing.mjs:1330` (`pathFor` of an uncached
  relation) was reached by no input (about 12,000 generated); it looks router-API-only.
- Beyond the plan: drilldowns are ported (their count changes component text rows); `ChangeEdgeLabelExtraWidth` lives in
  `Shared/ChangeMarks.cs`; the router and composition leave out further auto-only helpers, listed in their file headers
  and in the round-2/3 prompts. A3 holds (every probe sits in a failing branch).
- Still red with an architecture child, owned elsewhere: explainer `dia-check-error-showcase` (`subject.path` `/spec`,
  C12) and `pages/diagram-wide` (notices block, C12); checkout-ledger rows (C8), `validate --json` `issues` (C11),
  `--layout-json` (C9), repair evidence in `Invalid_diagram_diagnostics_match_upstream_receipt` and the CLI failure rows (C14).
- Reviews: `docs/reviews/2026-12-15-PORT-022/` (plan Vibe 0/2/1; implementation Vibe 0/0/0, Fable 0/2/2, all settled).
