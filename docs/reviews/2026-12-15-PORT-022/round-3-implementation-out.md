# PORT-022 round 3 (final implementation review, independent)

Reviewer: Claude Fable 5.2, in-session subagent, fresh context, told not to open any `round-2-*` file. Its final message,
saved verbatim by the main session.

No port/upstream divergence found on a non-auto, schema-valid input. The four findings are two test-coverage gaps and two
accepted risks. Nothing was built or run in C#; every "matches" below is from reading both sides to the end, plus Node runs
of upstream where stated. The router slice (Q2-Q4) and the composition slice (Q5-Q6) were read by two forks of this
reviewer; the reviewer read validation, output, compiler, renderer and the capture, and re-read `simplifyFinishedRoutes`
and `repairFinishedRoutes` / `alternatives` / `install` as a spot check of the router fork.

## Findings

**F1 — SHOULD-FIX. In-scope router branches that no fixture row executes.** VERIFIED (V8 coverage of upstream
`compileArchitecture` over the 53 inputs of `architecture-router.json`; both sides of each span read and found equal).
- `routing-finished.mjs:92-97` (jog-removal candidates of `simplifyFinishedRoutes`) -> `RoutingFinished.cs:120-125`.
- `routing-finished.mjs:214` and `295-316` (`keepEndpointSides` never true, the 6-point `nearBypass` never runs) ->
  `RoutingFinished.cs:250-252`, `322-344`, and the `keepEndpointSides` terms at `:264`, `:287`, `:348`.
- `routing.mjs:553-554` and `570-571` (outside-channel candidate never accepted) -> `Routing.cs:445-468`.
- `routing.mjs:706-710` (grid budget of 64 exhausted) -> `Routing.cs:546`.
- `routing.mjs:1330` (`pathFor` of a relation the plan did not cache) -> `Routing.cs:916`.
- Input that goes wrong: none claimed; a wrong edit in these spans would leave all 53 rows green.
- Fix: add C4 seeds for a finished route with a jog shorter than 28 px, and for a 6-point obstacle bypass on inferred faces
  with a stretch or crossing flag. Likely sources are upstream `test/architecture-route-bends.test.mjs` and
  `architecture-route-regressions.test.mjs`; reach on `routing-finished.mjs:92` and `:300`.

**F2 — SHOULD-FIX. Four validation codes have no row anywhere, one of them a stated choice.** VERIFIED (grep of tests,
fixtures and goldens; upstream run in Node; port read next to the output).
- Codes without a row: `architecture/boundary-connection-label-overlap` (the "no severity, normalised to error" choice,
  `ArchitectureValidation.cs:576-590`), `layout/self-loop-ports` (`:438-454`), `composition/arrowhead-collision`
  (`:487-509`), `architecture/invalid-component-size` (`:117-126`).
- The plan's Task 1 asked for "each new diagnostic code once"; the 27 goldens hold 16 codes and none of these.
- Upstream's output for the inputs below matches what the port writes, by reading: severity `error`; boundary-overlap
  subject `{diagramType, collection, index}` with evidence `{boundaryLabel}`; self-loop subject without `id`, evidence with
  `fromSide`/`toSide`/`points`; arrowhead subject without `id`, evidence without `otherId`.
- Inputs to add as failure seeds (all `meta.title` only unless stated, components `type: backend`, default size):
  - Boundary overlap: `quality_profile: standard`; `a` at [120,160], `b` at [520,160]; boundary `Zone one` wrapping `a`;
    connection a->b, label `calls the downstream service api now`, `labelAt: [180,150]`.
  - Self-loop: `a` at [100,100], `b` at [400,100]; connection a->a, label `retry`, `fromSide: top`, `toSide: top`; plus
    a->b. Upstream reports 14px.
  - Arrowhead collision: `quality_profile: showcase`; `a` [60,60], `b` [60,200], `d` [60,340], `t` [420,200] with
    `size: [60,24]`; three connections into `t`, each `toSide: left`. Upstream gives three `composition/ambiguous-corridor`
    then three `composition/arrowhead-collision`.
  - Invalid size: `a` at [100,100] with `size: [0,60]`.
- Scripts: `C:\Users\marti\AppData\Local\Temp\claude\s\085996379969\scratchpad\review3\main\uncovered.mjs` and `bcl.mjs`.

