Final review, an in-session Fable subagent (general-purpose, model fable). It was not anchored on rounds 2 and 3: it got
no earlier outputs and ran in parallel with round 3. Scope: `git diff e4ff95b 4592711`, the whole card. The prompt is
in round-4-implementation-decisions.md.

# PORT-023 final review: `git diff e4ff95b 4592711` (repin-335)

**No blocking or should-fix findings.** Both sides were read in full for the ERD port, the class relationship plan and
the router options. No input was found on which output or rejection differs from v3.3.5. One accepted risk is listed
below. Nothing was run (no build, no tests), so this review does not confirm that the suite is green.

## What was compared

- **ERD, line by line against upstream:** `ErdLayout.cs`, `ErdRouting.cs`, `ErdValidation.cs`, `ErdSvg.cs`,
  `ErdRenderer.cs` against `erd-layout.mjs`, `erd-routing.mjs`, `erd-validation.mjs` (the `discoverFixes: false` paths,
  probe and non-probe), `erd-svg.mjs`, `render-erd.mjs`.
- **Router options:** the `Routing.cs` / `RoutingReadability.cs` diff against every use of the nine options in
  `routing.mjs`, `routing-readability.mjs` and `routing-finished.mjs`.
- **Class:** the `ClassRenderer.cs` diff against `render-class.mjs:453-845`, `:1484-1494`, `:1739-1795`.
- **Tests and capture:** `ClassErdRouterTests.cs`, plus the `c5router` capture and the C5 seed loop in
  `tools/capture-fixtures.mjs`.

## Points checked that hold

**Router**
- All ten `routeMeetsCompositionFloors` call sites are ported (`routing.mjs:508, 521, 529, 554, 571, 625, 672, 746,
  796, 1151` to `Routing.cs:472, 486, 493, 514, 529, 552, 586, 634, 655, 874`).
- `portSpacing` became an instance method, so `RoutingFinished.cs` and the readability sweep pick up
  `minimumPortSpacing` as upstream's closure does.
- The second grid loop accepts without `clearsRelationships`, as upstream's `accepted` does (`routing.mjs:797`).
- The seven `typeOwned` tests in ported passes all go through `Untouchable`. The other six sit in passes guarded by
  `repairAutomaticPorts` (C13).
- `SameJson` matches `JSON.stringify` equality for point lists (a non-finite number prints as null, -0 as 0).
- `pathFor` takes one parameter (`routing.mjs:1327`), so `routable.map(plan.pathFor)` passing an index is harmless.

**ERD routing**
- The plan copy in `shortenCrossingApproach` shares `ResolvedLabelPoints`, `TrunkRunsFor` and `ErLabelPoint` with its
  source plan, as the `{ ...plan }` spread does; the layout report reads that shared map.
- Identity tests are by reference or by index: a label against its own label in `RelationshipGeometryConflicts`,
  `rect !== labels[index]`, bus group identity, slot relationship.
- Sorts that can tie go through the stable `Js.Sort`: port candidates by distance in `ShortenCrossingApproach`, trunk
  group order, lane order. The lane key compares ordinally.
- `maxStretch` is `null` upstream when nothing is measured (`geometry.mjs:1026`), so `StretchGreater`'s `?? 0` is the
  right coercion.

**ERD validation and SVG**
- Passing the effective profile to the gates and the legend is correct: upstream applies `env || profile` inside
  `qualityProfileForGate` (`geometry.mjs:1318`) and `legend.mjs:210`.
- `ValidateErGridPlacement(er, …)` on the raw entities instead of the measured ones is equivalent. The function reads
  only `id`, `pos`, `row`, `col` and the finiteness of the resolved position, and width never changes those.
- Evidence key order and the `unverified` message branches match for the header, attribute and marker-capacity
  diagnostics.
- An unset `CanRemoveViewBox` equals upstream's immediate `false` at `discoverFixes: false`.

**Class**
- `AcceptsClassRoute`, `ImproveClassCorridors`, `PlaceRelationshipLabels` and `EndpointMarkerBoxes` match statement
  for statement.
- `IsGeneralization(...) && currentSides.FromSide is "top" or "bottom"` parses as intended (`or` is a pattern
  combinator).

## Finding

**ACCEPTED-RISK 1: a NaN centre in the depth-order ranks** (ASSUMPTION: traced by hand, not run)
- **Where:** `src/Archify.Net.Core/Erd/ErdRouting.cs:101-104` (`DepthOrderedPorts`,
  `Js.Sort(coordinates, (a, b) => a - b)`) against `erd-routing.mjs:38`. The known ceiling is stated at
  `src/Archify.Net.Core/Js/Js.cs:174-179`.
- **Input:** an auto-grid ERD where one entity has neither `row`/`col` nor `pos` (a NaN centre, as in
  `erd-unplaced-labelled`), at least five other distinct centre values on that axis, and a crossing at aligned ports,
  so that `selectDepthOrder` runs.
- **Effect:** V8's binary insertion and .NET's `OrderBy` can place values differently around the NaN. For the prefix
  `[7, 10, 12, NaN, 14]` and the pivot `5`, V8 gives `[5, 7, 10, 12, NaN, 14]`; a linear stable insertion gives
  `[7, 10, 12, NaN, 5, 14]`. The ranks then differ, and so may the port order.
- **Why accepted:** the grid placement check rejects the document either way; only the route problems reported with it
  could differ.
- **Fix if it ever shows:** port V8's TimSort into `Js.Sort`, as its comment already says.

## Assumptions the change depends on

| Assumption | Proof |
|---|---|
| The left-out repair code never affects a successful render (plan A1) | The C5 `v335-svg` rows and the corpus render goldens, captured through the upstream CLI at `discoverFixes: true` and compared byte for byte |
| `sideFor`, `portOrderFor` and `preferredCandidates` are pure at call time, and `preferredCandidates` is first called at the first `pathFor` (plan A3) | `ClassErdRouterTests.Router_replays_upstream_calls`: a lookup miss fails the row, and the capture throws on "answered twice differently". The ERD goldens would also fail on the `null!` lane and trunk maps |
| `RenderOptions.Quality` equals `ARCHIFY_QUALITY_PROFILE` for the gates and the legend | `Erd_quality_option_reaches_the_gates_like_the_env_var`, in the showcase-over-unset direction only; a standard option over a showcase `meta` has no test |
| `PlaceAutomaticLabels` returns the same instance for an unmoved label (`ReferenceEquals` in `ErdRouting.cs:729`) | The ERD render and layout-report goldens (presence of `labelAt`) |
| `Js.Sort` (a stable `OrderBy`) equals V8 for every consistent comparator | None direct; goldens only. NaN keys are the ceiling above |
| The class `finiteTypeGeometry` always holds at validation (`ClassRenderer.cs:1163`) | None found |
| The schema guarantees that `references` has a column (`ErdValidation.cs:362`) and that `labelSegment` is an integer | None specific to this card |
| Rejection parity covers code, message and evidence, not `supportedFixes` | By design: the C5 seed loop strips `supportedFixes` from the diagnostic goldens (`tools/capture-fixtures.mjs`, C5 seed loop), so the fix text at `discoverFixes: false` is unproven until C14 |
| The router replay proves the router, not the ERD code that feeds it | `setPort` replays upstream's merged values, so the merge at `ErdRouting.cs:317-321` and the trunk, lane and outer-rail candidates are covered only by the end-to-end goldens |

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 1
