### Findings

#### 1. `flexible` omits `!flows.Any(HasPinnedFlowGeometry)`, wrongly retrying `WithStageSpace` when a flow pins `route`
- **Severity:** BLOCKING
- **Where:** [DataflowCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowCompiler.cs#L70-L88) vs upstream [dataflow-compiler.mjs](file:///C:/projects/archify/archify/renderers/dataflow/dataflow-compiler.mjs#L33-L43).
- **Concrete input:** Any failing showcase dataflow diagram with authored `row`s, no `meta.viewBox`, no `node.width`/`node.yOffset`, no `dataflow/node-*` diagnostic, and at least one flow with `"route": "straight"` (or `"vertical-channel"`, `"top-channel"`, `"bottom-channel"`), such as JSON #1 in Q6 below.
  - `PinnedFlowFields` (line 70) omits `"route"`, so `eligible` is `true`.
  - Upstream `flexible` additionally checks `!flows.some(hasPinnedFlowGeometry)` (which rejects `flow.route !== 'auto'`), so upstream skips `withStageSpace` and fails with diagnostics.
  - `DataflowCompiler.cs:88` writes `var flexible = eligible && !nodes.Any(node => node["width"].Truthy());`, omitting `&& !flows.Any(HasPinnedFlowGeometry)`, so the port enters `WithStageSpace` and emits a `data-degradation-rung="3"` SVG where upstream fails.
- **VERIFIED**

#### 2. `DataflowSvg.Wide` is evaluated after `EnsureAutoLegendFits()` widens `viewBox[0]`
- **Severity:** BLOCKING
- **Where:** [DataflowSvg.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowSvg.cs#L66-L81), [DataflowSvg.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowSvg.cs#L169-L172), [DataflowSvg.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowSvg.cs#L245-L263) vs upstream [dataflow-svg.mjs](file:///C:/projects/archify/archify/renderers/dataflow/dataflow-svg.mjs#L27), [dataflow-compiler.mjs](file:///C:/projects/archify/archify/renderers/dataflow/dataflow-compiler.mjs#L746-L751).
- **Concrete input:** Any showcase dataflow diagram where `WithLabelGutters` sets `viewBox[0] <= 1085` (`MinimumReadableSourceTextPx(width) <= 7`, e.g. a 5-stage diagram at `1061px`) and `EnsureAutoLegendFits()` widens `viewBox[0]` past `1085` to fit the legend (JSON #2 in Q6 below).
  - Upstream computes `const wide = hasLabelGutters() && minimumReadableSourceTextPx(viewBox[0]) > nodeTextFit.sublabelPreferred;` once inside `createDataflowOutput`, *before* `renderSvg()` calls `ensureAutoLegendFits()`, so `wide` is `false`.
  - The port defines `bool Wide => HasLabelGutters() && DesktopReadability.MinimumReadableSourceTextPx(viewBox[0]) > SublabelPreferred;` and reads it in `RenderNode` and `RenderFlowLabel` *after* `EnsureAutoLegendFits()` mutates `viewBox[0]`, so `Wide` flips to `true`. This changes `LabelMinimum`/`SublabelMinimum` in `RenderNode` and changes flow label font sizing (`SingleLineFontSize` uses `bold: !wide` and `FlowLabelPadding` vs `7`, and enables `SingleLineFontSize` for classified flows).
- **VERIFIED**

#### 3. `DataflowModelTests.Sorted` strips `false` booleans on `turn` that `DataflowModelRecorder` still writes
- **Severity:** SHOULD-FIX
- **Where:** [DataflowModelTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/DataflowModelTests.cs#L32-L39) vs [DataflowModelRecorder.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowModelRecorder.cs#L189-L196).
- **Concrete input:** Any document added to `dataflow-model.json` that triggers `DiagonalExchange` (`portPlan.turn`).
  - `DataflowTracks.DiagonalExchange` sets `reverse = !parallel && ...`, so at least one of `parallel`/`reverse` is always `false`.
  - `DataflowModelRecorder.cs:191` emits both `("parallel", t.Parallel)` and `("reverse", t.Reverse)` (including `false`), unlike `Approach`, `Internal`, and `SplitCorners` which pass `null` when `false`.
  - `DataflowModelTests.cs:35` strips *every* `false` boolean property from Node's fixture `plan` (including `turn.parallel` / `turn.reverse`), which will make `Assert.Equal(Js.Stringify(bypass), Js.Stringify(recorder.Compiles))` fail on any `DiagonalTurn` plan.
- **VERIFIED**

---

### Answers

1. **Plan round findings:**
   - **Finding 1 (`Shared/Geometry.cs` `LabelRect` / `LabelRectJson`):** **FIXED** — [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L75-L81), [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L1323), [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L1351-L1367), [DataflowLabels.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowLabels.cs#L233).
   - **Finding 2 (`DataflowModelRecorder.cs` four v3.5.0 changes):** **FIXED** — per-compile `CompileRecord` handle ([DataflowModelRecorder.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowModelRecorder.cs#L92-L122)), v3.5.0 `Done()` fields written before `FinishRouting()` ([DataflowModelRecorder.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowModelRecorder.cs#L106-L112), [DataflowCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowCompiler.cs#L1106)), `current = null` in `Verdict()` ([DataflowModelRecorder.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowModelRecorder.cs#L143)), and `Plan()` distinguishing `null` from empty maps with normalized key order in [DataflowModelTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/DataflowModelTests.cs#L28-L39) (see Finding 3 above for `DiagonalTurn` booleans).
   - **Finding 3 (Commit 1 layout helpers & plan/capture records):** **FIXED** — commit `497af91` includes `DataflowLayout.cs`, `DataflowPlan.cs`, `DataflowCompiler.cs` records, and `Geometry.cs` fields.
   - **Finding 4 (`flexible` beyond `eligible`):** **NOT FIXED** — [DataflowCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowCompiler.cs#L88) adds `!nodes.Any(node => node["width"].Truthy())` and [DataflowCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowCompiler.cs#L122) adds the `!dataflow/node-` guard, but line 88 omits `&& !flows.Any(HasPinnedFlowGeometry)` (Finding 1).

2. **Unreached outcomes in [conditions-unreached.txt](file:///C:/Projects/Archify.Net/docs/reviews/2027-01-01-PORT-062/conditions-unreached.txt):**
   - None of the 549 unreached outcomes differs in meaning (operator, bound, order, or falsy/null/NaN handling) from its corresponding upstream line. All verified against upstream `v3.5.0` (including null-coercion of `MaxStretch`, `SizeAt` integer/bounds checks, `OrderedLanes` empty-`edges` `int.MaxValue`/`int.MinValue` mirroring `±Infinity`, `DataflowLayout.cs:297` `is not { Lines: null }`, `Js.Trim`/`StartsWithPunctuation`, and `HasExplicitSelfLoopDetour` via `J.Coord`).

3. **`DataflowCompiler` vs `dataflow-compiler.mjs`:**
   - **Options per candidate:** Match upstream across every reachable call (`Compile()` retries with `discoverFixes: false` + `verifyBase: true` + `VerticalPairs`/`WideSplits`/`WithStageSpace`, `channelProbe.Used` alternate with `StageOnly = true`, `CompleteScene`/`FitGrid` `Refit` preserving `input` while setting `DiscoverFixes = false` and overriding `InitialPlan`/`Outside`/`WideSplits`/`WideInlet`, `CheckedRows` distinguishing `routing is null` in `TryRows(spread, ...)` and catch-spread from non-null `new()` in `Untangle`). `capture.Refit` constructs `new DataflowGeometry(ctx, dataflow, qualityProfile)` from authored `dataflow` instead of `rows`, which is equivalent because `DataflowGeometry` only reads `width` and `stage` from `dataflow.nodes`. Two unreachable option differences (`CompileNodeEdit` at [DataflowCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowCompiler.cs#L325) does not forward `VerticalPairs`; `VerifyLabelEdit` at [DataflowCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowCompiler.cs#L360) passes `measureNodeEditGeometry` instead of `false`) cannot trigger because both helpers are only created when `discover == true`, where `VerticalPairs` is `null` and `measureNodeEditGeometry` is `false`.
   - **Baselines:** Match upstream throughout (`BuildWithBypass` updates `svg`/`baseline` on each accepted option and holds `originalCrossings` across the 2 compact passes; `Consider` compares against current `baseline` and updates `(portPlan, svg, baseline)`; `FinishRoutes` captures `initial`/`detached` before channel retries and updates `baseline` across `Consider`, `FinishTerminals`, `SeparateCounterflows`, and `CaptionBypasses`; `ChooseGrid` keeps `chosen` fixed while comparing `RowBypasses.Options` and tracks `best`).
   - **Closures (`FinishRouting`, `Straighten`, `ClearTracks`, `Refit`):** `FinishRouting`, `SplitFans`, `Straighten`, and `ClearTracks` close over `Route()`'s mutable `baseline`, `portPlan` and `FinishRouting`'s `result`, so they observe every mutation made in `FinishRoutes()` (including `baseline = candidate` on `CaptionBypasses`). `capture.Refit` is created per `Attempt(plan, probe, capture)` call and closes over that call's immutable `plan`, `probe`, `capture`, `doc`, and `input`, never `Route()`'s mutating locals. Exact match to upstream.

4. **Static column spacing (`DataflowCompilation.Columns`):**
   - **Restored on every path:** Yes. [DataflowLayout.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowLayout.cs#L66-L71) pushes onto `columnStack` and pops inside `finally` in `RunColumns<T>`, and every caller (`WithLabelGutters`, `WithStageSpace`) invokes synchronous callbacks returning materialized values (no lazy iterators escape `RunColumns`).
   - **Parallel-thread safety:** Yes. `columnStack` is `[ThreadStatic]` ([DataflowLayout.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Dataflow/DataflowLayout.cs#L64)), and rendering is synchronous on a single thread with no `async`/`await` or worker threads, so concurrent renders on parallel threads have isolated stacks.

5. **Impact on other diagram types vs `a1799fe`:**
   - None. Only two files outside `src/Archify.Net.Core/Dataflow/` changed:
     - [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L75-L81), [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L113), [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L984), [Geometry.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L1323): `LabelRect.FlowLabel` defaults to `false` and is only set in `DataflowLabels.cs`, so `LabelRectJson` is unchanged for all other renderers; `ArrowheadEntry.RelationIndex` is an optional record property only read in `DataflowProposals.cs`.
     - [ReferenceRepair.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ReferenceRepair.cs#L45): nullable `RoutedRelations` property on `ReferenceLabelGeometry`, only set and read in `DataflowProposals.cs`.

6. **Ordinary dataflow diagrams expected to differ from upstream:**

   **Diagram 1 (Finding 1 — `flexible` missing `!flows.Any(HasPinnedFlowGeometry)`):** Upstream fails with `Flow "Buffer" is too short (32px; minimum 34px)`; port enters `WithStageSpace(80, 52)` and succeeds with `data-degradation-rung="3"`.
   ```json
   {
     "meta": {
       "title": "Pinned straight route retry",
       "quality_profile": "showcase"
     },
     "stages": [
       { "label": "Ingest" },
       { "label": "Store" }
     ],
     "nodes": [
       { "id": "a", "label": "Gateway", "stage": 0, "row": 0, "height": 82 },
       { "id": "b", "label": "Queue", "stage": 0, "row": 1 },
       { "id": "c", "label": "Archive", "stage": 1, "row": 1 }
     ],
     "flows": [
       { "from": "a", "to": "b", "label": "Buffer" },
       { "from": "b", "to": "c", "label": "Persist", "route": "straight" }
     ]
   }
   ```

   **Diagram 2 (Finding 2 — `DataflowSvg.Wide` evaluated after `EnsureAutoLegendFits`):** `WithLabelGutters` sets `viewBox[0] = 1061` (`<= 1085`, so upstream `wide === false`), then `EnsureAutoLegendFits` widens `viewBox[0]` past `1085` (so port `Wide === true`), changing flow label `font-size` (especially on the classified flow `"Check token"`) and node card font floors.
   ```json
   {
     "meta": {
       "title": "Legend width boundary",
       "quality_profile": "showcase",
       "legend": {
         "mode": "all",
         "entries": {
           "emphasis": { "label": "Primary synchronous transaction flow" },
           "security": { "label": "Authenticated security boundary check" },
           "dashed": { "label": "Asynchronous deferred replication path" },
           "database": { "label": "Persistent transactional storage engine" },
           "default": { "label": "Standard internal service data handoff" }
         }
       }
     },
     "stages": [
       { "label": "Edge" },
       { "label": "Auth" },
       { "label": "Core" },
       { "label": "Data" },
       { "label": "Audit" }
     ],
     "nodes": [
       { "id": "n0", "label": "Client", "sublabel": "Web app", "stage": 0, "type": "database" },
       { "id": "n1", "label": "Gate", "sublabel": "Auth service", "stage": 1 },
       { "id": "n2", "label": "Worker", "sublabel": "Order engine", "stage": 2 },
       { "id": "n3", "label": "Ledger", "sublabel": "Primary store", "stage": 3 },
       { "id": "n4", "label": "Sink", "sublabel": "Compliance log", "stage": 4 }
     ],
     "flows": [
       { "from": "n0", "to": "n1", "label": "Check token", "classification": "TLS 1.3", "variant": "security" },
       { "from": "n1", "to": "n2", "label": "Route", "variant": "emphasis" },
       { "from": "n2", "to": "n3", "label": "Write" },
       { "from": "n3", "to": "n4", "label": "Audit", "variant": "dashed" }
     ]
   }
   ```

7. **Time on a 15-node diagram:**
   - No per-candidate overhead large enough to notice on a 15-node diagram. Small recomputations that upstream memoizes or hoists (`JointLabelRouting.Segments` not WeakMap-cached; `DataflowSvg.MeasureStageHeader` scanning `nodes.Values` instead of precomputing `firstNodeYByStage`; `DataflowLabels` recomputing `cardBottom`/`tightGrid`; `DataflowCompilation` building `legendCatalog`/`changeReview`/`changeMarkers` before the `rebalance` early return; `StageRows.WithRow` `DeepClone()` only when materializing row lists outside search loops) are all small linear scans costing microseconds, while `DataflowRenderer` hoists `Utils.RenderCards` outside `VerifyRenderedSvg` and `DataflowCompiler.Verified` caches approved SVGs just as upstream does.

BLOCKING: 2, SHOULD-FIX: 1, ACCEPTED-RISK: 0.
