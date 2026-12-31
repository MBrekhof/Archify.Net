### Findings

None. All changed files match upstream v3.5.0 for authored-position architecture diagrams and the shared router; Plan Round 1's findings are fixed, and no new divergence, C# defect, or vacuous test was found.

---

### Answers to Questions

1. **Plan round 1 findings:**
   - **Finding 1 (`BLOCKING`, `ArchitectureOutlineRuns` skipping `PrepareCrossingPath`):** **FIXED.** [ArchitectureComposition.cs:244-255](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L244-L255) passes `paths.Get(route.RelationIndex)!.Segments` (`CrossingSegment`) into [RoutingGeometry.cs:156-184](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RoutingGeometry.cs#L156-L184), and [ArchitectureValidation.cs:76-78,107](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureValidation.cs#L76-L78) computes `RoundedRoutePaths` once and shares it between both advisories. Pinned by seed `straight-waypoints` ([C7.json](file:///C:/Projects/Archify.Net/tools/v350-seeds/C7.json), [straight-waypoints.architecture.json](file:///C:/Projects/Archify.Net/tests/goldens/v350-diagnostics/straight-waypoints.architecture.json)).
   - **Finding 2 (`SHOULD-FIX`, plan claim on grid attempt order / metrics):** **FIXED.** [2026-12-31-port056-architecture-router-350.md:40-41](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port056-architecture-router-350.md#L40-L41) now states that the port has no metrics counters and grid attempt order shows only in the result. (Note: `gridObstacleLimit` is `80` in both [Routing.cs:294](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L294) and [routing.mjs:312](file:///C:/projects/archify/archify/renderers/architecture/routing.mjs#L312), not `24` as noted in [README.md:36](file:///C:/Projects/Archify.Net/tools/v350-seeds/README.md#L36) and `round-1-plan-decisions.md`.)
   - **Finding 3 (`SHOULD-FIX`, `frameKind: null` vs omitted):** **FIXED.** [ArchitectureValidation.cs:95](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureValidation.cs#L95) uses `CopyKey(json, "frameKind", run.Outline.Frame.Source, "kind")`.

2. **The 31 conditions — every one is right by reading against upstream:**
   - **1. Router:**
     - Corridors (count test, 2nd margin `360`, connected subset, equal-corridor test): [Routing.cs:316-336](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L316-L336) matches [routing.mjs:331-349](file:///C:/projects/archify/archify/renderers/architecture/routing.mjs#L331-L349) (`GridObstacle` uses reference equality, so `SequenceEqual` matches upstream's identity loop). Reachable by an authored-position doc with **> 80** components (`gridObstacleLimit = 80`) where a blocked route enters grid search (few connected endpoints hits `connected`; >= 80 connected endpoints + an obstacle 181–360px from the route hits margin `360`; equal-corridor only affects output if `gridSearchCount` hits `64`).
     - Side test before parallel-channel search (`FindChannel`): [Routing.cs:764-765](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L764-L765) matches [routing.mjs:766-767](file:///C:/projects/archify/archify/renderers/architecture/routing.mjs#L766-L767). Pure fast-path guard (switching it off cannot change output because `RouteHonorsEndpointSides` rejects the same candidates).
     - First fallback of a crowded pair: [Routing.cs:1221](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L1221) matches [routing.mjs:1244](file:///C:/projects/archify/archify/renderers/architecture/routing.mjs#L1244). Unreachable without `layout.mode: "auto"` (`repairAutomaticPorts = false`).
     - Room and gap tests of a facing pair (`ImproveReciprocalPairs`): [RoutingReadability.cs:147,168](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RoutingReadability.cs#L147) match [routing-readability.mjs:91-93,132](file:///C:/projects/archify/archify/renderers/architecture/routing-readability.mjs#L91-L93). Pure early-prune guards (`PortHasCornerClearance` and `EndpointSlotsClear` enforce the same bounds).
     - Crowded flag and two corner tests of a straightened Z (`StraightenFacingRoutes`): [RoutingReadability.cs:449,455-456](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RoutingReadability.cs#L449) match [routing-readability.mjs:439,446-447](file:///C:/projects/archify/archify/renderers/architecture/routing-readability.mjs#L439). Corner tests are redundant whenever `high >= low` (all lanes are clamped to `[low, high]`); `Crowded = false` is also observationally invariant during `StraightenFacingRoutes` because `AutomaticEndpoint` marks `Crowded` only when `[low, high]` has no slot clear of `OccupiedPortLanes`, which is a subset of what `EndpointSlotsClear` rejects.
   - **2. Finished routes:**
     - Second pass skips straight routes: [RoutingFinished.cs:73](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RoutingFinished.cs#L73) matches [routing-finished.mjs:59](file:///C:/projects/archify/archify/renderers/architecture/routing-finished.mjs#L59). Reachable when a straight route on a boundary border is blocked in pass 0 by a bent route that simplifies in pass 0, freeing the border lane for pass 1.
     - Early return of a joint/grazing repair: [RoutingFinished.cs:279,524](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RoutingFinished.cs#L279) match [routing-finished.mjs:288,519](file:///C:/projects/archify/archify/renderers/architecture/routing-finished.mjs#L288). `grazing` (`checkBypasses`) and `tryIncidentRepairs` are always `false` without `auto`.
     - Second pass only after a repair: [ArchitecturePlacement.cs:167](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitecturePlacement.cs#L167) matches [architecture-placement.mjs:803](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L803). Reachable (differing when switched to always-true) by a 3-route simplification cascade exceeding the first call's 2-pass cap or a detached-label reattachment freeing a bent route.
   - **3. Boundaries:** Title gap limited by space ([ArchitectureBoundaries.cs:109-110](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureBoundaries.cs#L109-L110) vs [architecture-boundaries.mjs:72-73](file:///C:/projects/archify/archify/renderers/architecture/architecture-boundaries.mjs#L72-L73)): exact match. Unreachable without `whollyInferred` or `adaptiveGrid` because `TitleGap` is otherwise `4 == BoundaryLabelClearance`.
   - **4. Card rows:** [ArchitectureComposition.cs:348,353](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L348) match [architecture-composition.mjs:411,417](file:///C:/projects/archify/archify/renderers/architecture/architecture-composition.mjs#L411). The first two (`PreferredWidth <= Limit`, `PreferredWidth > 2 * Limit`) are pure fast-path prunes (`Balance` returns 1 line or >= 3 / overflowing lines anyway). The third (`advance > row.Limit`) IS reachable by an ordinary standard document (JSON below).
   - **5. Labels:** `StrokeCoversForBand` ([ArchitectureComposition.cs:559-565](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L559-L565)) and `blockedShafts` with/without stroke ([ArchitectureComposition.cs:567-575](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L567-L575)) match [architecture-composition.mjs:640-646,666-669](file:///C:/projects/archify/archify/renderers/architecture/architecture-composition.mjs#L640-L646); all three are pure fast-path prunes (`HalfWidth > 0` for all schema-valid edges). Middle baseline of a stacked caption ([ArchitectureCompiler.cs:195](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L195) vs [architecture-compiler.mjs:495-497](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L495-L497)): exact match; `AutomaticLabels` now preserves `Ascent = ly - y`, so `y + height/2 + 3 == ly` already holds for `EdgeCaptionBox` (the assignment only matters for `station` boxes from `layered-routing.mjs` or 1-ULP rounding).
   - **6. Placement:** `TooManyBlockedRoutes` ([ArchitecturePlacement.cs:25-30,48](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitecturePlacement.cs#L25-L30)) and `blockedLabels` ([ArchitecturePlacement.cs:59,65,132](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitecturePlacement.cs#L59)) match [architecture-placement.mjs:698-715,725-728,777](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L698-L715); both are pure early-reject optimizations because `ValidatesCandidateScene` rejects the same trials.
   - **7. Advisories:** [ArchitectureComposition.cs:252-254](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L252-L254) matches [architecture-composition.mjs:142-144](file:///C:/projects/archify/archify/renderers/architecture/architecture-composition.mjs#L142-L144). Departure/arrival beside the own card are subsumed by the inside-edge check on line 254 (any port on a rectangle's boundary is collinear with `sep == 0` or on the inside half-plane of any parallel edge of that card). The **inside-of-a-card-edge** check IS reachable by an ordinary showcase document (JSON below).
   - **8. Validation:** Minimum width with a large inset ([ArchitectureValidation.cs:264](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureValidation.cs#L264) vs [architecture-validation.mjs:247-248](file:///C:/projects/archify/archify/renderers/architecture/architecture-validation.mjs#L247-L248)): exact match, reachable by an ordinary showcase document (JSON below). Straddling title ([ArchitectureValidation.cs:604-610](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureValidation.cs#L604-L610) vs [architecture-validation.mjs:442-447](file:///C:/projects/archify/archify/renderers/architecture/architecture-validation.mjs#L442-L447)): exact match, unreachable until `adaptiveGrid` (PORT-057).

   **Concrete ordinary JSON documents that reach and observe conditions above:**

   - **7.3 (inside of a card edge — switching off adds a spurious 23px `bottom` run on `c`):**
     ```json
     {
       "schema_version": 1,
       "diagram_type": "architecture",
       "meta": { "title": "Thin card outline", "output": "thin-card.html", "quality_profile": "showcase" },
       "components": [
         { "id": "a", "type": "backend", "label": "A", "pos": [40, 67], "size": [120, 60] },
         { "id": "b", "type": "backend", "label": "B", "pos": [360, 67], "size": [120, 60] },
         { "id": "c", "type": "backend", "label": "C", "pos": [200, 100], "size": [120, 20] }
       ],
       "connections": [{ "from": "a", "to": "b" }]
     }
     ```
   - **8.1 (minimum width with large inset — `c.Width - labelAvailableW = 48 > 44`, changing `minimumExplicitWidth` from `108` to `112`):**
     ```json
     {
       "schema_version": 1,
       "diagram_type": "architecture",
       "meta": { "title": "Large inset", "output": "large-inset.html", "quality_profile": "showcase" },
       "components": [
         { "id": "a", "type": "backend", "label": "MMMMMMMM", "href": "https://example.com", "pos": [40, 40], "size": [100, 48] }
       ]
     }
     ```
   - **4.3 (wrapped row whose halves do not fit — `limit = 10`, `advance = 10.5 > 10`):**
     ```json
     {
       "schema_version": 1,
       "diagram_type": "architecture",
       "meta": { "title": "Narrow wrap", "output": "narrow-wrap.html" },
       "components": [
         { "id": "a", "type": "backend", "label": "X", "sublabel": "AB", "pos": [40, 40], "size": [16, 60] }
       ]
     }
     ```

3. **`SimplifyFinishedComposition` state after success and rejection:** Yes — matches upstream in all four cases.
   - Early return (`TooManyBlockedRoutes`): returns `current` (after any `blockedStraightLabels` fix) untouched; `selectedSides` and `detached` are untouched.
   - `blockedLabels`: rejects before mutating `current`, `beforeProblems`, `blockedLabels`, `selectedSides`, or `pathCache`; clears `blockedLabels` only after `ValidatesCandidateScene` passes.
   - Repeated first pass & detached-label pass: `CachePath` (updating `pathCache` and `selectedSides`) and `entry.Points` update only when `accept` returns `true`; `detached` is built from post-first-pass `current` and never mutated by reattachment trials.
   - Second pass (`repaired == true && (!auto || tryIncidentRepairs)`): uses `current.ViewBox`, `detachedLabels: null`, `shouldConsider: (_, points) => points.Count >= 4`, `repeat: true`, leaving `scene` and `selectedSides` identical on both success and rejection.

4. **`SlideTitleOffRoutes` and `LayoutBoundaryTitles` for authored positions:** No — none changes a boundary that upstream leaves alone. With `whollyInferred == false` and `adaptiveGrid == false`, `roomyRail` is `false`, so an already-clear top-rail title returns immediately (`!roomyRail && Fits(anchors[0])`), bottom-rail tries `[left, centre, right]` then ascending `Slots(8)`, `FixedMarkers` retry runs only on `showcase` frames whose title covers a rendered marker (mutating the shared `BoundaryTitle` object in `measuredFrames`/`placedTitles` identically to upstream), and the `fitCanvas && title.Y < 4` move-below/grow-height path uses the exact same `Js.Sort` order and `4px` inset.

5. **ERD and Class impact:** No. `AutomaticLabels.cs` is untouched in this diff; all new `RouterOptions` default to upstream v3.5.0 defaults (`CornerRadius = 8`, `CornerClamp = 0.5`, `CornerApproach = 0`, `AlignFacingCorridors = false`, `SpaciousLabels = false`, `ReservedSides = null`, `AcceptsBypass = null`); `SimplifyFinishedRoutes` defaults `repeat = false`; neither ERD nor Class calls `RepairFinishedRoutes`; `Geometry.LabelRectJson` gates `parts`/`leading` to `diagramType == "architecture"`. Only the unconditional upstream router changes (`GridCorridors`/`GridSearches`, multi-pass `StraightenFacingRoutes`, `ReadabilityCost` bound, bounds pre-checks) reach ERD and Class, matching upstream.

6. **Diagnostic and key order:** No divergence in any new or changed code.
   - `architecture/outline-run` (all routes first, runs sorted by `distancePx` asc then `overlapLengthPx` desc) precedes `architecture/label-drift` (routes in order).
   - `subject` keys: `diagramType`, `collection`, `index`, (`id`), `from`, `to`, `path` — identical.
   - `evidence` keys: `outline-run` (`runs` with `componentId` or `frameLabel`/`frameKind`/`frameIndex`, then `side`, `segmentIndex`, `distancePx`, `overlapLengthPx`; then `thresholdPx`, `minimumOverlapPx`), `label-drift` (`label`, `distancePx`, `thresholdPx`), `duplicate-boundary-id` (emitted per boundary before `unknown-boundary-member`; `subject`: `diagramType`, `boundary`, `path`; `evidence`: `id`, `firstPath`, `duplicatePath`), `component-label-overflow` (`text`, `minimumFontPx`/`requiredWidthPx` or `estimatedWidthPx`, `availableWidthPx`), and `composition/label-route-clearance` (`evidence.labelRect` appends `parts` then optional `leading` after `ly`) — all match upstream key order. (CLI disclosure order of `i18n/*` vs route advisories in `validate`/`deliver` is PORT-065.)

7. **Schema-valid edge values:** **Text in Chinese or Japanese** when it triggers Han word-break wrapping (a wrapped card sublabel/tag via `ComponentTextRows` -> `WrappedLines.BalancedLines`, or a wrapped connection label > 48 text units via `EdgeCaptionBox` -> `StationLines`) can differ from Node because `WrappedLines.Balance` queries `Js.WordBreaks` (documented deviation in [deviations.md:15](file:///C:/Projects/Archify.Net/docs/deviations.md#L15): Windows OS `icu.dll` 72.1 vs Node's ICU 77.1 for compounds added between 72.1 and 77.1, and per-grapheme fallback off Windows). All other eight values (`size: [1, 1]`, `""`, `"   "`, unconnected component, 1-member boundary, two equal connections, labelled self-loop, `tone` with `type`) match Node.

8. **State kept between scenes or renders:** No. `crossingPaths`, `polylineBounds`, `reciprocalCache`, and `inferredByConnection` are instance fields on `Router` (fresh per scene — even narrower than upstream's module-level `WeakMap`s); `fixedConnectionMarkerScales` is an instance field on `ArchitectureCompiler` (fresh per render); there is no mutable static state in `Architecture/`; and every candidate validation/repair probe isolates `ctx.Diagnostics` via `WithIsolatedRecording` and uses fresh routers/compilers.

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 0
