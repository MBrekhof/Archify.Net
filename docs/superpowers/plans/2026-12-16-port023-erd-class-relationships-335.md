# PORT-023: ERD and class relationships at v3.3.5 (chain card C5)

**Goal:** every ERD and class input that upstream v3.3.5 renders comes out byte-identical in the port, and every ERD
or class input that v3.3.5 rejects is rejected with the v3.3.5 code, message and evidence. Repair bundles are left out
(C14). Both types move from the v3.2.0 router to the v3.3.5 router, and `Architecture/Routing320.cs` is deleted. Branch
`repin-335`, red by design; this card must not turn any green test red.

**Chain:** `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (row C5). **Survey:**
`.superpowers/sdd/2026-12-14-port014/survey-erd-class-sequence-lifecycle.md` (git-ignored). **Card:** PORT-023
(CARD-3572), 10 red rows: Core 5 (`Render_is_byte_identical…` erd 4, `Erd_quality_option_reaches_the_gates_like_the_env_var`
1), Cli 5 (`subscription-billing.erd` in deliver 1, finalize 2, validate 2).

**Where the port stands:** the ERD port (`Erd/ErdRenderer.cs` 1,525 lines, `Erd/Grid.cs` 188) is still v3.2.0
throughout: one `Scene` class that routes inline through `Router320`. The class port is v3.3.5 after C3 except its
relationship routing (the bus and `OrdinaryRouter` over `Router320`, no `simplifyFinishedRoutes`, no corridor repair,
fixed 20 px marker boxes for labels). The v3.3.5 router (`Architecture/Routing.cs` with its partial files) has only the
options the architecture router sets.

## Scope

| Upstream (v3.3.5) | Port file | In C5 |
|---|---|---|
| `routing.mjs`, `routing-readability.mjs` (`createRouter` options) | `Architecture/Routing.cs`, `RoutingReadability.cs` (existing) | the options class and ERD set: `sideFor`, `portOrderFor`, `maxPortSpacing`, `minimumPortSpacing`, `preferredCandidates` (and `typeOwned` in readability, which is empty until it lands), `compositionFloors`, `crossingFreeGridFirst`, `componentGapPx`, `minimumTerminalSegmentPx`; the router's `ports` map is exposed and mutable (`erd-routing.mjs:239` overwrites reserved ports after `createRouter`, before the first `pathFor`) |
| `erd/render-erd.mjs` (89) | `Erd/ErdRenderer.cs` (shrinks to the entry) | `compileErd`: build the plan, validate, render; `buildLayoutReport` as far as today's rows need it (the `ok` key is C9) |
| `erd/erd-layout.mjs` (649) | `Erd/ErdLayout.cs` | whole: `measuredEntities`, `rowTextWidth`, `rowInsets`, `gridOwnsGeometry` / `autoGridGeometry`, `labelColumnGaps`, `sizeAutoCanvas`, `autoViewBox`, `domainCaptionRect`, `minimumErSourceTextPx`, `layoutScene`; the change-review pieces inactive (C8) |
| `erd/grid.mjs` (195) | `Erd/Grid.cs` (existing) | v3.3.5 `resolvedEntityWidth` (fit to text, change-mark widening inactive), `rowKeyColumnWidth` |
| `erd/erd-routing.mjs` (956) | `Erd/ErdRouting.cs` | whole: the plan as a value (`planRelationships`), `outerRowRoutes` / `outerRail`, `depthOrderedPorts` / `selectDepthOrder`, `selectRelationshipPlan`, `shortenCrossingApproach`, `hasCrossingAtAlignedPorts`, `relationshipGeometryConflicts`, trunks and lanes per plan, `placeRelationshipLabels` |
| `erd/erd-svg.mjs` (275) | `Erd/ErdSvg.cs` | whole except `canRemoveViewBox` (only reached with `discoverFixes`, its answer only feeds a legend fix text: C14) and the fixed-legend repair at `:189` (C14); change marks inactive (C8) |
| `erd/erd-validation.mjs` (906) | `Erd/ErdValidation.cs` | `validateEr` with `probe`, `rejectCrossings`, `geometryConflicts`, `resizedEntityId`, every gate with its v3.3.5 code, message and evidence, `sceneGeometryConflicts`, `crowdedMarkerPorts`, `canvasOverflow`, `rectGeometry`, and `referenceCandidates` with the unknown-endpoint candidates (`:587`, `:622`: computed whenever `!probe` and emitted as `evidence.candidates`; review F1; `oneEditAway` exists in `Shared/ReferenceCandidates.cs`); at `discoverFixes: false` (decision 2) |
| `class/render-class.mjs` `buildClassRouter`, `ordinaryRouter`, `classRoutesConflict`, `planClassRelationships`, `acceptsClassRoute`, `improveClassCorridors`, `routeFitsCanvas`, `placeRelationshipLabels`, `relationshipMarkers`, `endpointMarkerBoxes`, `renderedGlyphBox`, `finalLabelRects`, `NEW_PINNED_LABEL_ROUTE_DISTANCE` | `Class/ClassRenderer.cs` (existing) | all; plus the two C3 leftovers on the card (`suggestLabelObstacleFix` with `viewBox`, `[...types, ...markers]` and `strictObstacles`; re-check `minimumClassSourceTextPx` against `labelPlacement.labels`) |
| `architecture/routing320` (the port's) | `Architecture/Routing320.cs` | deleted |

Left out, each with a `ponytail:` comment naming its card where upstream's code sits:

| Left out | Card |
|---|---|
| ERD `bandGridRepair`, `entityResizeResult`, `sceneProbe`, `repairSceneFits`, `pinnedLabelsStayClear`, `relationshipRepairGeometry`, `rebuildScene`, the verified bundles and `enrichDiagnostics`; class `moveClearsRelationships`, `verifyClassChanges`, `openClassCellFix`, `addRelationshipRepairs`, `canRemoveViewBox` | C14 (PORT-032) |
| change review, `previousType`, `emphasis`, change-mark widths and marker suffixes in ERD | C8 (PORT-026) |
| `ok`, `routedOverlapProbes`, `boxSeparationPairs` in the layout JSON | C9 (PORT-027) |

## Decisions taken in this plan (Martin may veto)

1. **ERD is re-ported from the v3.3.5 modules, not patched.** Upstream split the renderer into five files whose stages
   call each other through late-bound accessors (`getValidation`, `getSvg`, `getRelationshipPlan`), and the plan became
   a value that `selectRelationshipPlan`, `selectDepthOrder` and `shortenCrossingApproach` build up to four times. The
   v3.2.0 `Scene` routes once in its constructor and cannot hold that. As in C4 decision 4: one `partial class
   ErdCompiler` with a file per upstream module and the shared locals as fields; the plan is a C# record whose
   `PathFor` / `ConnectionEndpointSide` / `InferredSides` are delegates, so `shortenCrossingApproach`'s
   `{ ...plan, pathFor: … }` is a `with` copy. The 63 declarations upstream moved unchanged keep their existing C#
   bodies.
2. **Gates land with code, message and evidence, without repair bundles** (C3 decision 1, C4 decision 2). `validateEr`
   runs as upstream does at `discoverFixes: false`: `canProbe` is false, so `widthRepair` answers `unverified` without
   a probe, and messages take that branch. The `Erd_fault_diagnostics…` rows (16) and the class fault rows stay red
   until C14.
3. **Router options: two corrections to the C4 table.** `interiorSegmentPx` and `microSegmentPx` are set by no
   renderer (grep over `renderers/`), so they stay constants and leave the C5 list. `sideFor` (class and ERD) and
   `portOrderFor` (ERD's `depthOrderedPorts`) move from C13 to C5; C13 keeps only its own uses.
4. **`process.env.ARCHIFY_QUALITY_PROFILE` becomes the effective profile the caller passes** (C4 decision 3,
   `erd-layout.mjs:74`, `render-class.mjs:70`).
5. **Intermediate router fixture before the end-to-end goldens**, as C4 decision 5: `tests/fixtures/js/class-erd-router.json`
   records each `createRouter` call of the class and ERD renderers over the corpus and the C5 seeds: the boxes, the
   connections, the scalar options, and the callback options as answer tables keyed by their arguments (`sideFor`,
   `portOrderFor`, `preferredCandidates`: pure functions of the state at call time, so a lookup that misses fails the
   row; the `preferredCandidates` table also holds the calls `followsPreferredCorridor` makes from the readability sweep,
   review F4); after the ERD `ports.set` overrides, every `pathFor(conn).points` and both endpoint sides. The class
   `simplifyFinishedRoutes` accept and `shouldConsider` callbacks are recorded as call sequences with their answers and
   replayed in order (C4's pattern). `ClassErdRouterTests` replays it. Captured above the `--shared-only` exit.
6. **`erd-unplaced-labelled` becomes parity.** Upstream fixed the TypeError; the port's `internal/unclassified`
   deviation goes from `docs/deviations.md`, the handoff's "Known deviations" and `ArchifyNet.Render`'s XML remarks.
7. **Order:** Task 1 (fixtures) and Task 2 (router) in the main tree; then Task 3 (ERD) in a worktree made by hand from
   `repin-335` and Task 4 (class) in the main tree, in parallel; Task 5 after both.

## Tasks

### Task 1: fixtures (main tree)

- `tools/v335-seeds/C5.json`: ERD and class inputs from upstream's tests that reach v3.3.5 branches the corpus does not,
  picked by V8 coverage of `erd/*.mjs` and of the class routing functions, each with its source and reach regex.
  Targets: an outer rail kept and one rejected (each of the four fall-backs in `selectRelationshipPlan`), a depth-order
  plan kept and one rejected, `shortenCrossingApproach` accepted, a collapsed route, an unpinned table widened to its
  text, a showcase auto canvas grown for a domain caption, trunk bridges under the new plan; class: a bypass shortened
  by `simplifyFinishedRoutes`, both `improveClassCorridors` families (same-side bypass, ambiguous corridor split), a bus
  group rejected (`separateFallbackRoutes`), a label moved off a rendered glyph box. Failure seeds (`fails: true`), one
  per new ERD code (`erd/entity-outside-canvas`, `erd/entity-overlap-summary`, the domain caption and band codes) and
  the class label-overlaps-type hint: compiled in process with `discoverFixes: false` inside a capturing recording, as
  C4's (`compileErd` and `compileClass` are not exported: `taggedImport` adds the export).
  Upstream tests exist for the outer rail kept and rejected (`erd-rendering.test.mjs:209`, `:266`), the collapsed route
  (`:1587`), the widened table (`erd-label-capacity.test.mjs:74`), trunk bridges and the class bus; none for depth order,
  `shortenCrossingApproach`, the caption-grown canvas, class simplification, either corridor family, a rejected bus or
  a label moved off a glyph box (review Q7). Those seeds are built by hand or generated, kept only when V8 coverage
  shows the target lines run; a target no input reaches is listed in the outcome instead.
- The router fixture of decision 5.
- Two full `node tools/capture-fixtures.mjs` runs, byte-identical; `git status` shows only new files and manifests; the
  list of new rows red in the port.

### Task 2: router options (main tree)

Add the options of the scope table to `RouterOptions` and replace each `ponytail: … C5 (PORT-023)` site with
upstream's code; expose `Ports`. Beyond the marked sites (review F2, F3):
- `Routing.cs:162` (`orderFor` / `maxSpacing`) and `:625` (`sideFor?.(conn, endpoint) ||`), today marked C13: decision 3
  moves them to C5; their comments keep only the C13 parts.
- `followsPreferredCorridor` and `typeOwned` (`routing-readability.mjs:158-173`) and every `typeOwned.has(conn)`
  disjunct the port dropped: upstream `:57`, `:61`, `:190`, `:259`, `:278`, `:349`, `:416`, `:587`, `:665`, `:742`,
  `:831`, `:920`, `:965`, which in `RoutingReadability.cs` today read only `Untouchable(conn)` (`:51`, `:63`, `:66`, `:167`,
  `:187`, `:240`, `:291`, `:350`, …); each site of upstream's list is checked, also those inside C13 passes, which keep
  the disjunct in their `ponytail:` comment. The interior comparison is `Js.Stringify` of the point arrays, not a
  sequence comparison. Done when every `class-erd-router.json` row is green with the ERD/class callers still on
`Router320` (the fixture drives the router directly), and `architecture-router.json` stays 62/62.

### Task 3: ERD (worktree)

Port the five modules (decision 1), switch `ErdRenderer` to `ErdCompiler`. Done when the four ERD render rows, the
quality-option row, the C5 ERD seeds (SVG and diagnostics) and the 24 ERD render rows plus `v335-locale-ru/th` that
pass today are green, and `Erd_layout_report…` / `Erd_fault_diagnostics…` fail only on C9 / C14 keys.

### Task 4: class relationships (main tree)

Port `planClassRelationships` and its helpers onto the new router; the two C3 leftovers. Done when every class row green
after C4 stays green and the C5 class seeds are green.

### Task 5: close (main tree, after 3 and 4)

Delete `Routing320.cs` (no reference left: `find_references` on `Router320`, `Routing320`, `RouterOptions320`); the
deviation of decision 6; the Cli rows (`subscription-billing.erd` in deliver, finalize, validate). Full capture once
more (no change); Core / Cli / Mcp against the PORT-022 numbers (Core 508, Cli 150, Mcp 2): expected Core 5 and Cli 5
fewer, the new C5 rows green, none more red. Then the implementation review (Mistral Vibe) and the final review (Fable
subagent).

## C# traps (survey section 5, plus C4's list)

- `Js.Sort` for every comparator sort (ties: `ports.sort` by distance to the rail, `channels.sort`, class
  `candidates.sort(length)`); `[...new Set(numbers)]` de-duplicates with SameValueZero (`-0` equals `0`): `JsSet<double>`.
- `depthOrderedPorts`: `new Map(coordinates.map((value, rank) => [value, rank]))` over doubles; `Math.sign` of a
  difference; `ranks[axis].get(peer[axis])` never misses (every centre is in the map).
- `Math.min(...[])` / `Math.max(...[])` on empty spreads (`outerRowRoutes` `minRow` with no grid tables, `distance(…)`
  in `shortenCrossingApproach`).
- Identity: relationships key every `Map` / `Set` and are compared with `===`; `candidate.resolvedLabelPoints.set` in
  `shortenCrossingApproach` mutates the map the spread copy shares with `plan` (upstream's `{ ...plan }` is shallow):
  the C# copy shares the same `JsMap` reference on purpose.
- Generators: `relationshipGeometryConflicts` is lazy and `relationshipGeometryStaysClear` stops at the first element
  (`IEnumerable` + `yield return`).
- `withDiagnosticRecordingSuppressed` around each probe `validateEr`: `Diagnostics.WithRecordingSuppressed` (C2).
- `relationshipGeometryConflicts` yields arrays whose content is never compared beyond emptiness in C5; the
  `geometryConflicts` list feeds repair text only (C14).
- `Math.hypot` through `Js.Hypot`, `Math.round` through `Js.Round`, numbers to strings through `Js.Num`.
- JS `<`, `<=`, `>`, `>=` on strings compare UTF-16 code units: `string.CompareOrdinal`, never a culture compare
  (`erd-validation.mjs:559` `entity.id >= other.id` orders the overlap pairs; `erd-routing.mjs:291-293` the lane keys;
  review F5).
- `entity.x || 0` (`erd-routing.mjs:196`, `bandKey`) is `Js.Or`; `JSON.stringify(a) === JSON.stringify(b)` over point
  arrays (`followsPreferredCorridor`) is `Js.Stringify` on both sides (review F6).

## Assumptions

- A1. The repair code left out (C14 table) runs only after a gate has failed, so a successful render never depends on
  it (`validateEr` builds no probe with `discoverFixes: false`; `canRemoveViewBox` and the fixed-legend repair sit
  behind `discoverFixes`, and their answers only add fix text). To confirm while porting Tasks 3 and 4.
- A2. Without `change`, `previousType` or `emphasis`, the ERD change-review code adds no byte (survey section 4; C3 A1).
- A3. The callback options are pure at call time (decision 5): `preferredCandidates` reads `trunkAssignments` and
  `laneOffsets`, which `planRelationships` fills after `createRouter` and before the first `pathFor`. A lookup miss in
  the replay disproves it for that row.
- A4. `Erd_quality_option_reaches_the_gates_like_the_env_var` needs no repair text (its expected receipt is
  `erd-crossing-showcase.erd.expected.json`); if it does, it moves to C14.
- A5. The ERD rows green today stay green after the re-port; the 24 render rows and two locale rows are the check.

## Outcome (2026-12-16)

- **Commits on `repin-335`:**
  - `061abf8` (Tasks 1 and 2), `f9b0087` (Task 4), `8ca053c` (round 2 fixes);
  - `a162033` (Task 3, made in the hand-made worktree `c5-erd`, merged in `2513467`);
  - `4592711` (Task 5: `Routing320.cs` deleted).
- **Red after C5:** Core 492 of 6,900 (PORT-022: 508), Cli 145 (150), Mcp 2 (2). No test turned red. Turned green:
  - the 5 PORT-023 rows;
  - 11 `Erd_fault_diagnostics` rows, including `erd-unplaced-unlabelled` and the new `erd-unplaced-labelled` parity
    row (decision 6);
  - every C5 seed row (13 SVG, 6 diagnostics);
  - router replays: `class-erd-router.json` 81/81, `architecture-router.json` 62/62.
- **Still red with an ERD or class child, owned elsewhere:**
  - the 28 `Erd_layout_report` rows, on `ok` only (C9);
  - 5 `Erd_fault_diagnostics` rows, on `verifiedEntityWidth`, `verifiedGridLayout`, `verifiedRepair` and probe
    wording (C14);
  - the v335-change, v335-emphasis and checkout-ledger ERD/class rows (C8);
  - the class layout reports for payment-processors and payments, and the class fault rows inheritance-kind and
    title-text-capacity (all red before C5; C9 / C14);
  - the three `layout/*.erd` Cli inspect rows (empty inspect output for every type).
- **Task 1:**
  - 19 seeds. The random searches drew values the schema refuses (`zero-or-many` / `zero-or-one` cardinalities, a
    realization into a class). `assemble.py` mapped them to `many` / `one` and an interface target, then re-checked
    each seed through the real CLI and V8 coverage.
  - `width-fit` has no relationship, so its reach is `data-er-row=`.
  - Two full captures were byte-identical. The capture script did not change after them, so the plan's third
    capture was not run.
- **Unreached targets** (about 6,500 generated ERD inputs plus hand-built ones):
  - `selectRelationshipPlan`'s candidate-collapsed (`erd-routing.mjs:692`), facing-collapsed (`:716`),
    caption-overlap (`:723`) and budget (`:729`) fall-backs;
  - `selectDepthOrder`'s collapsed rejection (`:938`).
  - `simplifyFinishedRoutes` accepting a class route was reached only on a failing input (`simplify-accepted`,
    `layout/marker-capacity`).
- **Beyond or beside the plan:**
  - The ERD gates and legend get the effective profile, as the class port does; upstream reads
    `env || meta.quality_profile` inside the gate.
  - `relationshipGeometryConflicts` yields the conflict kind only; its payload is C14's.
  - C14 also keeps `captionGapX`, `sceneGeometryConflicts` and the `geometryConflicts` / `resizedEntityId` validation
    options.
  - The class marker boxes leave out `typeId` (C14).
  - `followsPreferredCorridor` compares point lists element-wise, which equals `JSON.stringify` equality (rounds 2,
    3 and 4 agree).
- **Reviews:** `docs/reviews/2026-12-16-PORT-023/`, all settled.
  - Plan, Vibe: 2/3/1.
  - Implementation, Vibe: 0/2/0 (Tasks 1, 2, 4) and 0/0/0 (Tasks 3, 5).
  - Final, Fable: 0/0/1. The accepted risk is the NaN-key sort ceiling, already documented at `Js.cs:174`.
