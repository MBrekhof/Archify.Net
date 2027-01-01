## Findings

### 1. `LayeredRouting.cs` is omitted from the Files table and is not ready for tiers
- **Severity:** BLOCKING
- **File and line:** [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L12-L26) ("Already in the port: … `LayeredRouting`"), vs port at `7e7911b` [LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L18-L19), [LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L555), [LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L584-L595) and upstream [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L23), [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L503).
- **Concrete input:** Any showcase `auto` tier diagram with a labelled vertical, diagonal, or non-adjacent connection (e.g., [web-app-auto.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-web-app-auto.architecture.json), [v350-16cec1.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-16cec1.architecture.json)). `measure()` only populates `stations` for inline same-row adjacent-column edges without authored offsets; `LayeredRouting.cs:595` does `var label = stations.Get(edge);` without calling `labelStation(edge, !narrow && span < 204 ? span : 0)`, so every other labelled edge gets `null` (dropping caption routing/stations). `LayeredRouting.cs:555` also expects pre-measured `ArchBoundary` frames rather than measuring raw boundaries via `frameBounds(..., { whollyInferred: true, enforcesBoundaryTitleComposition: true })` when `!grid`.
- **Fix:** Add `LayeredRouting.cs` to the Files table ahead of Row 3. In `RouteLayers`: when `!grid`, measure `entries` with `ArchitectureCompiler.FrameBounds(...)` (or provide an overload accepting raw boundaries); replace line 595 with `stations?.Get(edge) ?? LayeredText.LabelStation(edge, !narrow && span < 204 ? span : 0)`; guard `entries` with `Js.MinOf`/`Js.MaxOf` in `OuterLane` (lines 585–586) to match JS `Infinity`/`-Infinity` if `entries` is empty.
- **VERIFIED**