**F3 — ACCEPTED-RISK. The router capture logs three option keys only.** VERIFIED by reading.
- `tools/capture-fixtures.mjs:712` writes `frames`, `fixedCanvas`, `automaticPlacement`; `ArchitectureRouterTests.cs:25`
  asserts `automaticPlacement` false only.
- Any other key upstream passed would be dropped and show up as a geometry mismatch that does not name A4.
- None is passed without auto: `architecture-compiler.mjs:143-160` calls `makeRouter(routable)` with `routingOptions = {}`,
  and `Assert.Single(row["routers"])` (`:24`) shows one router per input.
- Fix: log `Object.keys(options).sort()` and assert the set.

**F4 — ACCEPTED-RISK. The diagnostic goldens are not what upstream's CLI reports.** VERIFIED (upstream
`render-architecture.mjs` run with `ARCHIFY_DIAGNOSTIC_FORMAT=json` on the 27 failure seeds; script `cli-vs-golden.mjs`).
- 7 of 27 rows are identical to the CLI. Message text differs in 11 rows (`Suggested fix:` and the labelAt guidance),
  `subject.path` is added by a repair in 10, the rest differ in evidence only (`verifiedRepair`, `candidates`).
- Codes, order and severities agree in all 27, and every difference is repair content (C14, plan decision 2).
- Until PORT-032 the port's text for `layout/component-overlap` and `architecture/connection-label-overlap` is the
  `discoverFixes: false` text, not the CLI's.
- Fix: none in this card; when C14 lands, re-capture these rows through `validateWithRepairs`.

## Q1: round-1 findings marked TAKEN

- F1 (`repairMaskedApproach`): FIXED. Not ported; marked C13 at `ArchitecturePlacement.cs:33` and `RoutingFinished.cs:8-10`.
- F2 (`--shared-only`): FIXED by reading. The router capture (`capture-fixtures.mjs:659-766`) sits above the
  `--shared-only` exit, and `registerHooks` moved to a top-level import. Not run (it writes fixtures).
- F3 (`JSON.stringify` keys, WeakMap): FIXED. `PointsKey` -> `Js.Stringify` at `RoutingFinished.cs:33-34`, used at `:164`,
  `:253`, `:271` (the prompt's `:117` / `:229` are stale; at v3.3.5 the keys are `routing-finished.mjs:133`, `:216`,
  `:233`). The crossing-path cache is a reference-keyed `ConditionalWeakTable`; no port code mutates a points list in
  place. The validation keys (`pairKey` `:254`, `problemKey` `:268`) are OBSOLETE: probe-only, not ported.
- Q3 note (`Geometry.HasAuthoredLabelPlacement`): FIXED. Used at `RoutingFinished.cs:60`, `:209`,
  `RoutingReadability.cs:51`, `ArchitectureValidation.cs:527`; the private copy survives only in `Routing320.cs:771`.
- Q7 note (`movable` disjunct as a target): FIXED, and the test is real. A mutant of `routing-finished.mjs:168` with the
  authored-sides disjunct replaced by `true` changes the SVG of exactly one of the 64 non-auto inputs,
  `v335-return-margin-f2ef0b` (a `V335_svg…` row and a router row). Port: `RoutingFinished.cs:208-210`. Script `mutant.mjs`.

## Q2-Q4: router

No divergence. Q2: `labelRectFor`, candidate order in `routeVia`, the three sorts, shared-endpoint crossing counting, the
cache, and `pathFor` / `connectionEndpointSide` after both installs match. Self-loops take the ordinary path without auto:
every loop branch sits behind `repairAutomaticPorts` (`routing.mjs:298`, `893`, `1052`); the fixture has three self-loop
connections, so "no seed reaches a self-loop" is true only of `freeLoopSide` / `contiguousLoopPorts`. Q3: every branch
reachable with `repairAutomaticPorts` false is present and in upstream's order; the dropped ones have their only call sites
at `routing-readability.mjs:296`, `:911`, `:1028-1031` (lines 440-895, bodies of the four C13 passes, not read beyond call
sites). Q4: `simplifyFinishedRoutes`, `repairFinishedRoutes`, `alternatives`, `consider`, `ports`, `install` and both loops
match line for line; `break crossingPairs` as `return` is right because only the incident pass follows.

