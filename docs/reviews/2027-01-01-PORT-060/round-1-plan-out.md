## Findings

### 1. `ClassErdRouterTests` cannot turn its 6 red rows green by only adding `reservedSides` to `ScalarOptions`
- **Severity:** BLOCKING
- **File and line:** [2027-01-01-port060-erd-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port060-erd-350.md#L65); at HEAD `58f6163`: [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L803), [ClassErdRouterTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ClassErdRouterTests.cs#L19-L86), [class-erd-router.json](file:///C:/Projects/Archify.Net/tests/fixtures/js/class-erd-router.json)
- **Concrete input that goes wrong:**
  1. `tests/fixtures/diagrams/v350-9bdd10.erd.json` (router 5), `v350-9e7d3e.erd.json`, `v350-7730d6.erd.json`, and `erd-duplicate-entity.erd.json` (routers 1–12): `capture-fixtures.mjs:803` writes `options: Object.fromEntries(Object.entries(options).filter(([, v]) => typeof v !== 'function'))` without passing values through `out(...)`, so the JS `Map` in `options.reservedSides` was serialized as `{}` (all entries lost). In `v350-9bdd10.erd.json` router 5, `table` only records `sideFor` for `conn: 6` (the unreserved extra edge); replaying without `ReservedSides` makes `Routing.CreateRouter` ask `sideFor` for `conn: 0`, which is absent from `table` and fails.
  2. `tests/fixtures/diagrams/erd-unplaced-labelled.erd.json` and `erd-unplaced-unlabelled.erd.json`: neither has `reservedSides` in `options`. Because upstream [erd-routing.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-routing.mjs#L183) filters `relationships` to renderable edges when calling `createRouter`, `order_customer` is not in `conns`, yet `planLaneOffsets` still calls `inferredSides(order_customer)`. `capture-fixtures.mjs` therefore serialized `args[0]` and the `table` keys as the raw JSON object `{"id":"order_customer",...}` instead of `{"conn":index}`. `ClassErdRouterTests.cs:71` (`connections[(int)node["conn"]!.D()]`) throws `NullReferenceException`, and line 54 (`Conn`) would emit `{"conn":-1}` instead of the raw object.
- **Fix:**
  1. In `tools/capture-fixtures.mjs:803`, pass `options` values through `out(...)` (so `reservedSides` is captured as `{"map": [[{"conn": i}, {"fromSide": ..., "toSide": ...}], ...]}`), re-capture `tests/fixtures/js/class-erd-router.json` twice and check byte-identity.
  2. In `ClassErdRouterTests.cs`, add `"reservedSides"` to `ScalarOptions`, deserialize `options["reservedSides"]["map"]` into `JsMap<JsonObject, Sides>` and pass `ReservedSides:` to `RouterOptions`, and update `Connection(JsonNode)` and `Conn(JsonObject)` to pass through raw connection `JsonObject`s when `node["conn"]` is absent / `FindIndex < 0`.
- **Status:** VERIFIED

### 2. `Geometry.RelationshipSubject` is `private` in `Shared/Geometry.cs` at HEAD `58f6163`
- **Severity:** SHOULD-FIX
- **File and line:** [2027-01-01-port060-erd-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port060-erd-350.md#L10-L27); at HEAD `58f6163`: [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L460); upstream: [geometry.mjs](file:///C:/projects/archify/archify/renderers/shared/geometry.mjs#L327), [erd-validation.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-validation.mjs#L15)
- **Concrete input that goes wrong:** `tests/fixtures/diagrams/erd-label-over-entity.erd.json` (and any ERD with a label overlapping an entity). Upstream v3.5.0 exported `relationshipSubject` for `erd-validation.mjs:781`; in the port at HEAD `58f6163`, `Geometry.RelationshipSubject` is private (`static`), and `Shared/Geometry.cs` is omitted from the Files table.
- **Fix:** Make `Geometry.RelationshipSubject` `public static` (or `internal static`) in `Shared/Geometry.cs:460` and list `Shared/Geometry.cs` in the plan.
- **Status:** VERIFIED

### 3. HEAD's v3.3.5 shortcuts bypass `Box.Source` in `ValidateErGridPlacement` and `LabelColumnGaps`
- **Severity:** SHOULD-FIX
- **File and line:** [2027-01-01-port060-erd-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port060-erd-350.md#L36-L38); at HEAD `58f6163`: [ErdValidation.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Erd/ErdValidation.cs#L626-L628), [ErdLayout.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Erd/ErdLayout.cs#L403-L428); upstream: [erd-validation.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-validation.mjs#L647), [erd-layout.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-layout.mjs#L259)
- **Concrete input that goes wrong:** Any unplaced ERD (e.g. `tests/fixtures/diagrams/v350-6f75ea.erd.json`). At HEAD `58f6163`, `ErdValidation.cs:628` passes `er` directly to `ErdGrid.ValidateErGridPlacement(er, ...)` (which reads `er["entities"]`, where `row`/`col` are absent), and `ErdLayout.cs:403` (`LabelColumnGaps`) iterates `rawEntities` instead of the placed copies. Simply setting `Box.Source` to the copied entity JSON does not fix `ValidateErGridPlacement(er, ...)` or `LabelColumnGaps()`.
- **Fix:** Keep `rawEntities` (`er["entities"]`) unmutated; construct a separate list of copied entity `JsonObject`s with `row`/`col`/`span`, pass those copies to `Box.Source`, `LabelColumnGaps`, and a `ValidateErGridPlacement` overload (or `{ ...er, entities: placedEntities }` wrapper without mutating `er`), while checking `fan.Hub` identity (`entity === fan?.hub`, [erd-layout.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-layout.mjs#L207)) against `rawEntities[index]` before copying.
- **Status:** VERIFIED

### 4. `new Map` deduplication in `placementCandidates` overwrites earlier values at their original slot
- **Severity:** SHOULD-FIX
- **File and line:** [2027-01-01-port060-erd-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port060-erd-350.md#L45-L62); upstream: [grid-placement.mjs](file:///C:/projects/archify/archify/renderers/erd/grid-placement.mjs#L448-L464) (and [grid-placement.mjs](file:///C:/projects/archify/archify/renderers/erd/grid-placement.mjs#L363))
- **Concrete input that goes wrong:** Any unplaced domainless ERD with `links.length >= count` where the 4th seed (`centreHubs: true`) reaches the same cell arrangement as one of the 3 ordinary seeds, or where two column counts produce identical `cells` (e.g. a 2×2 block inside a 3-column grid). `new Map(candidates.map(item => [JSON.stringify(item.cells), item]))` keeps the first key's position while **overwriting** its value with the later entry (`centreHubs: true` or larger `cols`/higher `value`). That moves `unique[0]` out of `ordinary` into `balanced` and changes `best`, `ordinary.slice(0, 4)`, and the 180° rotated candidate at line 464. Keep-first dedup (`HashSet.Add` / `DistinctBy` / `TryAdd`) diverges from upstream.
- **Fix:** Use `JsMap<string, Candidate>.Set(key, item)` at both `grid-placement.mjs:449` and `:363` and note this in "Points to get right".
- **Status:** VERIFIED

---

## Answers to Questions

1. **Changes outside the files table:** Only one symbol in `shared/` or `architecture/` imported by ERD is missing/inaccessible at HEAD `58f6163`: `Geometry.RelationshipSubject` in [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L460) is `private` (`static`), whereas upstream [geometry.mjs](file:///C:/projects/archify/archify/renderers/shared/geometry.mjs#L327) exported it for `erd-validation.mjs:781`. All other v3.5.0 imports from `shared/` (`measureLabelObstacleFix`, `cleanLabelRouteClearanceProblems` with `showcaseOnly`, `hasAuthoredLabelPlacement`, `routeBudgetMetrics`, `roundedPathSegments`, `prepareCrossingPath`, `visibleCrossings`, `drawnPathRectClearance`, `placeAutomaticLabels`, `fallbackLabelRouteDistance`, `lineSpans`, `reference-repair`, `desktop-readability`, `legend`, `change-marks`, `diagnostics`, `layout-report` v1) and `architecture/` (`createRouter` with `reservedSides`, `closeParallelRuns`, `relationshipsShareEndpoint`, `hasAuthoredRouteGeometry`, `routeLength`) are already in the port at HEAD `58f6163`. Outside `src/`, `tools/capture-fixtures.mjs` and `tests/Archify.Net.Core.Tests/ClassErdRouterTests.cs` also need fixes (Finding 1).

2. **Left out (`ARCHIFY_AUTOMATIC_REFLOW`):** Every part the plan names (`foldLabels`, `transpose`, `stacked`/`stackedRoutes`, `grewHeader`, `degradationRung`, `data-degradation-rung`) is genuinely unreachable without `ARCHIFY_AUTOMATIC_REFLOW=1`. Other ERD lines reachable only with it: [erd-layout.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-layout.mjs#L1-L2) (`stackedRoutes`/`identifierLines` imports), `:303-312` (`const stack = ...`), `:698` (`stack?.contentRight ?? 0`), [erd-routing.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-routing.mjs#L22) (`extra` is always 0) and `:1058-1068` (`if (layoutState.stack)`), and [erd-svg.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-svg.mjs#L1) (`lineSpans` reduces to `prefix + esc(label)` for 1 line). Nothing the plan drops is reachable without it (row 10 correctly keeps `box.y + 10` for IEEE-754 parity on fractional `ly`).

3. **Copied entity JSON with `row`, `col`, `span`:**
   - **`fan.hub` / `fan.partner`:** [erd-layout.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-layout.mjs#L207) compares `entity === fan?.hub` by object identity against `inputEntities` (`rawEntities`) *before* copying; `:254-256` and `:270` compare by `.id`. Keep the `fan.Hub` identity check against `rawEntities[index]`.
   - **Diagnostics paths / change marks / repairs / page editor data:** `entityIndices`, `ChangeMarks`, and `EntityChangeAttrs` key by `id` or read JSON fields, not entity identity. `offerGridRepair`, `sceneProbe`, `rawEntities[index]` checks (`pos`, `width`, `attributes`), and `ElementDetails.WithElementDetails` (`ctx.Diagram`) all read the original unmutated `er`, so no synthetic `row`/`col`/`span` leaks into repairs or page editor data. Only `ValidateErGridPlacement` and `LabelColumnGaps` must read the copied entities (Finding 3).
   - **Printing `row`, `col`, or `span`:** `LayoutReport.EntityBox` prints integer `row` and `col` from `Box.Source` and never prints `span` — matching upstream [layout-report.mjs](file:///C:/projects/archify/archify/renderers/shared/layout-report.mjs#L18-L31), which also receives `{ ...entity, ...cells[index], x, y, cx, cy }`. Keep the centered `col: 0.5` temporary inside `PlaceEntities` (`ResolveEntityPos` only, never written onto `Box.Source`), matching [erd-layout.mjs](file:///C:/projects/archify/archify/renderers/erd/erd-layout.mjs#L271-L274).

4. **Static `Compile` & repair probes:**
   - **Leaking state:** `scene`, `viewBox`, `resolvedLabelPoints`, and `Router` caches are per-`ErdCompiler` instance and do not leak between competing compiles (within a compile, `canvasFor` allocates a fresh `[nextWidth, height]` and only mutates `scene.ViewBox[0]` on the winner at the end of `BuildRelationshipPlan`, keeping `viewBox` and `scene.ViewBox` aliased). The one shared mutable object across compiles is **`ctx.Diagnostics` (`DiagnosticSink`)**: every `ValidateEr(..., probe: true)` in `SelectRelationshipPlan`, `ShortenCrossingApproach`, `SelectDepthOrder`, `SeparateCrossedBranches`, `BuildRelationshipPlan.Fits`, and `AutomaticGridFits` must stay wrapped in `WithRecordingSuppressed`, and every trial `MeasureLegend` must pass `unfit: "hide"`, or losing candidates' `composition/*` diagnostics will leak into the winning compile's failure receipt.
   - **Repair probe when removing positions makes the diagram unplaced:**
     - When `offerGridRepair` removes `row` and `col` from every entity on an otherwise free grid, `sceneProbe` calls `ErdCompiler.Compile(candidateCtx, discoverFixes: false)`; `needsGridPlacement` becomes `true`, so `Compile` runs full automatic placement and `repairSceneFits` + `ArtifactChecker` verify the resulting placed drawing. (Calling `new ErdCompiler` directly would leave entities unplaced and break `offerGridRepair`.)
     - Conversely, when a label-repair probe adds `labelAt`/`labelDy` to an already-unplaced diagram (or when a probe leaves entities partly placed), `needsGridPlacement` becomes `false`: entities get `x = NaN, y = NaN`, `renderableRelationship` returns `false` (avoiding routing through `NaN`), `validateErGridPlacement` fails in `validateEr(..., probe: true)`, and the probe cleanly returns `false`.

5. **Malformed but schema-valid inputs in the 5 new files:**
   - **Repeated ids:** `grid-placement.mjs:90` (`indexedEdges`) overwrites earlier id with last index; `:307` (`compactGridPlacement`) returns `undefined` (`degree.size !== count`); `pairedHubGrids:401` drops the grid via `grid.includes(undefined)` because the first duplicate has no edges; `domain-placement.mjs:97` (`flowDomainTops`) overwrites `tops.set(table.id, y)`; `fan-grid.mjs:94-95` gets `hub === undefined` (max degree $\le \text{count}-2$) and yields nothing; `selectGridPlan` gets `automaticGridFits() === false` for all candidates (`fewest = Infinity`, returns `placements[0]`); `grid-crossings.mjs` can still run on authored grids with repeated ids (e.g. `erd-duplicate-entity`).
   - **Unknown tables:** `indexedEdges:94` produces `undefined` and filters the edge out; `compactGridPlacement:309` returns `undefined`; `fan-grid.mjs:90` returns early; `selectGridPlan` sees `automaticGridFits() === false` (`renderableRelationship` false), keeping `fewest = Infinity` and returning `placements[0]`. `canReplanGridRoutes` itself does not check `boxes.has`, relying on `erd-routing.mjs:1075`'s `renderableRelationship` guard before `grid-crossings.mjs:69` (`boxes.get`) or `branch-lanes.mjs`.
   - **Self-relationship:** filtered by `indexedEdges:94`; rejected early by `compactGridPlacement:309`, `fan-grid.mjs:90`, and `canReplanGridRoutes:108`; `selectGridPlan` keeps `fewest = Infinity` and returns `placements[0]`.
   - **Repeated relationships:** both survive `indexedEdges` (inflating `neighbours[i].length` in `initialOrders` and `degree`/cost in `gridCost`, and allowing `links.length >= count` with fewer distinct pairs); `fan-grid.mjs:90` rejects (`adjacent.get(from).has(to)`); `grid-crossings.mjs:34` counts crossings but omits them from `pairs` (`relationshipsShareEndpoint`); `branch-lanes.mjs:10` flags them as ambiguous only when `styleOf` differs and overlap $\ge 8$.
   - **Entity without attributes:** `entityHeight` floors at 1 row (`56px`, finite); `fan-grid.mjs:42` (`table.attributes?.length ?? 0`) yields `0`; no `undefined`/`NaN`/`Infinity`.
   - **One table:** `placementCandidates` runs `cols = 1, rows = 1` (`gaps = null`) and returns `[[{row:0,col:0}]]`; `foldDomains:77` returns `null` (`1 < 1` false); `fanGrids:87`, `compactGridPlacement:305`, `pairedHubGrids:376`, `canReplanGridRoutes:107` all return early.
   - **170 tables:** `freeGrid:21` fails `170 <= 169`, so `needsGridPlacement` and `offerGridRepair` return `false`/`undefined` and tables stay unplaced (`NaN` coords, skipped by `renderableRelationship`, reported by `validateErGridPlacement`); `canSearchGrid(170, ...)` is `false` so `compactGridPlacement`, `canReplanGridRoutes`, and `fanGrids` (`> 14`) all return early.
   - **Other `undefined`/`NaN`/`Infinity` spots:** `exploreSwaps:281,284` reads `freeAt[-1]` (`undefined > step` is `false`); `foldDomains:73` reads `tables[ordered[i]]?.tag` at `i === ordered.length` (`undefined`); `fan-grid.mjs:67,124,132` puts `undefined` in 2-slot `[left[i], right[i]]` pairs and `:99,155` leaves `fixedWidth` `undefined` (`undefined < rhs` is `false`); `grid-crossings.mjs:48` puts `undefined` in `group` (`Set`) and checks `group.has(undefined)`, and `:28,131` has `inspectGridRoutes` return `null` on collapsed paths and `maxStretch === null` on zero-length/empty sets (`Math.max(1.6, null)` is `1.6`).

6. **JS semantics traps in the 5 new files:**
   - **Sorts in place (and stability / `NaN`):** `grid-placement.mjs:111` (`neighbours[current].sort(byDegree)` mutates in place and determines the DFS order at `:125`); `fan-grid.mjs:56,58,60,62,110` (`groups.sort`, `group.sort`, `group.reverse`), `:124` (`pair.reverse()` in place); `branch-lanes.mjs:34,58` (`items.sort` in place). Every `.sort` across all 5 files (`grid-crossings.mjs:7,81`; `domain-placement.mjs:21,45,65,84`; `grid-placement.mjs:107,111,318,320,365,382,448`; `fan-grid.mjs:13,22,43,56,58,110`; `branch-lanes.mjs:34,35,58,59`) must be stable (`Js.Sort`, which also handles `NaN`).
   - **Arrays mutated while iterated:** `grid-placement.mjs:110-115` (`queue.push` inside `for (const current of queue)`) and `:392-398` (`queue.push` inside `for (const parent of queue)`): C# `foreach` on `List` throws `InvalidOperationException`; use an index loop or `Queue<int>`.
   - **Holes / sparse arrays:** `grid-placement.mjs:266-270` (`cells[index] = ...` out of order), `:275,281,284` (`freeAt` sparse + index `-1`), `:386,394,401` (`Array(count)` holes are falsy and match `.includes(undefined)` — use `GridCell?[]`, never a non-nullable struct); `domain-placement.mjs:67-76` (`folded[first] = ...` out of order, plus `ordered[i]` past the end); `fan-grid.mjs:67,124,130` (`[left[i], right[i]]` keeps `undefined` so `pair.length === 2` stays non-spanning and `pair.reverse()` flips columns).
   - **`JSON.stringify` as a key & `Map` overwrite order:** `grid-placement.mjs:449` (`new Map(candidates.map(item => [JSON.stringify(item.cells), item]))`) keeps the first slot and overwrites the value (`cols`, `value`, `centreHubs`) — see Finding 4; `grid-placement.mjs:363` (`candidates.set(key, ...)`) and `grid-crossings.mjs:78` (`degree.set(edge, ...)`) also rely on preserving first-insertion order on overwrite (`JsMap`).
   - **Truthiness of `0` and `""`:** `grid-placement.mjs:24` and `grid-crossings.mjs:108` (`!side` is true for `""`); `grid-placement.mjs:83,86` (`fewest === 0` falsy), `:135,181` (`gap === 0` falsy), `:205,207,208` (`across`/`down`/`dx === 0` falsy), `:414` (`.filter(Boolean)` drops `""`); `domain-placement.mjs:36,73,85` (`box.tag || index`, `table.tag || table`, `tag && ...` treat `""` as untagged — and `"0"` must not collide with integer index `0`); `fan-grid.mjs:6-11` (`byTag` keys by raw `peer.tag`, where `undefined` and `""` are distinct, while `:29,41,165` treat `""` as falsy) and `:18,155` (`fixedWidth` `0` is falsy; `undefined < rhs` is `false`, whereas `0 < rhs` would be `true`).

7. **The 18 red rows:**
   - **6 `V335_svg` rows** (`v350-6f75ea`, `9bdd10`, `a46fd6`, `7730d6`, `934996`, `9e7d3e`), **`orders.lanes-rendered.html`**, **`orders.lanes.layout.json`** (via `branch-lanes.mjs#nestBranchLanes` + `erd-routing.mjs:1115`), and **`v350-all-erd`** (already green since PORT-051/052): **turn green** with the plan.
   - **3 `Erd_fault_diagnostics_match_upstream_receipt` rows:**
     - `erd-unplaced-labelled` & `erd-unplaced-unlabelled`: `erd-layout.mjs:21-26` (`renderableRelationship` requires finite `x`/`y`) + `erd-validation.mjs:701` (`if (!renderableRelationship(relationship)) continue;`) drop the v3.3.5 `order_customer is too short (0px)` diagnostic. **Turn green.**
     - `erd-label-over-entity`: `erd-validation.mjs:756-784` (`remainingLabelProbes = 4`, `measureLabelObstacleFix` with `repairFits` + `verifyLabel = sceneProbe(false, rect.relationIndex)`, `relationshipSubject`, `overlapDetails`, `movedLabelIndex` in `cleanLabelRouteClearanceProblems` with `showcaseOnly: movedLabelIndex === undefined` and `pinnedLabelsStayClear`) adds structured subjects, verified `supportedFixes`, and drops `"right"`'s unprobed `"above"` hint once the 4 probes are spent. **Turns green** once `Geometry.RelationshipSubject` is exposed (Finding 2).
   - **6 `ClassErdRouterTests` rows:** **do NOT turn green** under the plan as written — see Finding 1.

8. **Unreached functions in the 5 new files (across `tests/fixtures/diagrams` and `tools/v350-seeds`):**
   - Class-only (never reached by ERD, some reached by C12 class seeds once ported): `grid-placement.mjs#compactGridPlacement`, `exploreSwaps`, `centreParents` (generalization body), `selectGridPlan`'s `tryAlternate` (`retry`/`fallback`).
   - Unreached by any ERD fixture/seed: `grid-placement.mjs#offerGridRepair` (verified `optional-grid-placement` path), `withoutEmptyVia` (non-identity stripping branch), `pairedHubGrids` (yield body, lines 385–403 — `v350-9bdd10` returns early at `shared.length < 3`), `placementCandidates` `!search` branch (`> 28` tables / `> 36` links); `domain-placement.mjs#domainOrders` `!search` branch; `fan-grid.mjs` second fan yield (`partner`/`moved`, lines 105–113) and multi-domain `peerRows` (`groups.length > 1`, lines 54–67); `branch-lanes.mjs#swapCorner` (lines 71–86).

   Five small realistic ERDs covering five of these:

   **(a) `grid-placement.mjs#offerGridRepair` (8 tables on an authored grid with 6 crossings so `resolveGridCrossings` skips `pairs.length > 4`, while removing `row`/`col` lets auto-placement draw 0 crossings):**
   ```json
   {
     "schema_version": 1, "diagram_type": "erd",
     "meta": { "title": "Authored crossings", "quality_profile": "showcase" },
     "layout": { "mode": "grid" },
     "entities": [
       { "id": "a0", "label": "a0", "row": 0, "col": 0, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "a1", "label": "a1", "row": 1, "col": 0, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "a2", "label": "a2", "row": 2, "col": 0, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "a3", "label": "a3", "row": 3, "col": 0, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "b0", "label": "b0", "row": 0, "col": 1, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "b1", "label": "b1", "row": 1, "col": 1, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "b2", "label": "b2", "row": 2, "col": 1, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "b3", "label": "b3", "row": 3, "col": 1, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] }
     ],
     "relationships": [
       { "from": "a0", "to": "b3", "fromCardinality": "one", "toCardinality": "many" },
       { "from": "a1", "to": "b2", "fromCardinality": "one", "toCardinality": "many" },
       { "from": "a2", "to": "b1", "fromCardinality": "one", "toCardinality": "many" },
       { "from": "a3", "to": "b0", "fromCardinality": "one", "toCardinality": "many" }
     ]
   }
   ```

   **(b) `grid-placement.mjs#pairedHubGrids` yield body (2 hubs sharing 3 peers + private branches, `count = 7 <= 13`, `links = 9 >= 7`):**
   ```json
   {
     "schema_version": 1, "diagram_type": "erd",
     "meta": { "title": "Workspace hubs", "quality_profile": "showcase" },
     "entities": [
       { "id": "account", "label": "account", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "project", "label": "project", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "member", "label": "member", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "invoice", "label": "invoice", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "audit", "label": "audit", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "billing", "label": "billing", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "webhook", "label": "webhook", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] }
     ],
     "relationships": [
       { "from": "account", "to": "project", "fromCardinality": "one", "toCardinality": "many" },
       { "from": "member", "to": "account", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "member", "to": "project", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "invoice", "to": "account", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "invoice", "to": "project", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "audit", "to": "account", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "audit", "to": "project", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "billing", "to": "account", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "webhook", "to": "project", "fromCardinality": "many", "toCardinality": "one" }
     ]
   }
   ```

   **(c) `grid-placement.mjs#withoutEmptyVia` (stripping `via: []` on an unplaced ERD):**
   ```json
   {
     "schema_version": 1, "diagram_type": "erd",
     "meta": { "title": "Empty via", "quality_profile": "showcase" },
     "entities": [
       { "id": "customer", "label": "customer", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "order", "label": "order", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] }
     ],
     "relationships": [
       { "from": "order", "to": "customer", "label": "placed by", "fromCardinality": "many", "toCardinality": "one", "via": [] }
     ]
   }
   ```

   **(d) `fan-grid.mjs` second yield (`partner` + `moved`) and multi-domain `peerRows` (1 narrow hub with 1 same-domain peer + 6 peers across 3 other domains + 1 cross-domain `extra` link):**
   ```json
   {
     "schema_version": 1, "diagram_type": "erd",
     "meta": { "title": "Order hub", "quality_profile": "showcase" },
     "entities": [
       { "id": "order", "label": "order", "tag": "Checkout", "width": 200, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "note", "label": "note", "tag": "Checkout", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "payment", "label": "payment", "tag": "Payments", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "refund", "label": "refund", "tag": "Payments", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "shipment", "label": "shipment", "tag": "Shipping", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "parcel", "label": "parcel", "tag": "Shipping", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "invoice", "label": "invoice", "tag": "Billing", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "credit", "label": "credit", "tag": "Billing", "attributes": [{ "name": "id", "type": "int", "key": "pk" }] }
     ],
     "relationships": [
       { "from": "note", "to": "order", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "payment", "to": "order", "fromCardinality": "many", "toCardinality": "one", "identifying": false },
       { "from": "refund", "to": "order", "fromCardinality": "many", "toCardinality": "one", "identifying": false },
       { "from": "shipment", "to": "order", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "parcel", "to": "order", "fromCardinality": "many", "toCardinality": "one", "identifying": false },
       { "from": "invoice", "to": "order", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "credit", "to": "order", "fromCardinality": "many", "toCardinality": "one", "identifying": false },
       { "from": "payment", "to": "invoice", "fromCardinality": "many", "toCardinality": "one", "identifying": false }
     ]
   }
   ```

   **(e) `branch-lanes.mjs#swapCorner` (two edges leaving aligned peers on the same row into adjacent faces of one table as an elbow + crossing dogleg):**
   ```json
   {
     "schema_version": 1, "diagram_type": "erd",
     "meta": { "title": "Corner swap", "quality_profile": "showcase" },
     "layout": { "mode": "grid" },
     "entities": [
       { "id": "hub", "label": "hub", "row": 0, "col": 0, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "blocker", "label": "blocker", "row": 0, "col": 1, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "near", "label": "near", "row": 1, "col": 1, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] },
       { "id": "far", "label": "far", "row": 1, "col": 2, "attributes": [{ "name": "id", "type": "int", "key": "pk" }] }
     ],
     "relationships": [
       { "from": "near", "to": "hub", "fromCardinality": "many", "toCardinality": "one" },
       { "from": "far", "to": "hub", "fromCardinality": "many", "toCardinality": "one", "identifying": false },
       { "from": "blocker", "to": "hub", "fromCardinality": "many", "toCardinality": "one" }
     ]
   }
   ```

BLOCKING: 1, SHOULD-FIX: 3, ACCEPTED-RISK: 0