### 2. `Box` lacks `ChannelRows`, and every `Box`-copying helper drops it
- **Severity:** BLOCKING
- **File and line:** [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L22), [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L34-L49), [PlacementCandidates.Shared.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/PlacementCandidates.Shared.cs#L15-L19), [ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L37), [ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L312), [ArchitectureStructuredPasses.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureStructuredPasses.cs#L152), [CompressFrames.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/CompressFrames.cs#L82), [HubTrunks.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/HubTrunks.cs#L54), [HubTrunks.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/HubTrunks.cs#L201).
- **Concrete input:** Any framed showcase `auto` tier diagram (e.g., [v350-16cec1.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-16cec1.architecture.json), [v350-46cfc6.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-46cfc6.architecture.json)): `measure()` calls `refitBoxesToMargin` → `PlacementCandidates.At`, and `frameChannelPlacement` calls `move` → `PlacementCandidates.At`. Because `PlacementCandidates.At` and the other `new Box { ... }` copies build a `Box` field-by-field instead of cloning, `ChannelRows` is silently dropped, causing `ComponentTextRows` to recompute single-line rows, `ArchitectureReading.Card` to enlarge them, and `RenderSvg` to omit `data-degradation-rung="1"`.
- **Fix:** Add `public CardLayout? ChannelRows { get; set; }` to `Box` before Row 2; preserve `ChannelRows` in `PlacementCandidates.At` and every `new Box` copy in `ArchitectureStructuredPasses`, `CompressFrames`, `HubTrunks`, and `ArchitectureValidation` (or route them through a `Box.Clone()` / `At` helper); carry `CardLayout? ChannelRows` on `sizedComponents` (without mutating `arch["components"]`) and copy it in `MeasureComponent`.
- **VERIFIED**

### 3. `prepared.channelFont`: `null` (from `compileFrameChannel`) vs `undefined` (default `11`)
- **Severity:** BLOCKING
- **File and line:** [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L19), [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L22), vs upstream [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L413-L415), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L594), [architecture-output.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-output.mjs#L436-L444).
- **Concrete input:** [v350-a92897.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-a92897.architecture.json). The baseline wins `automatic` (`composition.channelFont` is `undefined`), then `tryFrameChannel` recompiles with `prepared: { boxes, router, channelFont: composition.channelFont ?? null }`. In JS, `{ channelFont = 11 } = prepared ?? {}` only defaults `undefined`, leaving `null` as `null`, so [a92897.architecture.svg](file:///C:/Projects/Archify.Net/tests/goldens/v350-svg/a92897.architecture.svg#L1) has no `data-degradation-rung="1"` and keeps `fonts.detail` in the legend `<style>`. In C#, defaulting `double? ChannelFont` with `?? 11` turns `null` into `11` and breaks output parity on every `automatic` diagram adjusted by `frame-channel`.
- **Fix:** Do not apply `?? 11` inside `ArchitectureCompiler`. Have `PreparedPlan` carry `double? ChannelFont` explicitly: `layeredPlans`, `placePeers`, and `placeDependencies` pass `ChannelFont: 11`, while `CompileFrameChannel` passes `ChannelFont: composition.ChannelFont` (`null` or `11`).
- **VERIFIED**

### 4. `RoutedPath` / `SceneRoute` must separate `LabelBox` from `Station`, and `ArchScene` needs `Trunks`
- **Severity:** SHOULD-FIX
- **File and line:** [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L22), [Routing.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L28), [ArchitectureComposition.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L7-L24), [ArchitectureComposition.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L530-L532), vs upstream [architecture-composition.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-composition.mjs#L531-L534), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L572).
- **Concrete input:** (a) [v350-a92897.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-a92897.architecture.json) in `compileFrameChannel`: its moved labels have `Leading == null`; routing them through `Station` would trigger `ArchitectureComposition.cs:532` (`rect.Leading = 16`), changing `ConnectionLabelTextFit` font size and pill `rx`. (b) A `deployment-ownership` diagram settled by `tryHubTrunks` with an outline run: `frameChannelCandidates` must see `composition.trunks` and yield nothing (`ArchitectureCompiler.cs:194` keeps `trunks` only as a constructor local).
- **Fix:** Add `LabelRect? LabelBox = null` to `RoutedPath` and `SceneRoute`; in `ResolveConnectionComposition`, prefer `route.LabelBox?.Clone()` without overwriting `Leading`. Add `bool Trunks = false` and `double? ChannelFont = null` to `ArchScene`.
- **VERIFIED**

### 5. `ArchitectureCompiler` gaps: `tryHubTrunks` gating, non-cloning `compileFrameChannel`, and nullable `TryCompile`
- **Severity:** SHOULD-FIX
- **File and line:** [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L56-L62), [ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L75), [ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L194), vs upstream [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L166), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L408), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L418), [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L593-L623).
- **Concrete input:** (a) Any diagram falling back to `alternatives` (`ranked`, `alternate-axis`, `median-ranks`, `compact-layers`, `packed-frames`) whose graph qualifies for `hubTrunks`: `ArchitectureCompiler.cs:194` runs `TryHubTrunks()` unconditionally, overriding those strategies. (b) Any diagram hitting `compileFrameChannel` (`v350-a92897`, `v350-46cfc6`): deep-cloning `arch` via `CloneDiagramWithBrandMarks` (as `ArchitectureRepairs` and `ArchitectureOutput:200` do) breaks `JsonObject` reference equality in `paths.Get(relation)` and `afterLabels.Has(label.Relation)`, silently rejecting every candidate. (c) `placementMemo.hit` and `banks && !measured` return `null`, which the C# constructor `new ArchitectureCompiler(...)` cannot do.
- **Fix:** Gate `TryHubTrunks()` on `placementStrategy is null or "balanced-hub"`; pass the same `ctx` / `arch` (uncloned) in `CompileFrameChannel` (and clone `prepared.Boxes` before `RefitBoxesToMargin` mutates `components` at `ArchitectureCompiler.cs:164`); add `ArchitectureCompiler.TryCompile(...) -> ArchitectureCompiler?`.
- **VERIFIED**

### 6. Step build order and missing prerequisite edits in `AutomaticPlacement.cs` and `SideChannels.cs`
- **Severity:** SHOULD-FIX
- **File and line:** [2026-12-31-port059-architecture-showcase-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L76-L82), [AutomaticPlacement.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/AutomaticPlacement.cs#L367), [AutomaticPlacement.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/AutomaticPlacement.cs#L854), [SideChannels.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/SideChannels.cs#L32-L33).
- **Concrete input:** Building in the listed step order (`Rows 11, 1, 2, 9`, then `3 to 6`, then `10, 7, 8`): Row 1 (`ComponentRanks`) needs generic `DepthFirstOrder` (`AutomaticPlacement.cs:367` only has private `ForwardOrder` hardcoded to `AutoNode`/`AutoEdge`) and `BoundaryHierarchy` on rank nodes; Row 2 (`LayeredText.StackCardRows`) sets `Box.ChannelRows` (deferred to Row 10); Row 3 (`LayeredPlacement`) reads `ChannelRows`, `LayeredRouting` (Finding 1), and `FrameConflicts`/`RefitBoxesToMargin` (currently `private static` on `ArchitectureCompiler`); Row 4 (`ArchitectureChannels.FitPorts`) sets `StartCorner`/`EndCorner` (`SideChannels.cs:32-33` only has `StartTurn`/`EndTurn`).
- **Fix:** Move `Box.ChannelRows`, generic `DepthFirstOrder`, `ChannelTrack.StartCorner`/`EndCorner` (or a local map in `ArchitectureChannels`), `internal` on `FrameConflicts`/`RefitBoxesToMargin`, and the `LayeredRouting.cs` updates ahead of Rows 1–3.
- **VERIFIED**

---

## Direct Answers to the Questions

### 1. Left out (`ARCHIFY_AUTOMATIC_REFLOW=1`)
- All three dropped parts are genuinely unreachable without `ARCHIFY_AUTOMATIC_REFLOW=1`:
  1. `alternatives` when `tiers.length === 0` ([render-architecture.mjs:139](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L139)).
  2. `oversized` ([architecture-compiler.mjs:395-398, 407](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L395-L407)): `canFold` requires `!placementStrategy` while `oversized` requires `reflow` (`placementStrategy || env`), a contradiction without the env var. Same for `|| reflow` in `canFold` (`:392`), so `measuredChannels()` without banks only runs without frames.
  3. `reflow && !validatesCandidateScene(...)` ([architecture-compiler.mjs:466](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L466)): same contradiction (`canFold` requires `!placementStrategy`).
- Other lines/clauses reachable only with `ARCHIFY_AUTOMATIC_REFLOW=1`:
  - `|| arch.boundaries?.length || connections.some(edge => edge.from === edge.to)` at [architecture-compiler.mjs:100](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L100) (when `reflow` is true without the env var, `placementStrategy` is already truthy);
  - `Boolean(reflow)` differing from `Boolean(placementStrategy)` at [architecture-compiler.mjs:159](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L159);
  - the false branches of `arch.components.length > 3` and `arch.components.length >= 4 && arch.connections?.length && arch.connections.every(e => e.from !== e.to)` at [render-architecture.mjs:141-142](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L141-L142) (whenever `tiers.length > 0`, `layeredPlans`/`architectureGraph` already guarantee `>= 5` components, `>= 8` connections, and no self-loops).
- Nothing the plan drops is reachable without `ARCHIFY_AUTOMATIC_REFLOW=1`.

### 2. Shared state between proposals
- **When each rank search runs:**
  - *When the list is built (eager):*
    - Inside `layeredGraph` (before `plans` is built, for both normal and `landscape` calls): `frameEntryRanks` (`flanking-columns`, `pipeline`, `terminal-row`, `subscriber-tier`, `client-tier`, `gateway-block`, `terminal-column`, `parallel-inputs`, `entry-grid`, `input-bands`).
    - Non-landscape: `fanColumns` (structure eager, `placePeers` lazy), `split-pair`, `peerColumns` (structure eager, `placePeers` lazy), `sharedDependencies` (split eager; `sharedRanks` / `placeDependencies` / `sharedFrameRanks` lazy), `entry-lane`, `feedback`, `hub-frames`, `approach`, `shared-sink`, `packed-siblings`, `packed-siblings-narrow`, `gateway` / `gateway-inline` (`compactRanks` at [layered-placement.mjs:333](file:///C:/projects/archify/archify/renderers/architecture/layered-placement.mjs#L333)).
    - Landscape: `folded-path`, `service-row`, `callers`, `source-frame`, `flow-frames-{4,3}` primary (`flowFrameRanks` at `:233`), `forward-fork-{4,3}`.
  - *When considered (lazy):*
    - Non-landscape: `fan-*` (`placePeers`), `facing-peers-*` (`placePeers`), `shared-dependencies-{1,2}`, `dependency-columns`, `shared-frame` (and its `{ aligned: true }` fallback), `wide-captions`, `wide-captions-staggered`, `tiers-*`, `mixed-frames*`, `folded-tiers-*`, `compact-tiers-*`, `beside-frame-*`.
    - Landscape: `columns`, `through-frame`, `entry-row`, `entry-row-clear`, `entry-row-branch`, `adjacent-frames`, `flow-frames-{4,3}` `{ relaxed: true }` fallback.
- **Which searches read `x`, `y`, `depth` left by an earlier one:** **None.** Every search that evaluates `cost()`/`eligible()`/`average()` writes fresh `x` and `y` onto every node in `graph.nodes` via `cells(...)` or `layeredRanks`'s initialization loop before reading them, and `depths(group)` writes `depth` on every node in `group` before reading it (and only reads nodes already placed in `ordered` / same `group`). The plan's statement *"and several searches start from what the last one left"* ([plan:39-40](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md#L39-L40)) is inaccurate, though keeping upstream call order is still required.
- **Does a proposal's result depend on which proposals ran before it? Yes**, via four real shared mechanisms:
  1. `seen` in `layeredPlans` ([layered-placement.mjs:184, 195-196](file:///C:/projects/archify/archify/renderers/architecture/layered-placement.mjs#L184-L196)): a duplicate key makes a later plan return `undefined` (`rejected: "unavailable"`), or fall through to `fallback` (changing which rank search `shared-frame` / `flow-frames-*` runs).
  2. `selected` closure inside `add()` (`:189-206`): `-compact` shares `primary.ranks`, and `-tight` uses whichever of `primary`/`alternate` was selected.
  3. `placementCache` (`placementMemo`) in `chooseArchitecture` ([render-architecture.mjs:76, 89-93](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L76-L93)): a later alternative with identical memo key replays the cached row without compiling or replacing `winner`.
  4. `winner` state (`:134-156`): gates `winner-tight`, `alternatives`, `automatic`, `landscape`, and each landscape `name-tight` (rechecked against the *current* `winner` on every iteration), and `bestComposition` keeps the earlier proposal on exact `(crossings, score)` ties.

### 3. Rejected rows in `data-layout-choice`
- **Diagnostics ending up in `diagnostics[0].code` without a throw:** **None** in `chooseArchitecture`.
  - Advisories (`architecture/outline-run`, `architecture/label-drift`) only run in `architectureRouteAdvisories` *after* `chooseArchitecture` and `tryFrameChannel`.
  - `cleanCrossingProblems` and `cleanAmbiguousCorridorProblems` only emit non-throwing warnings in `standard` when opted in (`warnInStandard`/`allowShortWorkflowTrunks`), which architecture leaves `false`, and `chooseArchitecture` only runs at `showcase` where every `clean*Problems` records an `error` and appends to `problems` (so `validateArchitecture` throws).
  - Nested `withIsolatedDiagnosticRecording` calls (`sceneValidationDiagnostics`, `verifyFixedHeight`, `invalidRoutes`, `candidateProblems`) allocate a fresh `entries: []` list and never write to the outer `diagnostics` array.
  - Thus `diagnostics.length` is always `0` on normal return (`unavailable` when `!result`), and validation/legend failures always take the `catch` path (`error.archifyDiagnostics[0].code`). Note the order trap: `catch` must read `error.Diagnostics[0].Code` (in `problems` order), **not** `diagnostics[0].Code` (where `clean*Problems` record before `ThrowDiagnosticProblems` records earlier local `diagnostics`).
- **Port at HEAD (`7e7911b`) vs upstream inside compile, `validateArchitecture`, or `renderSvg`:** No extra or reordered diagnostics were found. `ArchitectureValidation.cs:169-1048`, `Geometry.cs`, `RouteQuality.cs`, `Legend.cs`, and `Diagnostics.cs:103-170` match upstream's recording points, isolation, and emission order.

### 4. `compileArchitecture` with `prepared`, each `placementStrategy`, and `banks`
- **`prepared`:**
  - *Skips:* pre-sizing `stackCardRows` (`:99`), `frameComponentOrder` (`:120`), `automaticComponentPositions` (`:126`), `measureComponent` (`:153`), `placementMemo` (`:156`), `makeRouter` (`:227`), `placeCrossedLeaf`/`placeCrossedSinks`/`facingFramePlacements` (`:241`), `canFold` / `measuredChannels` (`:391, 405, 465`), `tryGridRoutes`, `tryHubTrunks`, `chooseAutomaticPlacement`, `refinePlacement` (`placementSettled = true`).
  - *Runs:* `connectionPlan` (in authored component order), `boundsFor` + `refitBoxesToMargin`, `resolveConnectionComposition` (with `channelFont`), `finishFrameTitles`, declaration-order sort of `routes`/`labels`/`arrowheads`, `labelBoxes` setup, `validateArchitecture`, `renderSvg`.
- **`banks` (`paired-banks`, `ordered-banks`, `compact-banks`):**
  - *Skips:* `placementMemo` (`:156`), `makeRouter` (`:227`), `placeCrossedLeaf`/`Sinks`/`facingFramePlacements` (`:241`), `tryGridRoutes`, `tryHubTrunks`, `chooseAutomaticPlacement`, `refinePlacement`, post-refinement `canFold`.
  - *Runs:* `automaticComponentPositions` (needed so `components` → `routable` → `canRoute` succeeds), `measuredChannels(true) ?? measuredChannels(true, 'right') ?? measuredChannels(true, 'left')` (returns `null` if none passes), then `finishFrameTitles`, declaration-order sort, `validateArchitecture`, `renderSvg`.
- **`wrapped-ranks`:**
  - *Skips:* `placementMemo` (`:156`), `canFold` (`:391`). When `connections.every(canRoute)`: `placementSettled = true`, so skips `tryGridRoutes`, `tryHubTrunks`, `chooseAutomaticPlacement`, `refinePlacement`.
  - *Runs:* pre-sizing `stackCardRows`, `frameComponentOrder`, `automaticComponentPositions`, serpentine rewrite (`:131-147`), `makeRouter`, `placeCrossedLeaf`/`Sinks`/`facingFramePlacements`, `finishAutomaticLabels(resolveConnectionComposition(...))`, `finishFrameTitles`.
- **`ranked`, `alternate-axis`, `median-ranks`, `compact-layers`, `packed-frames`:**
  - *Skips:* `canFold` (`:391`, `:465`) and `tryHubTrunks()` (`:418`).
  - *Runs:* pre-sizing `stackCardRows`, `frameComponentOrder`, `automaticComponentPositions` (with matching option), `placementMemo`, `makeRouter`, `placeCrossedLeaf`/`Sinks`/`facingFramePlacements`, `chooseAutomaticPlacement`, `refinePlacement`, `finishFrameTitles`.
- **`balanced-hub`:** Same as above, except `tryHubTrunks()` **does run** (`:418`).
- **What `ArchitectureCompiler.cs` constructor at HEAD (`7e7911b`) runs that must be skipped:**
  - [ArchitectureCompiler.cs:123](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L123): `FrameComponentOrder` (skip for `prepared`);
  - [ArchitectureCompiler.cs:127](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L127): `AutomaticComponentPositions` (skip for `prepared`; pass strategy `IslandOptions` otherwise);
  - [ArchitectureCompiler.cs:131](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L131): `MeasureComponent` loop (skip for `prepared`; use cloned `prepared.Boxes`);
  - [ArchitectureCompiler.cs:176](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L176): `MakeRouter(routable)` (skip for `prepared` and `banks`);
  - [ArchitectureCompiler.cs:189](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L189): `PlaceCrossedLeaves` (skip for `prepared` and `banks`);
  - [ArchitectureCompiler.cs:193-196](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L193-L196): `TryGridRoutes` / `TryHubTrunks` / `ChooseAutomaticPlacement` / `RefinePlacement` (skip all four for `prepared`, `banks`, and settled `wrapped-ranks`; skip `TryHubTrunks` when `placementStrategy` is set and `!= "balanced-hub"`).

### 5. JavaScript semantics pitfalls in the new files
- **Sorts in place (stability and re-reads):** [component-ranks.mjs:601](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L601) (`frame.sort` inside `while (frame.length)` — ties inherit prior iteration's order via Timsort); [component-ranks.mjs:1383](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L1383) (`row.sort` across `[-1, 1, -1]` sweeps — ties carry over across sweeps); [dependency-columns.mjs:40](file:///C:/projects/archify/archify/renderers/architecture/dependency-columns.mjs#L40) (`edges.sort` before `edges[1 - i]` reads the partner); [architecture-channels.mjs:76, 115](file:///C:/projects/archify/archify/renderers/architecture/architecture-channels.mjs#L76); [peer-columns.mjs:27, 47, 61, 92](file:///C:/projects/archify/archify/renderers/architecture/peer-columns.mjs#L27); [component-ranks.mjs:339, 627, 675, 1024, 1066](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L339). Always use `Js.Sort`.
- **Collections mutated during iteration:** [component-ranks.mjs:654](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L654) (`for (const node of seen) ... seen.add(link.b)` throws in C# `HashSet`/`JsSet` — use an index loop over a `List` + `HashSet`); [component-ranks.mjs:334-340, 555-558, 598-602, 648-653, 1082-1091, 1108-1117, 1325-1340](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L598-L602); [architecture-channels.mjs:29, 279, 133-135](file:///C:/projects/archify/archify/renderers/architecture/architecture-channels.mjs#L29) (`points[0][0] = x` with immutable `Pt` structs needs reassignment `points[0] = points[0] with { X = x }`).
- **`undefined` / `null` / `NaN` / falsy-zero:**
  - [architecture-compiler.mjs:413 vs 594](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L413): `{ channelFont = 11 }` defaults `undefined`, not `null` (Finding 3).
  - [component-ranks.mjs:1280-1282](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L1280-L1282): `if ((primary || flowX) < 0)` falls back to `flowX` when `primary === 0`, not just when `hasFrame` is false (wrong if coded as `primary ?? flowX`).
  - [architecture-channels.mjs:207, 218, 224](file:///C:/projects/archify/archify/renderers/architecture/architecture-channels.mjs#L207-L224): `cards[index + 1]` and `bank[i + 1]` yield `undefined` at the last index (C# throws `ArgumentOutOfRangeException` without bounds check).
  - [render-architecture.mjs:167](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L167): `!(arch.connections?.length <= 64)` is `true` when `connections` is absent.
  - [layered-placement.mjs:62](file:///C:/projects/archify/archify/renderers/architecture/layered-placement.mjs#L62): `Math.floor(available / (gaps.length - i))` can see negative `available` (must use floating-point `Math.Floor`, not integer `/`).
  - [layered-text.mjs:51, 114](file:///C:/projects/archify/archify/renderers/architecture/layered-text.mjs#L51): `\w` is ASCII-only and `\s` includes U+FEFF — must use `JsRegex.Rx`.
- **Empty `Math.min` / `Math.max`:** [component-ranks.mjs:517](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L517) (`Math.min(...n.in.map(...))` returns `Infinity` for a loose source — C# `.Min()` throws); [peer-columns.mjs:100](file:///C:/projects/archify/archify/renderers/architecture/peer-columns.mjs#L100) (`Math.max(20, ...placed...)` when `placed` is empty); [layered-routing.mjs:495](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L495) (`outerLane` `Math.min`/`Math.max` on `scene.frames`).
- **Identity of empty cells, frames, routes, and edges:** [component-ranks.mjs:291, 1259](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L291) (each empty cell `{}` must be a distinct reference object, never a shared singleton or struct); `n.frame` equality across `component-ranks.mjs`, `frame-lane-placement.mjs:31`, and `Map`/`Set` keys on `JsonObject` edges/boundaries and `SceneRoute` (`frame-lane-placement.mjs:108`, `architecture-compiler.mjs:623` — Finding 5).
- **`localeCompare`:** [component-ranks.mjs:176, 678, 1120](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L678) use `Js.LocaleCompare` (ICU CLDR root), whereas [component-ranks.mjs:36](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L36) uses `<`/`>` (`string.CompareOrdinal`).
- **`JSON.stringify` of `undefined`, numbers, and key order:** [component-ranks.mjs:673](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L673) (`[type, label, sublabel, tag]` turns absent fields into `null`, never omitted); [layered-placement.mjs:195](file:///C:/projects/archify/archify/renderers/architecture/layered-placement.mjs#L195) (`widthOverride`/`rowPitch` as `null`, `Js.Num` for fractional `n.x`); [architecture-compiler.mjs:162](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L162) (`b.channelRows ?? null` must serialize full `CardLayout` structure into the memo key); [render-architecture.mjs:272-279](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L272-L279) (row key order, `NaN` → `null` on `invalid-cost`, `Js.Stringify` + `Js.EncodeUriComponent`, first-occurrence `<svg ` replacement only).
- **`Map` order after overwrite:** [architecture-compiler.mjs:248, 267, 480](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L480) (`components.set` must preserve authored component order in `RenderSvg` and `BuildLayoutReport` — `JsMap` handles this); [component-ranks.mjs:1098](file:///C:/projects/archify/archify/renderers/architecture/component-ranks.mjs#L1098) (`next.set` on parallel main edges preserves `next.keys()` order).

### 6. What downstream consumers need from `channelRows`, `channelFont`, `labelBox`, and a `prepared` router that HEAD lacks
- **`channelRows`:**
  - `Box` ([Geometry.cs:34](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L34)) has no `ChannelRows` property, and `PlacementCandidates.At` / `new Box` copies drop it (Finding 2).
  - `ComponentTextRows` ([ArchitectureComposition.cs:360](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L360), used by output, validation, and desktop-text-floor checks) lacks `if (c.ChannelRows is not null) return c.ChannelRows;`.
  - `ArchitectureReading.Card` ([ArchitectureReading.cs:40](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureReading.cs#L40)) lacks `if (card.ChannelRows is not null) return layout;`.
  - `ArchitectureOutput.RenderSvg` ([ArchitectureOutput.cs:253](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs#L253)) lacks `wrappedCards` (`data-degradation-rung="1"`).
- **`channelFont`:**
  - `ArchScene` ([ArchitectureComposition.cs:22](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L22)) lacks `ChannelFont` (and `Trunks`).
  - `ArchitectureOutput.RenderSvg` ([ArchitectureOutput.cs:253, 264](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs#L253-L264)) lacks `data-degradation-rung="1"` and `${composition.ChannelFont ?? fonts.Detail}px` in the legend `<style>`.
- **`labelBox`:**
  - `RoutedPath` ([Routing.cs:28](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L28)), `SceneRoute` ([ArchitectureComposition.cs:7-16](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L7-L16)), and `ResolveConnectionComposition` ([ArchitectureComposition.cs:530-532](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L530-L532)) lack a `LabelBox` separate from `Station` so moved labels keep their original `Leading` (Finding 4).
- **Router / report / chooser hooks of a `prepared` plan:**
  - `ArchitectureCompiler.router` ([ArchitectureCompiler.cs:57](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L57)) is non-nullable `Router` and unconditionally built; `prepared`, `banks`, and post-refinement `measuredChannels()` only supply a `RouteSource` (`plannedRoutes`).
  - `ArchitectureCompiler` lacks `LegendRows` (`needsLandscape` reads `plan.legendRows > 1`) and `BuildLayoutReport` lacks the `CompileFrameChannel` counter-addition (`report.routedPlacementCandidates += countRoutedPlacementCandidates()`).

### 7. Unreached strategy names and functions in `tests/fixtures/diagrams` and `tools/v350-seeds`
- **Strategy names never appearing in any architecture golden (`data-layout-choice`):**
  - Entry plans: `flanking-columns`, `client-tier`, `gateway-block`, `entry-grid`.
  - Non-landscape tiers: `feedback`, `wide-captions`, `wide-captions-staggered`, `mixed-frames`, `mixed-frames-balanced`, `mixed-frames-clear`, `hub-frames`, `approach`, `packed-siblings`, `packed-siblings-narrow`.
  - Landscape tiers: `callers`, `forward-fork-4`, `forward-fork-3`.
  - Fallback alternatives (all 10): `ranked`, `alternate-axis`, `median-ranks`, `compact-layers`, `balanced-hub`, `packed-frames`, `wrapped-ranks`, `paired-banks`, `ordered-banks`, `compact-banks`.
- **Functions/bodies unreached (or only entered up to an early return):**
  - `architecture-channels.mjs`: `arrangeBanks` (also noted uncovered in [tools/v350-seeds/README.md:32](file:///C:/Projects/Archify.Net/tools/v350-seeds/README.md#L32)), `textChannels` / `groupFrames` / `rowGap` in `paired: true` bank mode.
  - `component-ranks.mjs`: `packedFrameRanks` (`mixedBands`, `eligible`), `hubFrameRanks` (past `replies(right)`), `approachRanks` (past guard), `feedbackRanks`, `callerRanks` (`start.frame` and `!start.frame` bodies), `forwardForkRanks` (return map), `client-tier` block in `frameEntryRanks`.
  - `architecture-compiler.mjs`: `wrapped-ranks` rewrite (`:131-147`), `placementMemo` hit (`:156-168`), `banks` block (`:405-411`), pre-sizing `stackCardRows` (`:99-113`).

- **Five small realistic diagrams (JSON):**

1. **`hub-frames` (`hubFrameRanks`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Core Hub", "quality_profile": "showcase" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Web App" },
    { "id": "mobile", "type": "frontend", "label": "Mobile App" },
    { "id": "api", "type": "backend", "label": "API" },
    { "id": "auth", "type": "security", "label": "Auth" },
    { "id": "orders", "type": "backend", "label": "Orders" },
    { "id": "billing", "type": "external", "label": "Billing" },
    { "id": "shipping", "type": "external", "label": "Shipping" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Clients", "wraps": ["web", "mobile"] },
    { "kind": "region", "label": "Core", "wraps": ["api", "auth", "orders"] },
    { "kind": "region", "label": "Partners", "wraps": ["billing", "shipping"] }
  ],
  "connections": [
    { "from": "web", "to": "api", "label": "HTTPS" },
    { "from": "api", "to": "web", "label": "JSON" },
    { "from": "mobile", "to": "auth", "label": "OAuth" },
    { "from": "api", "to": "auth", "label": "Verify" },
    { "from": "api", "to": "orders", "label": "Create" },
    { "from": "orders", "to": "billing", "label": "Charge" },
    { "from": "billing", "to": "orders", "label": "Receipt" },
    { "from": "orders", "to": "shipping", "label": "Dispatch" }
  ]
}
```

2. **`feedback` (`feedbackRanks`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Retry Loop", "quality_profile": "showcase" },
  "components": [
    { "id": "ingest", "type": "frontend", "label": "Ingest" },
    { "id": "parse", "type": "backend", "label": "Parse" },
    { "id": "enrich", "type": "backend", "label": "Enrich" },
    { "id": "score", "type": "backend", "label": "Score" },
    { "id": "review", "type": "backend", "label": "Review" },
    { "id": "profiles", "type": "database", "label": "Profiles" },
    { "id": "ledger", "type": "database", "label": "Ledger" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Storage", "wraps": ["profiles", "ledger"] }
  ],
  "connections": [
    { "from": "ingest", "to": "parse", "label": "Submit", "variant": "emphasis" },
    { "from": "parse", "to": "enrich", "label": "Normalize", "variant": "emphasis" },
    { "from": "enrich", "to": "score", "label": "Evaluate", "variant": "emphasis" },
    { "from": "score", "to": "review", "label": "Escalate", "variant": "emphasis" },
    { "from": "review", "to": "parse", "label": "Requeue", "variant": "dashed" },
    { "from": "parse", "to": "profiles", "label": "Lookup" },
    { "from": "enrich", "to": "ledger", "label": "Read" },
    { "from": "score", "to": "ledger", "label": "Record" }
  ]
}
```

3. **`mixed-frames*` and `packed-siblings` (`packedFrameRanks`, `mixedBands`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Mixed Stores", "quality_profile": "showcase" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Web" },
    { "id": "cli", "type": "external", "label": "CLI" },
    { "id": "api", "type": "backend", "label": "API" },
    { "id": "worker", "type": "backend", "label": "Worker" },
    { "id": "pg", "type": "database", "label": "Postgres" },
    { "id": "redis", "type": "database", "label": "Redis" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Services", "wraps": ["api", "worker"] },
    { "kind": "region", "label": "Primary DB", "wraps": ["pg"] },
    { "kind": "region", "label": "Cache", "wraps": ["redis"] }
  ],
  "connections": [
    { "from": "web", "to": "api", "label": "Request" },
    { "from": "cli", "to": "api", "label": "Command" },
    { "from": "web", "to": "worker", "label": "Stream" },
    { "from": "api", "to": "worker", "label": "Dispatch" },
    { "from": "api", "to": "pg", "label": "Query" },
    { "from": "api", "to": "redis", "label": "Lookup" },
    { "from": "worker", "to": "pg", "label": "Write" },
    { "from": "worker", "to": "redis", "label": "Invalidate" }
  ]
}
```

4. **`client-tier` (`frameEntryRanks`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Client Gateway", "quality_profile": "showcase" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Web" },
    { "id": "mobile", "type": "frontend", "label": "Mobile" },
    { "id": "gateway", "type": "backend", "label": "Gateway" },
    { "id": "auth", "type": "security", "label": "Auth" },
    { "id": "orders", "type": "backend", "label": "Orders" },
    { "id": "db", "type": "database", "label": "Orders DB" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Clients", "wraps": ["web", "mobile"] },
    { "kind": "region", "label": "Backend", "wraps": ["auth", "orders", "db"] }
  ],
  "connections": [
    { "from": "web", "to": "gateway", "label": "HTTPS" },
    { "from": "mobile", "to": "gateway", "label": "HTTPS" },
    { "from": "gateway", "to": "auth", "label": "Verify", "variant": "emphasis" },
    { "from": "gateway", "to": "orders", "label": "Route", "variant": "emphasis" },
    { "from": "auth", "to": "orders", "label": "Token", "variant": "emphasis" },
    { "from": "orders", "to": "db", "label": "Save", "variant": "emphasis" },
    { "from": "auth", "to": "db", "label": "Audit" },
    { "from": "orders", "to": "gateway", "label": "Ack", "variant": "dashed" }
  ]
}
```

5. **Fallback `alternatives` (`ranked`, `alternate-axis`, `median-ranks`, `compact-layers`, `balanced-hub`, `wrapped-ranks`, `paired-banks`, `ordered-banks`, `compact-banks`, `arrangeBanks`, `placementMemo`):** `gateway` has 17 incident edges (`> 16` port cap in `routeLayers`), so every tier proposal returns `unavailable` and `chooseArchitecture` runs all alternatives.
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Busy Gateway", "quality_profile": "showcase" },
  "components": [
    { "id": "gateway", "type": "backend", "label": "API Gateway" },
    { "id": "auth", "type": "security", "label": "Auth" },
    { "id": "orders", "type": "backend", "label": "Orders" },
    { "id": "billing", "type": "backend", "label": "Billing" },
    { "id": "inventory", "type": "database", "label": "Inventory" },
    { "id": "notify", "type": "messagebus", "label": "Notify" }
  ],
  "connections": [
    { "from": "gateway", "to": "auth", "label": "Verify" },
    { "from": "gateway", "to": "auth", "label": "Refresh" },
    { "from": "auth", "to": "gateway", "label": "Claims" },
    { "from": "auth", "to": "gateway", "label": "Revoke" },
    { "from": "gateway", "to": "orders", "label": "Create" },
    { "from": "gateway", "to": "orders", "label": "Cancel" },
    { "from": "orders", "to": "gateway", "label": "Status" },
    { "from": "orders", "to": "gateway", "label": "Events" },
    { "from": "gateway", "to": "billing", "label": "Charge" },
    { "from": "gateway", "to": "billing", "label": "Refund" },
    { "from": "billing", "to": "gateway", "label": "Receipt" },
    { "from": "gateway", "to": "inventory", "label": "Reserve" },
    { "from": "gateway", "to": "inventory", "label": "Release" },
    { "from": "inventory", "to": "gateway", "label": "Stock" },
    { "from": "gateway", "to": "notify", "label": "Email" },
    { "from": "gateway", "to": "notify", "label": "Webhook" },
    { "from": "notify", "to": "gateway", "label": "Delivery" },
    { "from": "orders", "to": "billing", "label": "Settle" }
  ]
}
```

BLOCKING: 3, SHOULD-FIX: 3, ACCEPTED-RISK: 0
