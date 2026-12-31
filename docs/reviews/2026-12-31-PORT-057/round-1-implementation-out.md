### Findings

No findings.

---

### Answers

1. **Plan-round findings:**
   - **Finding 1 (negative row key order in layout report):** **FIXED** — [Grid.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Grid.cs#L207-L212) (`TracksJson` orders `tracks.Entries.OrderBy(entry => entry.Key < 0)`, preserving ascending non-negative keys first and negative keys after in insertion order) and [2026-12-31-port057-architecture-grid-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port057-architecture-grid-350.md#L29-L30) updated to "keys from 0 up".
   - **Finding 2 (`textLength="0"` on narrow boundary title):** **FIXED** — [ArchitectureOutput.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs#L108-L109) now guards `is > 0 and var length`.

2. **The 24 conditions (all 24 are right by reading against upstream):**
   - **Unreachable on any `layout.mode: grid` document (or mathematically invariant):**
     - *Grid: at least four columns* ([Grid.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Grid.cs#L49-L50) vs [grid.mjs](file:///C:/projects/archify/archify/renderers/architecture/grid.mjs#L21)): never affects SVGs; observable in `--layout-json` (`layout.cols: 4` vs `2`) on any 2-column grid omitting `layout.cols`.
     - *ArchitectureReading: fixed canvas branch* ([ArchitectureReading.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureReading.cs#L27) vs [architecture-reading.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-reading.mjs#L25)): unreachable on grids (`UsesAdaptiveGrid` requires `!meta.viewBox`); reached by `layout.mode: "auto"` with a compact `meta.viewBox: [640, 400]`.
     - *TryGridRoutes / MakeRouter: `SpreadLanes`* ([ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L269) vs [architecture-compiler.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L247)): dead on all grids in both upstream and port (`spreadLanes` is only checked inside `if (repairAutomaticPorts)` at [RoutingReadability.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RoutingReadability.cs#L1159-L1163), which requires `auto`).
     - *LayeredRouting: `sideEntry`* ([LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L117) vs [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L98)): short-circuited by `scene.Grid == true` (tiers-only, PORT-059).
     - *LayeredRouting: `MinLeft` and `12` for `MinLeft`* ([LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L274), [L576](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L576) vs [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L251), [L473](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L473)): unreachable when `origin[0] >= 0` (`AxisTracks` already enforces `x >= 12`, `StepTracks` only shifts `y`, and card faces have `x >= MinLeft`).
     - *LayeredRouting: `ClearsInset(0)`* ([LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L283-L284) vs [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L260-L261)): on `grid: true`, `ClearsFrameWalls` ([L522-L533](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L522-L533)) strips any path with `0 <= inset < 16` in pass 2 anyway (exists primarily for `grid: false` tiers).
     - *LayeredRouting: staggered straight shaft* ([LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L333-L339) vs [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L306-L312)): distinct grid columns never overlap in X, so `Outside` ([L243](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L243)) always rejects it (tiers-only).
     - *LayeredRouting: cycle peer track & diagonal shared-frame peer track* ([LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L361-L367), [L488-L502](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L488-L502) vs [layered-routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L333-L339), [L424-L439](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L424-L439)): both place tracks at `OuterGap = 24`, which is `< BypassClearance (25)` on `grid: true` and always rejected by `Offer` ([L262](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L262)) / `ClearsFrameWalls` (tiers-only where `BypassClearance = 16`).
     - *RouteExchange: crossing-test early return* ([RouteExchange.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L44), [L50](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L50) vs [route-exchange.mjs](file:///C:/projects/archify/archify/renderers/architecture/route-exchange.mjs#L18), [L23](file:///C:/projects/archify/archify/renderers/architecture/route-exchange.mjs#L23)): pure bounding-box fast path; invariant under toggling.
     - *RouteExchange: clash-free (`""`) route returned first, 5 replacements per shift, 240 retry cap, 3 alternatives from depth 2, budget stop* ([RouteExchange.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L91), [L222](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L222), [L248](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L248), [L262](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L262), [L264](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L264) vs [route-exchange.mjs](file:///C:/projects/archify/archify/renderers/architecture/route-exchange.mjs#L78), [L158](file:///C:/projects/archify/archify/renderers/architecture/route-exchange.mjs#L158), [L176](file:///C:/projects/archify/archify/renderers/architecture/route-exchange.mjs#L176), [L187-L188](file:///C:/projects/archify/archify/renderers/architecture/route-exchange.mjs#L187-L188)): all match upstream (note `L91` keys on `""` = zero clashes, not unlabelled); each requires extreme contention (>= 8 crossings on a free route, >= 6 shiftable peers, or deep backtracking >= 240 retries / depth >= 2) not reached by ordinary grids.
     - *TryGridRoutes: > 64 relationships* ([ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L184)), *no `FinishFrameTitles` with change marks* ([L191](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L191)), *Output: frame-title leading cap* ([ArchitectureOutput.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs#L103) — needs 2-line `WrappedTitle` at `font >= 11`, e.g., a 6-col wide grid with a `pad: 36` frame whose top and bottom rails are both crossed), *LayeredRouting: `ClearOfCorners`* ([LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L76)), and *overloaded card* ([L553](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L553) — 17-edge hub on a >= 220px card with a frame + labeled diagonals so `elbowPorts` exceeds 16 ports): all match upstream.
   - **Small ordinary JSON documents that directly change output for three of the remaining conditions:**
     - **Condition 1 (`GridMeasures`: no break before space — French `" !"`):**
       ```json
       {
         "schema_version": 1, "diagram_type": "architecture",
         "meta": { "title": "Space before punctuation", "output": "t.html" },
         "layout": { "mode": "grid" },
         "components": [
           { "id": "a", "type": "frontend", "label": "Client", "row": 0, "col": 0 },
           { "id": "b", "type": "backend", "label": "API", "row": 0, "col": 1 }
         ],
         "connections": [
           { "from": "a", "to": "b", "label": "Authentification !" }
         ]
       }
       ```
     - **Condition 11 (`LayeredRouting`: `bounds.Top < scene.MinTop` via `StepTracks` at `y = 9 < 12`):**
       ```json
       {
         "schema_version": 1, "diagram_type": "architecture",
         "meta": { "title": "Top scene limit", "output": "t.html" },
         "layout": { "mode": "grid", "origin": [40, 60] },
         "components": [
           { "id": "a", "type": "frontend", "label": "A", "row": 0, "col": 0 },
           { "id": "m", "type": "backend", "label": "M", "row": 0, "col": 1 },
           { "id": "b", "type": "database", "label": "B", "row": 0, "col": 2 }
         ],
         "boundaries": [
           { "kind": "security-group", "label": "Core", "wraps": ["a", "m", "b"] }
         ],
         "connections": [
           { "from": "a", "to": "b" }
         ]
       }
       ```
     - **Condition 18 (`LayeredRouting`: `space * 2 > frame.Width` title track shifting `a -> b` from center to quarter port):**
       ```json
       {
         "schema_version": 1, "diagram_type": "architecture",
         "meta": { "title": "Narrow frame title track", "output": "t.html" },
         "layout": { "mode": "grid" },
         "components": [
           { "id": "a", "type": "frontend", "label": "Web", "row": 0, "col": 0 },
           { "id": "b", "type": "backend", "label": "API", "row": 1, "col": 0 }
         ],
         "boundaries": [
           { "kind": "security-group", "label": "Auth Service", "wraps": ["b"] }
         ],
         "connections": [
           { "from": "a", "to": "b" }
         ]
       }
       ```

3. **`TryGridRoutes` refusal and success:**
   - **After refusal:** Yes, exact upstream state. `router` is created beforehand with `SpaciousLabels`, `ReadablePorts`, `SpreadLanes` set for `adaptiveGrid`; `gridRoutes` stays `null`; `rawBoundaries` and `components`/`connections` are never mutated (`ResolveBoundaryTitles` clones frames and allocates fresh `BoundaryTitle`s, so `FinishFrameTitles` only touches the discarded trial scene); `ValidatesCandidateScene` isolates diagnostics via `ctx.Diagnostics.WithIsolatedRecording`; and `remainingPlacementRoutes` / `routed*Candidates` are untouched.
   - **After success:** Upstream skips `refinePlacement`, `canFold`, post-refine `finishFrameTitles`, `inDeclarationOrder`, `chooseArchitecture`, and `tryFrameChannel`, and still runs: writing `composition.boxes` back to `components`, re-centering `rect.ly = rect.y + rect.height / 2 + 3` for multi-line labels, populating `labelBoxes`, `validateWithRepairs` (`validateArchitecture` + `renderSvg` with `readingFonts`/`readingCard` + `renderLegend`), `architectureRouteAdvisories`, and `buildLayoutReport`. The port runs the exact same post-`TryGridRoutes` sequence ([ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L167-L177), [ArchitectureRenderer.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureRenderer.cs#L9-L16)) with every post-constructor read going through `Routes`.

4. **Authored positions / fixed grids vs HEAD:**
   - No divergence from upstream. Against HEAD, only two intentional v3.5.0 changes apply, both matching upstream: (a) a fixed grid omitting `layout.cols` with a cell at `col >= 4` now infers `cols` up to 12 ([Grid.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Grid.cs#L67-L73)); (b) a `layout.mode: "auto"` diagram with authored `pos` now applies `ArchitectureReading` fonts ([ArchitectureOutput.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs#L53-L57)). Free-placement diagrams and fixed grids with `cols` set (or `col < 4`) are unchanged from HEAD.

5. **ERD and class impact:**
   - None. The only edits to shared files are visibility modifiers (`TextFit.ZeroWidthOrMark` and `Utils.IsFullwidth` made `internal`) and an optional `LabelRect? Station = null` parameter on `RoutedPath` ([Routing.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L28)), which `Router` never sets so ERD and class always observe `null`.

6. **Cross-document independence:**
   - Yes. All new/modified static members are immutable constants (`ArchitectureReading.AreaWidth/AreaHeight`, `GridMeasures.StationGaps/GridStationGaps`, `Grid.DefaultOrigin` which is copied via `[.. DefaultOrigin]` at [Grid.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Grid.cs#L100), `JsMath.CbrtP0..P4`). All mutable state (`gridRoutes`, `labelBoxes`, `ctx.Diagnostics` and `WithIsolatedRecording`) is per-render instance, and `Icu.WordBreaks` opens/closes its own iterator per call.

7. **Search performance on 40 cards / 64 relationships:**
   - No asymptotic regression vs Node (no unmaterialized repeated LINQ queries, no list rebuilt inside an inner loop that Node builds outside, no sort per comparison). Minor constant-factor gen0 closure/enumerator allocations exist in the hottest inner loops — [RouteExchange.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L68) (`other.Segments.Any` in `Blocked`), [L120](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L120) (`string.Join('-', clashes.Select(...))` in `TrySlots` even when `clashes.Count == 0`), [L168](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RouteExchange.cs#L168) (`peers.Any` in `Options`), and [LayeredRouting.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L70-L71) (`scene.Cards.Any` / `scene.Borders.Any` in `Stations.TryAt`) — but these add milliseconds, not a blowout.

8. **Schema-valid edge values:**
   - **Text in Chinese or Japanese** can differ from Node in `GridMeasures.CaptionLines` ([GridMeasures.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/GridMeasures.cs#L70)), which calls `Js.WordBreaks` instead of Node 24's `Intl.Segmenter('zh', { granularity: 'word' })`: this is the existing documented deviation **WB-001** ([deviations.md](file:///C:/Projects/Archify.Net/docs/deviations.md#L16)) — off Windows (no `icu.dll`), CJK runs split per grapheme rather than by dictionary, and on Windows `icu.dll` is ICU 72.1 (`ubrk_open(..., "", ...)`) vs Node 24's ICU 77.1, so a long Chinese or Japanese caption containing a word whose dictionary boundary changed between ICU 72.1 and 77.1 breaks at another offset.
   - All other listed values match Node (note: a component without `label` is rejected by `architecture.schema.json`; `""`, `"   "`, `cols: 1`, `gapX/Y: 0`, duplicate equal edges, self-loops, an all-enclosing boundary, and two boundaries with identical `wraps` all behave identically to Node).

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 0
