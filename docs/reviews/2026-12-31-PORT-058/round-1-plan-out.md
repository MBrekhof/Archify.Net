## Findings

### 1. Missing `automaticGeometry` and `ArchitectureOutput.cs` `fitCards` (`data-reader-fit-cards=""`)
- **Severity:** BLOCKING
- **File and line:** [2026-12-31-port058-architecture-auto-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L12-L30) (table omits `architecture-output.mjs`; "Not in this card" puts `layered-placement.mjs` in PORT-059); upstream [architecture-output.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-output.mjs#L4), [architecture-output.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-output.mjs#L427-L431), [architecture-placement.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L21), [architecture-placement.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L456), [layered-placement.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-placement.mjs#L147-L156); port at HEAD [ArchitectureOutput.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs).
- **Concrete input:**
  1. Any short unframed `layout.mode: auto` diagram with `quality_profile: showcase`, bottom `cards: [...]`, no `boundaries`/`viewBox`/`pos`/`size`, automatic routes, and `<= 4` components (e.g. `web -> api -> db`, viewBox ~ `600 x 190 <= 1312 x 410`). `chooseArchitecture` returns `undefined` (needs `>= 5` components), and PORT-058's Node loader hook only disables chooser/text-channels/frame-channels. Upstream `renderSvg()` emits ` data-reader-fit-cards=""` on `<svg>`; `ArchitectureOutput.cs` at HEAD omits it, so the SVG differs byte-for-byte.
  2. An unframed `showcase` `auto` diagram with a terminal branch that vacates the top row during `terminalBranchCandidates` ([architecture-placement.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L456)) where either `chooseArchitecture` returns `undefined` (`<= 4` components, or a card has `size` / an edge has `width`) or the Node comparison hook disables the chooser. `origin` checks `automaticGeometry(arch)`, which is stricter than `inferredStructure` (rejecting card `size`/`row`/`col`, edge `width`, and extra keys on `layout`).
- **Fix:** Port the 10-line pure predicate `automaticGeometry(arch, allowOffsets = false)` from [layered-placement.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-placement.mjs#L147-L156) in PORT-058, call it from `chooseAutomaticPlacement` (`architecture-placement.mjs:456`), and add `architecture-output.mjs` / `ArchitectureOutput.cs` (`fitCards` -> `data-reader-fit-cards=""`) to the plan table.
- **VERIFIED**

### 2. Goal overstates the PORT-058 / PORT-059 split when `chooseArchitecture` finds no winner
- **Severity:** SHOULD-FIX
- **File and line:** [2026-12-31-port058-architecture-auto-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L3-L4) vs [lines 28–29](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L28-L29) and [lines 48–49](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L48-L49); upstream [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L404-L419), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L473-L477), [render-architecture.mjs](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L143-L163), [render-architecture.mjs](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L245-L250).
- **Concrete input:**
  1. An unframed `showcase` `auto` diagram with 3–4 components (or 5+ components with `width: 2` on one connection) and a long `sublabel` (`minimumNodeTextWidth(card.sublabel, 6) > card.width - 8`) or wide viewBox (`readingFonts` overflows card height): `chooseArchitecture` finds no winner, yet `compileArchitecture(arch)` satisfies `canFold && !oversized && needsTextChannels(finished.next)` and calls `measuredChannels()` (`textChannels`).
  2. A 4-component `showcase` `auto` diagram with `engineering_profile: "deployment-ownership"` and 2 boundaries: `chooseArchitecture` returns `undefined`, yet `renderPrepared` still runs `tryFrameChannel`.
- **Fix:** Align the Goal statement with the Proof section ("when neither the showcase chooser nor the text/frame channels of PORT-059 apply"), keeping `textChannels` and `tryFrameChannel` in PORT-059 (all 19 C9 red rows are `standard`/profile-less).
- **VERIFIED**

### 3. "Points to get right" overgeneralizes planning order onto `tryHubTrunks` and omits `finishedLabels()` retaining `planned`
- **Severity:** SHOULD-FIX
- **File and line:** [2026-12-31-port058-architecture-auto-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L33-L34) and [row 11](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L24); upstream [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L384), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L482-L490), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L721-L723); port at HEAD [ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L486).
- **Concrete input:**
  1. An inferred `auto` diagram with 3 hubs sharing 3 targets where `connections` declaration order differs from `connectionPlan`'s `planningOrder` (or 2 hubs with tied `sy`/`cy` ports): `tryHubTrunks` passes declaration-order `connections` — not `planningOrder` — to `hubTrunks`, changing which pair `sharedHubs` picks and tie-breaking in `assignPorts`/`assignLanes`.
  2. An inferred `auto` diagram entering label-overlap repair discovery (`ArchitectureRepairs` -> `FinishedLabels()`): `architecture-compiler.mjs:721-723` calls `finishAutomaticLabels(planned, ...)` in **planning order** and then sorts `.labels` via `inDeclarationOrder`. `ArchitectureCompiler.cs:486` at HEAD passes `composition`, which once sorted to declaration order would reserve label slots in declaration order instead.