## Q5-Q6: boundaries, composition, placement

No divergence. `IsUnifiedIdeograph`: enumerating every code point in Node gives exactly the 17 ranges in `JsText.cs`.
`finishAutomaticLabels` passes the same option set to `PlaceAutomaticLabels`. `simplifyFinishedComposition` matches,
including the second `simplifyFinishedRoutes` call with detached labels and the fixed-canvas `routeBounds` clamp.
`validatesCandidateScene`: both sides treat any thrown diagnostic set as a rejection, discard warnings recorded without a
throw, and rethrow a non-diagnostic exception. Left-out composition functions: none is called on a non-auto path (the only
callers outside guarded passes are `compiler:370`, repair, and `validation:391`, inside the overlap probe). Not re-read:
`TextFit`, `BrandMarks`, `Legend.*`, `DesktopReadability.*` (earlier cards).

## Q7: validation

Every gate matches in code, message, severity, subject, evidence and emission order. The no-probe texts are upstream's with
`discoverFixes: false` (`validation:405`, `:848`). Profile reads follow the stated choice: effective profile for crossing,
corridor, border-run, rhythm, label-route-clearance and canvas-containment (`qualityProfileForGate`); none for endpoint-side
and flow, as upstream passes none; `meta` only for detour (`route-quality.mjs:604`), route-out-of-bounds and label-gap.
`relationIndex` is always an integer upstream, so the port's nullable never omits the key.

## Q8: output and renderer

`renderSvg`, components, boundary frames and labels, connection paths and labels, bounded markers and legend match.
`ValidateWithRepairs` reproduces `legacyDiscovery` / `sceneDiscovery` (limits 40 / 64 / 200) and the record-then-rethrow of
`architecture-repairs.mjs:670-688`. `emphasis: true` markers (`changeMarkerFor`) are not ported; C8 per plan A2.

## Q9: capture

Router: logs every top-level call with arguments and result, every accept answer with a hash of what was asked, and a
final sweep; only the option keys are missing (F3). Replaying nested `call` entries before the callback's answer is sound:
one callback too many hits the sweep marker, one too few leaves an unanswered entry, and both fail. Diagnostics: not the
CLI's call path, in three ways: `discoverFixes: false` against the CLI's default `true`; no `repairReferences` /
`repairOverlaps` and no post-catch repairs (F4); the compile runs inside the capturing recording where the CLI compiles
outside it (harmless: compile-time validation is isolated and nothing else records).

## Q10: assumptions and stated choices

| Item | Test that proves it |
|---|---|
| A1 (no reach into C13 files) | No direct test; the 11 SVG seeds and corpus rows at run time |
| A2 (change marks and drilldowns add no byte when absent) | None dedicated; by reading |
| A3 (probes only after a failed gate) | None; the port has no probe, and the 11 SVG rows pass |
| A4 (left-out options never set) | `Assert.Single(routers)` plus `automaticPlacement == false` only (F3) |
| A5 (callback replay) | `ArchitectureRouterTests`, 53 rows; accept-true paths rest on three rows: `return-margin-f2ef0b`, `route-regressions-ad2bc2`, `automatic-labels-667833` |
| Router functions left out as unreachable | None beyond A1's rows; verified by grep of callers |
| `acceptSimplification` never invoked without auto | Zero such answers in 53 rows; its four call sites (`routing-readability.mjs:567`, `711`, `820`, `896`) are in C13 passes |
| `typeOwned` always empty | None needed (`followsPreferredCorridor` is false without `preferredCandidates`) |
| Composition functions left out | None; by reading |
| Drilldowns ported | No architecture row; only four explainer fixtures carry drilldowns, so the drilldown branches of `componentTextRows` are unproved |
| `RouteCrossings` by reference | `SharedLayerTests` route-crossings row with interned keys; no production caller yet |
| `mustKeepOwner` / `preferRightSpine` as `HashSet<int?>` | `Automatic_label_placement_matches_node` |
| Effective profile in the shared gates | None: no architecture row renders with a quality override |
| `boundary-connection-label-overlap` as error | None (F2) |
| Nested `call` replay | `ArchitectureRouterTests` |

BLOCKING: 0, SHOULD-FIX: 2, ACCEPTED-RISK: 2