- **Fix:** State in "Points to get right" that `tryHubTrunks` (plus `tryGridRoutes`, `frameComponentOrder`, `connectionPlan`, `createRouteRefinements`) reads declaration-order `connections`, and that the compiler keeps `planned` alongside `composition` so `FinishedLabels()` runs `FinishAutomaticLabels(planned, ...)` before `InDeclarationOrder`.
- **VERIFIED**

---

## Direct answers

### 1. Split with PORT-059
- **Auto diagram without `showcase`:** No. Every deferred behavior is gated on `qualityProfile === 'showcase'` (or `prepared` / `placementStrategy`, which only `chooseArchitecture` sets).
- **Showcase auto diagram where `chooseArchitecture` finds no winner:** Reaches four behaviors:
  1. [architecture-output.mjs:427-430](file:///C:/projects/archify/archify/renderers/architecture/architecture-output.mjs#L427-L430) (`fitCards` -> `data-reader-fit-cards=""`, calling `layered-placement.mjs:147-156` `automaticGeometry`): `arch.cards?.length && viewBox[0] <= 1312 && viewBox[1] <= 410 && !boundaries.length && qualityProfile === 'showcase' && automaticGeometry(arch)`.
  2. [architecture-placement.mjs:456](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L456) (`automaticGeometry(arch)` from `layered-placement.mjs:147-156`): inside `chooseAutomaticPlacement` (`terminalBranchCandidates`) when `qualityProfile === 'showcase' && !state.rawBoundaries.length && automaticGeometry(arch)`.
  3. [architecture-compiler.mjs:404-419,473-477](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L404-L477) (`canFold && !oversized && needsTextChannels(finished.next)` -> `measuredChannels()` -> `architecture-channels.mjs` + `layered-text.mjs` + `architecture-composition.mjs:395` + `architecture-output.mjs:365,431,439`): when `!prepared && !placementStrategy && inferredStructure && qualityProfile === 'showcase' && !arch.boundaries?.length && !arch.components.some(c => c.size) && 1 <= connections.length <= 64 && connections.every(c => canRoute(c) && c.from !== c.to)`.
  4. [render-architecture.mjs:143-163,245,250](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L143-L163) (`tryFrameChannel` -> `architecture-compiler.mjs:593-668` -> `frame-lane-placement.mjs:17-120`): when `qualityProfile === 'showcase' && engineering_profile === 'deployment-ownership' && boundaries.length >= 2 && components.length <= 40 && connections.length <= 64 && automaticGeometry(arch)`.

### 2. Changed lines of the 39 upstream files in neither HEAD nor the plan's table (ignoring the 7 PORT-059/PORT-056 files)
- [architecture-output.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-output.mjs): `:4,427-430` (`automaticGeometry` import + `fitCards` `data-reader-fit-cards=""`, **missing from PORT-058**); `:365,431,439` (`wrappedCards`/`channelRows`, `data-degradation-rung="1"`, `composition.channelFont`, PORT-059); `:94-220` (`buildLayoutReportV2` + v2 dispatch, PORT-065).
- [render-architecture.mjs](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs): `:16-163,224-275` (`exceedsReadingHeight`, `checkArchitecture`, `mainPathCost`, `architectureCost`, `needsLandscape`, `chooseArchitecture`, `tryFrameChannel`, `data-layout-choice`, PORT-059); `:165-190,232-248` (`--layout-format` / `reportOptions`, PORT-065); `:200-205` (`renderPreparedArchitecture`, PORT-067).
- [architecture-boundaries.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-boundaries.mjs#L287-L293): standalone exported `frameBounds(...)` (HEAD has the logic as instance method `BoundsFor`; only `layered-placement.mjs` calls the standalone export, PORT-059).
- [architecture-reading.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-reading.mjs#L10): `readingArea` is private at HEAD (`AreaWidth`/`AreaHeight`), needed publicly by `layered-placement.mjs` and `render-architecture.mjs` (PORT-059).
- `labels.mjs`: deleted upstream (already absent at HEAD).
- All other files outside rows 1–11 (`architecture-repairs`, `architecture-validation`, `grid`, `grid-metrics`, `layered-routing`, `route-exchange`, `routing`, `routing-finished`, `routing-geometry`, `routing-readability`) are at v3.5.0 in HEAD. (Inside the table's files, the PORT-059 slices are `architecture-composition.mjs:395,572` `channelRows`/`labelBox`, `frame-lane-placement.mjs:17-120`, and `architecture-compiler.mjs` `prepared`/`placementStrategy`/`placementMemo`/`measuredChannels`/`frameChannelCandidates`/`compileFrameChannel`/`legendRows`.)

### 3. Planning order vs declaration order
- **Planning order (`planningOrder` / `plan` / `placementInput.connections`):**
  - `placementInput.connections = planningOrder` ([architecture-compiler.mjs:125](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L125)) -> read by `automaticComponentPositions` at compiler `:127`, `orderedFramePlacement` (`architecture-placement.mjs:144`), `fixedCanvasComposition` (`:588`), `balanceFanOutPlacement` (`:1356`), and box-separation repair probes (`architecture-validation.mjs:386-387`). (`placementInput.components` also holds `frameComponentOrder`-reordered components, read by those same calls plus `stackFrames` at `architecture-placement.mjs:212`.)
  - `directedColumns(inferredBoxes, planningOrder)` ([compiler:236](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L236)).
  - `makeRouter`: `createArchitectureRouter(boxes, planningOrder, ...)` ([compiler:243](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L243)).
  - `placeCrossedLeaf`, `placeCrossedSinks`, `facingFramePlacements` ([compiler:282,283,295](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L282-L295)).
  - `createPlacementPasses({ ..., connections: planningOrder })` ([compiler:341](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L341)): every pass in `architecture-placement.mjs` (`orderedFramePlacement`, `fitFrameBands` -> `alignFrameRows`/`frameBandPlacements`/`stackFrames`, `chooseAutomaticPlacement` -> `sharedHubPlacement`/`frameAttachmentLanes`/`frameReturnPlacements`/`frameSpinePlacement`/`compactTerminalPlacement`/`strongestLayerOrder`/`crossingPlacementCandidates`/`frameAttachmentCandidates`, `improveFrameLanes` -> `frameLanePlacements`, etc.).
  - `resolveConnectionComposition` ([architecture-composition.mjs:564](file:///C:/projects/archify/archify/renderers/architecture/architecture-composition.mjs#L564)): iterates `plan` (`{ relation, relationIndex }`), so `scene.routes`, `scene.labels`, `scene.arrowheads` stay in planning order (with declared `relationIndex`) through all passes, candidate validations, `finishFrameTitles(planned)`, and `finishedLabels()` ([compiler:721-723](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L721-L723), which runs `finishAutomaticLabels(planned, ...)` then `inDeclarationOrder`).
- **Declaration order (`connections` / `arch.connections` / `composition` after `:482`):**
  - `automaticRoutes`, `componentSteps`, `changeReview`, `changeMarkedDiagram`, `largeScene`.
  - `frameComponentOrder(placementInput, connections)` ([compiler:121](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L121)) and `connectionPlan(placementInput ?? arch, connections, inferredStructure)` ([compiler:123](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L123)) — note `connectionPlan` reads `placementInput.components` (already reordered by `frameComponentOrder`) together with declaration-order `connections`.
  - `tryGridRoutes` ([compiler:371](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L371)), **`tryHubTrunks`** ([compiler:384](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L384)), `measuredChannels` (`:404`), `createRouteRefinements` (`:442`, though its `connections`-reading passes only run when `inferredStructure` is false or check `from === to`), `legendFits` (`architecture-composition.mjs:771`).
  - `createArchitectureValidator` (`:354`, note final `validateArchitecture` uses declaration-order `composition`, while candidate `validatesCandidateScene` gets planning-order `scene.routes`/`scene.labels` with declared `relationIndex`), `labelRepairDiagnostics`, `endpointRoute`, `referenceLabelGeometry.halfStroke`, `createArchitectureOutput` (`:673`, SVG paths/labels/legend and layout reports).
- **Port at HEAD:** `ArchitectureCompiler` is a single `partial class` with one `readonly List<JsonObject> connections` field (declaration order) read by every partial file ([ArchitectureCompiler.cs:43](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L43), [ArchitectureComposition.cs:496](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L496), [ArchitectureInitialPlacement.cs:24](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureInitialPlacement.cs#L24), [ArchitecturePasses.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitecturePasses.cs), [ArchitectureStructuredPasses.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureStructuredPasses.cs)); `placementInput` clones declaration-order `components` and `connections` without `qualityProfile`; and there is no `planned` vs `composition` split (`FinishedLabels()` at `:486` reads `composition`).

### 4. Counters, flags, and shared title objects across rejected candidates
- **`facingFramePlacements`** ([compiler:295-301](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L295-L301)): new `frameConflicts(moved, next.titles.boundaries)` runs *after* `routePlacement`, so `remainingPlacementRoutes` stays decremented on rejection; `components`, `state.rawBoundaries`, `state.router` stay untouched.
- **Congested multi-frame bailout** ([placement:284-288](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L284-L288)): sets `state.placementSettled = true` (must skip `refinePlacement()`, which requires moving `ChooseAutomaticPlacement()` out of `RefinePlacement()` in `ArchitectureCompiler.cs`).
- **`tryHubTrunks`** ([compiler:381-392](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L381-L392)): moves no counters; calls `finishFrameTitles(scene)` on a fresh `scene` (nothing shared with `state`); on rejection leaves `state.router`, `state.placementSettled`, `components`, `state.rawBoundaries` untouched. On acceptance sets `state.router = fan.router` (a non-`Router` `RouteSource`), `state.placementSettled = true`, and `trunks: true`.
- **`fitFrameBands`** ([placement:199-256](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L199-L256), called from `chooseAutomaticPlacement` with `fitWidth = false` and `recoverWideFrames` with `fitWidth = true`):
  - `routedFrameLaneCandidates++` runs *after* `frameLayout` and `++attempts > 6`, *before* `evaluateCandidateScene` — **must stay incremented** on every rejection (including `earlyReject` / `!preservesDirectedColumns` before `makeRouter`). Never touches `remainingPlacementRoutes` or `routedStructuredCandidates`.
  - `finishFrameTitles(proposal.next)` ([placement:247](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L247)) mutates `proposal.next.titles.boundaries[*].title` **in place** before `proposal.isValid()` so the closure over `next` sees the slid titles; safe because `proposal.next` has fresh titles from `resolveConnectionComposition` (do not share title objects across scenes, and do not make `finishFrameTitles` return a copy unless `isValid` takes it).
  - `placementSettled = true` only when `best` is accepted and `!fitWidth`; `adoptFrameLayout` updates `state.router`, `state.rawBoundaries`, and `components` only on acceptance.
- **`tryFrameOrder`** ([placement:176-195](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L176-L195), called by `sharedHubPlacement`, `frameAttachmentLanes`, `frameReturnPlacements`, `orderedFramePlacement`, `frameSpinePlacement`): increments `routedFrameLaneCandidates += 1` after `frameLayout` and before `evaluateCandidateScene` (**must stay incremented** on rejection). Never sets `placementSettled` (`refinePlacement()` still runs after acceptance!). Updates `state.router`, `state.rawBoundaries`, `components` only on acceptance.
- **`peripheralFramePlacement` & `foldedChain`** ([placement:478-487](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L478-L487)): go through `consider(..., 0, 'fold')`; `remainingPlacementRoutes` decrements after `preservesDirectedColumns`, `frameConflicts`, and `minimumFinalViewBox` (`fitsFold`) and **must stay decremented** on rejection. `checkFoldLabels` is lazily cached on `best.scene` and reused across rejected `foldedChain` attempts.
- **`evaluateCandidateScene` (`earlyReject: true`)** ([placement:873-889](file:///C:/projects/archify/archify/renderers/architecture/architecture-placement.mjs#L873-L889)): in `alignNearlyFacingCards` (`useAllowance: true`), `routePlacement` runs *before* `earlyReject`, so `remainingPlacementRoutes` and `attempts` **stay decremented**; in `improveFrameLanes`, `sharedFrameFanCandidates` (`reduceDenseCrossings:1200`), and `refineStructuredPlacement` (`:1303`), `routedFrameLaneCandidates` / `routedStructuredCandidates` increment *before* `evaluateCandidateScene` and **stay incremented** on early or late rejection.
- **`clearBypasses`**, **`improveCaptions`**, **`attachCaptions`**, **`recoverWideFrames`**: `clearBypasses` and caption passes touch no counters, `placementSettled`, `state.router`, `state.rawBoundaries`, or shared titles (`clearBypasses` creates fresh `titles` in the rim-only branch). `recoverWideFrames` delegates to `fitFrameBands(..., true)`, so only `routedFrameLaneCandidates` survives rejection; acceptance updates `state.router`, `state.rawBoundaries`, `components` via `adoptFrameLayout`.

### 5. JavaScript semantics in the new/changed files
- **Sorts in place visible later:**
  - `automatic-placement.mjs:322` (`sweepColumns`): `column.sort(...)` mutates `column` in place; subsequent sweeps (`[true, false, true, false]`) read the reordered `column` for `gaps`, `column[0].y`, and stable-sort ties.
  - `automatic-placement.mjs:549` (`chooseIslandLayout`): `parents.sort(...)` mutates `incoming.get(target)` in place; visible to `layOutIsland`, its alternatives, and `sweepColumns`.
  - `structured-subtree-candidates.mjs:78,88` (`sharedFrameFanCandidates`): `seed.sort(...)` mutates `front` (while `[...front].reverse()` was already snapshotted in the array literal), and `ends.sort(...)` mutates `ends` in place across the two iterations, changing stable-sort tie order on iteration 2.
  - `frame-row-order.mjs:46` (`orderFrameRows`): `row.sort(...)` then `row.splice(...)` mutates rows in place across the 3 passes and the gap-transfer pass.
  - `frame-attachment-placement.mjs:48` (`peripheralFramePlacement`): `exits.sort(...)` governs both `exits[0].cy` and the insertion order of `stack`.
  - `automatic-placement.mjs:66` (`directedColumns`): `ids.sort(...)` mutates `ids` so `sharedSinks` at `:73` is built in `x`-order.
- **Sets/lists growing while iterated:**
  - `automatic-placement.mjs:180-187` (`hasOneWayPath`): `for (const id of visited)` calls `visited.add(next)`.
  - `frame-attachment-lanes.mjs:276-283` (`stackedFrameReturns` -> `column`): `for (const id of seen)` calls `seen.add(peer)` and returns `[...seen]` in BFS insertion order.
  - `frame-attachment-placement.mjs:50-53` (`peripheralFramePlacement`): `for (const entry of stack)` calls `stack.add(peer)` and `:61` lays out cards in `stack` order.
  - `automatic-placement.mjs:36,786,909` (`membersOf`, `idealPositions`, `avoidPinnedComponents`): `for (const x of arr)` calls `arr.push(...)`. (C# `foreach` throws `InvalidOperationException` on all of these.)
- **Generators depending on consumer state:**
  - `architecture-placement.mjs:207-225` (`fitFrameBands` -> `plans`): yields `plan`, consumer updates `best`, generator resumes and checks `best !== previous` before yielding `{ ...plan, routingOptions: { separateRuns: true } }`. Eager materialization never emits the retry.
  - `banded-frames.mjs:103-128` (`improveGrid`): mutates `cells` in place before each `yield low`; consumers (`banded-frames.mjs:182`, `compress-frames.mjs:89`) snapshot `all` inside the loop. Materializing first destroys all intermediate snapshots.
  - Lazy generators behind `break` (`frameBandPlacements`, `stackFrames`, `alignFrameRows`, `frameReturnPlacements`, `foldedChain`): consumers break early on attempt cap or first accepted move.
- **`undefined` / empty `Math.max`/`Math.min` / `NaN`:**
  - `frame-attachment-lanes.mjs:176-200,230-258,290-303` (`sharedReturnPlacement`, `adjacentFrameReturns`, `stackedFrameReturns`): `source`, `relay`, `bridge`, `top[0]`, `bottom[0]`, `ids[i]`, `columns[1][i]` can be `undefined`; `boxes.get(undefined)?.width ?? 0` returns `0` and `clearance(id, undefined)` returns `0` (C# dictionary lookup with `null` throws).
  - `banded-frames.mjs:154-156,172` (`orders`): dummy cells `{}` have `id === undefined`; `adjacent.get(undefined)?.size ?? 0` is `0`.
  - `frame-attachment-lanes.mjs:442`: `Math.min(...room, ...row.slice(1)...)` works when `room` is empty (`room.Min()` in C# throws).
  - `compress-frames.mjs:45`: `rank.get(a) - rank.get(b)` produces `NaN` if a wrap id is unknown before `frameRows` rejects it (needs `Js.Sort`).
  - `automatic-placement.mjs:364`: `const [edge, next] = outgoing.get(item)` yields `undefined` when length `< 2` (C# indexing throws).
  - `automatic-placement.mjs:139`: `JSON.stringify([edge.variant, ...])` encodes `undefined` array elements as `null`.
- **`Map` order after overwrite (and mutation during iteration):**
  - `frame-spine.mjs:59-77` (`bandsAround`): `row.set(member, -y)` and `row.set(id, row.get(peer) + sign)` overwrite values *while iterating* `for (const [id, y] of row)`! In JS this does not throw, does not move keys to the end, and `:75` reads the updated `row.get(id)` on the next neighbor. Preserving original key order in `row` controls `ids` order in `pack:157` -> `placeBand` tie-breaking.
  - `new Map(boxes)` + `moved.set(id, ...)` everywhere preserves `boxes` order, which controls `signature`/`repeated`/`key`/`positionKey` deduplication keys (`frame-lane-placement.mjs:160`, `banded-frames.mjs:244`, `compress-frames.mjs:137`, `architecture-placement.mjs:562`), whereas `packSharedTargets` (`banded-frames.mjs:196-206`) appends `sides` at the end of `moved`.
- **Falsy `0`:**
  - `frame-spine.mjs:52`: `Math.sign(row.get(peer)) || sign` (0 on spine falls back to `sign`); `:60,67,68` (`!y`, `row.get(peer)` treat `0` as falsy); `:154` `.filter(Boolean)` drops row `0`.
  - `frame-row-order.mjs:105`: `!required[j]` tests `required[j] === 0`; `:106` `spare > 0` skips index 0.
  - `frame-attachment-lanes.mjs:84,87,102,234,391,456` (`j && ...`, `j ? 1 : -1`, `outer ? ... : 0`, `side[...] ? 'bottom' : 'top'`), `frame-attachment-placement.mjs:44` (`!direction`), `banded-frames.mjs:81,88` (`dx && dy`, `!area`), `automatic-placement.mjs:142,415` (`||` chains skip `0` and `NaN` -> `Js.Or`), `architecture-placement.mjs:249,1214` (`!count`, `!initialOffset`). Conversely, `hub-trunks.mjs:108` tests `lane !== undefined` because `lane === 0` is valid (`double?` in C#).
- **Object identity as key:**
  - `JsonObject` connection identity in `hub-trunks.mjs:118,160` (`routes`), `frame-spine.mjs:198,205` (`reservedSides`, `portOrderFor`), `banded-frames.mjs:226` (`reservedSides`), `frame-attachment-lanes.mjs:214,269,374,422,457` (`reservedSides`, `bypass`, `sideFor`), `architecture-placement.mjs:812,835,860` (`routes`, `overhangs`, `preserve`) — `planningOrder` must contain the original `JsonObject` references from `arch.connections`, not deep clones.
  - `ArchBoundary` identity in `frame-spine.mjs:148,176` (`intervals`, `owner`, `frames`), `frame-attachment-lanes.mjs:141`.
  - `Box` identity in `hub-trunks.mjs:100-101` (`groupBy`), `structured-subtree-candidates.mjs:44,70`; `Cell` identity in `banded-frames.mjs:84,109,121` (`p === a`, `recent.includes(pair)` — `Cell` must be a class with reference equality, not a `record`); `entry` identity in `frame-attachment-placement.mjs:50` (`stack`); `ArchScene`/`best` identity (`ReferenceEquals`, never `record` `!=`) in `architecture-placement.mjs:217,805,846`.

### 6. Realistic diagrams reaching each uncovered function (`layout: { mode: "auto" }`, `quality_profile: "standard"` unless noted)

1. **`packGrid`** ([banded-frames.mjs:190](file:///C:/projects/archify/archify/renderers/architecture/banded-frames.mjs#L190), via `fitFrameBands` -> `frameBandPlacements` -> `plan.fold`):
   A 5-stage pipeline of 10 services in 5 disjoint 2-card frames (`ingest:[a1,a2]`, `validate:[b1,b2]`, `enrich:[c1,c2]`, `index:[d1,d2]`, `serve:[e1,e2]`) connected as a linear chain `a1->a2->b1->b2->c1->c2->d1->d2->e1->e2` (9 edges `<= 13`). Horizontal width (`~2328px > 1040px`) flips `root` vertical (`heightPx ~ 1050 > 880`, `heightPx > widthPx * 1.35`), triggering `fitFrameBands` even with 0 crossings and entering `plan.fold` -> `packGrid`.

2. **`hub-trunks` `assignPorts` and `assignLanes`** ([hub-trunks.mjs:50,81](file:///C:/projects/archify/archify/renderers/architecture/hub-trunks.mjs#L50)):
   Unframed 8-card diagram: 5 services (`api`, `worker`, `cron`, `billing`, `notify`) each connecting to 3 shared stores (`pg`, `redis`, `kafka`) (15 connections, no frames, no `pos`/`viewBox`). All 5 hubs rank in column 0 and all 3 stores in column 1 (`sinks` share `x`), so `tryHubTrunks` -> `hubTrunks` -> `bundle` runs both `assignPorts` (including `spill = true`, since `group.length = 5` makes `60 - 12 < 16 * 4`) and `assignLanes` (both `down = false` and `down = true`).

3. **`sharedReturnPlacement`** ([frame-attachment-lanes.mjs:172](file:///C:/projects/archify/archify/renderers/architecture/frame-attachment-lanes.mjs#L172)):
   ```json
   {
     "layout": { "mode": "auto" },
     "meta": { "title": "Payment orchestration", "quality_profile": "standard" },
     "components": [
       {"id":"client","label":"Client","type":"frontend"},
       {"id":"gw","label":"Gateway","type":"backend"},
       {"id":"orch","label":"Orchestrator","type":"backend"},
       {"id":"audit","label":"Audit","type":"database"},
       {"id":"pay","label":"Pay Worker","type":"backend"},
       {"id":"ship","label":"Ship Worker","type":"backend"},
       {"id":"vault","label":"Vault","type":"security"}
     ],
     "boundaries": [
       {"kind":"region","label":"Core","wraps":["gw","orch","audit"]},
       {"kind":"region","label":"Workers","wraps":["pay","ship"]}
     ],
     "connections": [
       {"from":"client","to":"gw"},
       {"from":"gw","to":"orch"},
       {"from":"orch","to":"pay"}, {"from":"pay","to":"orch"}, {"from":"pay","to":"audit"},
       {"from":"orch","to":"ship"}, {"from":"ship","to":"orch"}, {"from":"ship","to":"audit"},
       {"from":"orch","to":"vault"}, {"from":"vault","to":"audit"}
     ]
   }
   ```
   2 disjoint frames (`main[3]`, `group[2]`), `outside=[client, vault]`, `replies=2`, bipartite return mesh yields `>= 2` crossings (`frameBands` skips 2 frames with max size 3; `sharedHubPlacement` skips non-tree), entering `frameReturnPlacements` -> `sharedReturnPlacement`.

4. **`adjacentFrameReturns`** ([frame-attachment-lanes.mjs:222](file:///C:/projects/archify/archify/renderers/architecture/frame-attachment-lanes.mjs#L222)):
   8 cards, 2 disjoint frames: `main` (`["gw","auth","orch"]`), `group` (`["w1","w2","w3"]` — size 3 skips `sharedReturnPlacement`), `outside` (`client` -> `gw`, `collector` relay -> `gw`). Connections: `client->gw`, `gw->auth`, `auth->orch`, `orch->gw`, and for each `w` in `w1..w3`: `orch->w`, `w->orch`, `w->collector`, plus `collector->gw` (14 edges). `relay = collector`, `entry = gw`, `bridge = auth`, `top = [client]`, `replies = 3`, `>= 2` crossings -> reaches `adjacentFrameReturns`.

5. **`stackedFrameReturns`** ([frame-attachment-lanes.mjs:274](file:///C:/projects/archify/archify/renderers/architecture/frame-attachment-lanes.mjs#L274)):
   9 cards, 2 disjoint frames: `main` (`["ingress","audit","planner","dispatch"]` — size 4 skips both `sharedReturnPlacement` and `adjacentFrameReturns`), `group` (`["w1","w2","w3"]`), `outside` (`["web","mobile"]`). Connections: `web->ingress`, `mobile->ingress`, `ingress->audit`, `ingress->planner`, `planner->dispatch`, and for each `w` in `w1..w3`: `dispatch->w`, `w->dispatch`, `w->audit` (14 edges). `entries = {ingress}`, `left = {audit, ingress}` (`columns[0]`), right `{dispatch, planner}` (`columns[1]`), `2 + 2 = 4`, `>= 2` crossings -> reaches `stackedFrameReturns`.

6. **`placeIsolatedPeers`** ([frame-attachment-placement.mjs:281](file:///C:/projects/archify/archify/renderers/architecture/frame-attachment-placement.mjs#L281)):
   ```json
   {
     "layout": { "mode": "auto" },
     "meta": { "title": "Peer reflection", "quality_profile": "standard" },
     "components": [
       {"id":"p0","label":"Router","type":"backend"},
       {"id":"p1","label":"Shard 1","type":"backend"},
       {"id":"p2","label":"Shard 2","type":"backend"},
       {"id":"p3","label":"Shard 3","type":"backend"},
       {"id":"p4","label":"Shard 4","type":"backend"},
       {"id":"f0","label":"Aggregator","type":"backend"},
       {"id":"f1","label":"Store A","type":"database"},
       {"id":"f2","label":"Store B","type":"database"},
       {"id":"iso","label":"Metrics","type":"cloud"}
     ],
     "boundaries": [
       {"kind":"region","label":"Shards","wraps":["p0","p1","p2","p3","p4"]},
       {"kind":"region","label":"Stores","wraps":["f0","f1","f2"]}
     ],
     "connections": [
       {"from":"p0","to":"p1"}, {"from":"p0","to":"p2"}, {"from":"p0","to":"p3"}, {"from":"p0","to":"p4"},
       {"from":"f0","to":"f1"}, {"from":"f0","to":"f2"},
       {"from":"p1","to":"f2"}, {"from":"p4","to":"f1"},
       {"from":"p1","to":"iso"}
     ]
   }
   ```
   `root` stays horizontal (`392 + 92 + 392 = 876px <= 1040px`); `Shards` (`5` children, height `602`) > `Stores` (`3` children, height `290`, placed at `y = 156`); crossed links `p1->f2` and `p4->f1` reflect `Stores` (`improvement >= 48`), adding `Shards` to `adjustedPeers`; `placeIsolatedPeers` then slides `iso` from below `Stores` (`y = 542`) up to `y = 30` (clear of `Stores` since `30 + 60 + 40 = 130 <= 156`).

BLOCKING: 1, SHOULD-FIX: 2, ACCEPTED-RISK: 0
