### Findings

#### 1. C4 (`tree`) depends on C3 (`native-output-check`), not only C2
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L95), [L110](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L110); upstream [render-tree.mjs](upstream-clone/v350/archify/renderers/tree/render-tree.mjs#L9), [L43-L46](upstream-clone/v350/archify/renderers/tree/render-tree.mjs#L43-L46), [L531-L557](upstream-clone/v350/archify/renderers/tree/render-tree.mjs#L531-L557)
- **concrete case:** The chain marks C4 as `Needs: C2` ("C4 needs only C2"). While `composition-choice.mjs` in `chooseTreeLayout` (`render-tree.mjs:949-967`) is indeed behind `ARCHIFY_AUTOMATIC_REFLOW === '1'` (Decision 7), `balancedLeafStacks()` (`render-tree.mjs:531-557`) is **not** behind that switch: it runs for any showcase downward tree without `meta.viewBox` or non-direction layout keys whose projected height exceeds desktop viewport minus chrome and whose lowest node is in a leaf stack of `>= 6` leaves. At line 547 it calls `checkTree(...)` → `checkRenderOutputHtml` (`native-output-check.mjs`, ported in C3). Porting C4 before C3 runs `balancedLeafStacks` against the v3.3.5 checker, which can accept or reject split-stack candidates differently from v3.5.0.
- **fix:** Change C4's `Needs` from `C2` to `C3` and update line 110 accordingly.
- **VERIFIED**

#### 2. C8 (adaptive grid and `auto` below showcase) calls modules deferred to C9
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L99-L100); upstream [architecture-compiler.mjs](upstream-clone/v350/archify/renderers/architecture/architecture-compiler.mjs#L365-L391), [L425](upstream-clone/v350/archify/renderers/architecture/architecture-compiler.mjs#L425), [architecture-output.mjs](upstream-clone/v350/archify/renderers/architecture/architecture-output.mjs#L83-L85), [L358](upstream-clone/v350/archify/renderers/architecture/architecture-output.mjs#L358), [architecture-placement.mjs](upstream-clone/v350/archify/renderers/architecture/architecture-placement.mjs#L199-L215), [L289-L320](upstream-clone/v350/archify/renderers/architecture/architecture-placement.mjs#L289-L320)
- **concrete case:** C8 ("Architecture adaptive grid, and `auto` below showcase") reaches code assigned to C9 ("Architecture `auto` at showcase: planners, chooser, frame passes"):
  1. Adaptive grid (`tryGridRoutes()`, `architecture-compiler.mjs:365-379`) calls `routeLayers(...)` in `layered-routing.mjs` (which imports `layered-text.mjs` and `route-exchange.mjs`).
  2. `architecture-output.mjs:83-85,358` calls `readingFonts` and `readingCard` (`architecture-reading.mjs`) whenever `auto || grid?.columns` — i.e., for both adaptive grids and `auto` below showcase.
  3. `tryHubTrunks()` (`architecture-compiler.mjs:381-391,425`) has no `qualityProfile === 'showcase'` gate and runs for `auto` below showcase, calling `hub-trunks.mjs`.
  4. `chooseAutomaticPlacement()` (`architecture-placement.mjs:264-322`) runs for `auto` below showcase and invokes `fitFrameBands` → `frameBandPlacements`/`improvesFrameBands` (`banded-frames.mjs`; only `stackFrames` at `:210` is gated on `showcase`), `sharedHubPlacement`/`frameAttachmentLanes`/`frameReturnPlacements` (`frame-attachment-lanes.mjs`), and `frameSpinePlacement` (`frame-spine.mjs`).
  (C7 itself is clean: authored-position inputs hit early returns before `layered-*`, `architecture-reading`, and `grid-metrics`.)
- **fix:** Re-split C8 and C9 along the actual call boundary: include `layered-routing`, `layered-text`, `route-exchange`, `architecture-reading`, `hub-trunks`, `banded-frames`, `frame-attachment-lanes`, and `frame-spine` in C8 (or move `auto` below showcase into C9 and keep C8 to adaptive grid + `layered-routing`/`layered-text`/`route-exchange`/`architecture-reading`).
- **VERIFIED**

#### 3. C13 (workflow default path) calls `semantic-placement`, `workflow-rescue`, and `lane-channels` deferred to C14
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L104-L105); upstream [workflow-compiler.mjs](upstream-clone/v350/archify/renderers/workflow/workflow-compiler.mjs#L371-L376), [L1522](upstream-clone/v350/archify/renderers/workflow/workflow-compiler.mjs#L1522), [L1670-L1688](upstream-clone/v350/archify/renderers/workflow/workflow-compiler.mjs#L1670-L1688), [semantic-placement.mjs](upstream-clone/v350/archify/renderers/workflow/semantic-placement.mjs#L1110-L1120)
- **concrete case:** `compileWorkflowWithFeedback` routes every non-`auto` workflow (`layout.mode !== 'auto'`) to `compileRanked`. When the initial compile fails (`!original.ok`), `compileRanked` (`workflow-compiler.mjs:1670-1688`) calls:
  - `canFoldWorkflow(input)` (`semantic-placement.mjs:1110-1120`, which explicitly accepts non-`auto` workflows at `:1119`),
  - `layoutFeedback: { rescue: true }` → `rescueLayout` (`workflow-rescue.mjs` → `lane-channels.mjs`) on showcase `workflow/solver-budget-exhausted`, and
  - `layoutFeedback: { channels: true }` → `laneChannels` (`lane-channels.mjs`) on `workflow/solver-budget-exhausted` or `composition/ambiguous-corridor` (when there are no groups, phases, or self-loops).
  In addition, `workflow-return-fan.mjs` (`tryReturnFans`, `workflow-compiler.mjs:1272,1303,1356`) runs on the default path and is omitted from both C13 and C14.
- **fix:** Move `canFoldWorkflow`, `lane-channels`, `workflow-rescue`, and `workflow-return-fan` into C13 (leaving `semanticWorkflow` ranker, `workflow-choice`, `workflow-order`, `phases[].nodeIds`, and the `layout.mode: auto` multi-plan loop in C14).
- **VERIFIED**

#### 4. Decision 7 wrongly leaves out dataflow track growth, which is reachable without `ARCHIFY_AUTOMATIC_REFLOW`
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L38-L42), [L68-L69](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L68-L69); upstream [dataflow-compiler.mjs](upstream-clone/v350/archify/renderers/dataflow/dataflow-compiler.mjs#L33-L44), [L82-L92](upstream-clone/v350/archify/renderers/dataflow/dataflow-compiler.mjs#L82-L92)
- **concrete case:** Decision 7 claims "dataflow track growth" runs *only* under `ARCHIFY_AUTOMATIC_REFLOW`, and line 68 claims everything Decision 7 leaves out is behind the switch. In `dataflow-compiler.mjs:41-44`, `flexible = (allowGrowth || eligible) && qualityProfile === 'showcase' && ...`, where `eligible` (`:33-38`) is true **without** `ARCHIFY_AUTOMATIC_REFLOW` for any unpinned showcase dataflow that has positioned rows (`nodes.some(node => node.row !== undefined)`). When such a diagram fails with a non-`dataflow/node-*` layout error, lines 82-92 retry with `withStageSpace(dataflow, { gutter: 48, rowGap: 0 })` and `{ gutter: 80, rowGap: 3 * layout.labelH + 4 }`. Omitting that retry breaks parity on ordinary showcase positioned-row dataflows. (Every other item Decision 7 leaves out — sequence `reflow`, lifecycle `serpentine` and `leader-captions`, tree outline comparison, ERD transposed/stacked/folded grid and `erd-layout.mjs:200` header growth, and `ARCHIFY_CLASS_REPLAY` — was verified to be strictly gated on the env switches.)
- **fix:** Amend Decision 7 to port `dataflow-compiler.mjs:82-92`'s `withStageSpace` retry for `eligible` showcase dataflows (non-`dataflow/node-*` failures), leaving out only the `allowGrowth`-only branches, `reflowLabels` (`:643`), and `render-dataflow.mjs:30`'s `automatic` stage-space comparison.
- **VERIFIED**

#### 5. C1 Task 1 Step 5 cannot make `SoftwareNoticesTests` green before Task 5 re-mints fixtures
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L172); port [SoftwareNoticesTests.cs](tests/Archify.Net.Core.Tests/SoftwareNoticesTests.cs#L16-L25)
- **concrete case:** Task 1 Step 2 replaces `upstream/THIRD_PARTY_NOTICES.md` with v3.5.0's changed file, and Step 5 asserts "`SoftwareNoticesTests` green." However, `SoftwareNoticesTests.Script_equals_upstreams_bytes` (`SoftwareNoticesTests.cs:16-25`) compares `upstream/THIRD_PARTY_NOTICES.md`'s compiled notice script byte length and SHA-256 against `tests/fixtures/js/software-notices.json`, which still holds v3.3.5's hash until Task 5 re-mints fixtures. So `SoftwareNoticesTests` is guaranteed to fail at Task 1 Step 5. (Note: re-copying `upstream/` does **not** break the build before Task 2 — `Archify.Net.Core.csproj` globs `locales/*.json` and `examples/*.json` cleanly without MSBuild culture collisions, `TemplateWriter.cs`'s existing anchors still match v3.5.0 `template.html`, and none of the v3.5.0 notice files contain `$`.)
- **fix:** At Task 1 Step 5, require only the non-fixture facts (`Notice_files_hold_no_dollar_sign`, `Script_round_trips_and_cannot_close_its_element`, `A_rendered_diagram_carries_the_script_once_before_head_end`) to pass, and check `Script_equals_upstreams_bytes` after Task 5 re-mints `tests/fixtures/js/software-notices.json`.
- **VERIFIED**

#### 6. C16 omits `explainer/diagrams.mjs` changes that `parse.mjs` and `validate.mjs` depend on
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L107-L108); upstream [diagrams.mjs](upstream-clone/v350/archify/explainer/diagrams.mjs#L270-L272), [L1124-L1135](upstream-clone/v350/archify/explainer/diagrams.mjs#L1124-L1135)
- **concrete case:** `explainer/parse.mjs` and `explainer/validate.mjs` (both in C16) import `compileExplainerDiagram` from `explainer/diagrams.mjs`, which is not listed in C16 or C17. In v3.5.0, `diagrams.mjs:271` changes workflow shorthand `labelWidth` from `2 * (SEMANTIC_SIGIL_FOOTPRINT + 2)` to `CARD_TEXT_INSET`, and lines 1124-1135 remove `GROUP_LENS` (`viewer.lens.*` injection). Deferring `diagrams.mjs` to C17 leaves C16's shorthand parse/validate rows red.
- **fix:** Include the shorthand/spec changes of `explainer/diagrams.mjs` (`ExplainerShorthand.cs`) in C16.
- **VERIFIED**

#### 7. Decision 8 misses Windows Edge fallback and leaves Chrome unhidden in `capture-cli-fixtures.mjs` and `explainer-seeds/run.mjs`
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L43-L45), [L198-L200](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L198-L200); upstream [visual-check-browser.mjs](upstream-clone/v350/archify/bin/visual-check-browser.mjs#L55-L92), [runtime.mjs](upstream-clone/v350/archify/bin/cli/runtime.mjs#L306-L318); port [capture-cli-fixtures.mjs](tools/capture-cli-fixtures.mjs#L44-L53), [L125](tools/capture-cli-fixtures.mjs#L125), [L1305](tools/capture-cli-fixtures.mjs#L1305), [run.mjs](tools/explainer-seeds/run.mjs#L1-L55)
- **concrete case:** Verified that nothing except `render-tree.mjs:983` (`glyph-fit.mjs`) launches a browser during `render` or `validate`, and when `findChrome` returns `null`, `compileForDelivery` returns the exact first result or diagnostic. However:
  1. On Windows, `findChrome` falls back to Microsoft Edge (`msedge.exe`, `visual-check-browser.mjs:85-92`), so a machine "without Chrome" still launches Edge unless Edge is absent or `ARCHIFY_CHROME` points to a missing path.
  2. `capture-cli-fixtures.mjs:44-45,125,139,1424` strips `ARCHIFY_*` from its default `env` (leaving `ARCHIFY_CHROME` unset rather than `noChrome`), and `tools/explainer-seeds/run.mjs` inherits `process.env` when `prepareExplainerDiagrams` runs `render-tree.mjs`. On a Windows machine with Chrome or Edge, CLI and explainer renders of an overflowing CJK showcase tree will still invoke the browser. (Also note `finalize-chromium` at `capture-cli-fixtures.mjs:1305` passes `chromeEnv`, and `runtime.mjs:306-318` forwards `ARCHIFY_CHROME` to `render-tree.mjs`.)
- **fix:** Clarify Decision 8 ("without Chrome/Chromium or Edge") and in C1 Task 4 Step 3 set `ARCHIFY_CHROME` to a missing path in `capture-fixtures.mjs`, in `capture-cli-fixtures.mjs`'s default `env` (keeping `chromeEnv` only for browser-gate captures), and in `tools/explainer-seeds/run.mjs`.
- **VERIFIED**

#### 8. Missing work and untracked file deltas across `bin/visual-check-*`, `examples/locales/`, `recipes/scenarios.json`, and split shared modules
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L93-L94), [L106](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L106), [L158-L167](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L158-L167), [L192-L193](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L192-L193), [L205](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L205); upstream [visual-check-browser.mjs](upstream-clone/v350/archify/bin/visual-check-browser.mjs#L911-L948), [visual-check-run.mjs](upstream-clone/v350/archify/bin/visual-check-run.mjs#L222-L235), [scenarios.mjs](upstream-clone/v350/archify/recipes/scenarios.mjs#L409-L416), [diagram-markup.mjs](upstream-clone/v350/archify/shared/diagram-markup.mjs#L1)
- **concrete case:** Auditing all changed files in `v3.3.5..v3.5.0` under `archify/` (outside `story`, `pr`, `modules/code-analysis/extract`, `test`; `delta/architecture-delta.mjs` is already excluded with `compare`, `migrations/` is unchanged, `shared/github-artifacts.mjs` and `shared/markdown.mjs` are `pr/`-only, and `renderers/core/index.mjs` is a re-export barrel) shows four gaps in the plan:
  1. Native browser gate changes (`visual-check-browser.mjs:911-948` `metrics.js` rewrite for `.cards` / `notesBelowFold`, and `visual-check-run.mjs:222-235` dual-page probing) are not assigned to C15 (C1 Task 3 Step 2 only mentions C17 for gate-script callers).
  2. `examples/locales/` deletes `fr.partial.json`, moves `ja.json` to `locales/ja.json`, and updates `de.json`, `fr.json`, `it.json`, `pt.json`; C1 Task 1 Step 2 omits `examples/locales/`, so copying without pruning leaves stale files in `upstream/examples/locales/`.
  3. `recipes/scenarios.mjs` changed (updated layout-repair guidance), so `capture-cli-fixtures.mjs` updates `upstream/recipes/scenarios.json` in Task 5, but `upstream/recipes/scenarios.json` is missing from Task 5's `Files:` list.
  4. Changed/new shared modules `shared/diagram-markup.mjs` (used by `native-output-check` and `explainer/check`), `change-marks.mjs`, `svg-semantics.mjs`, and `brand-marks.mjs`/`brand-marks-lookup.mjs` are not named in C2 or C3.
- **fix:** Add `examples/locales/` to C1 Task 1 Step 2, `upstream/recipes/scenarios.json` to Task 5's `Files:`, native browser-gate checks to C15, and the omitted shared modules to C2/C3.
- **VERIFIED**

#### 9. C1 Task 2 omits `Archify.cs`, so `meta.return` is never passed during `ArchifyNet.Render`
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L176-L188); port [Archify.cs](src/Archify.Net.Core/Archify.cs#L83-L89), [DiagramLoader.cs](src/Archify.Net.Core/Shared/DiagramLoader.cs#L118)
- **concrete case:** Task 2 adds `ReturnLink? returnLink = null` to `TemplateWriter.Apply` and names `TemplateWriter.cs`, `DiagramLoader.cs` ("and the port of `diagram-semantics.mjs`", which is already inside `DiagramLoader.cs`), `Doctor.cs:31`, and `I18nTests.cs:7`, but omits `src/Archify.Net.Core/Archify.cs`. Because `ArchifyNet.RenderDiagramHtml` (`Archify.cs:83-89`) is the production caller of `TemplateWriter.Apply`, leaving it out means `meta.return` is stripped on every real render despite Task 2's unit tests passing.
- **fix:** Add `src/Archify.Net.Core/Archify.cs` to Task 2's file list and pass `returnLink: DiagramLoader.NormalizeReturnLink(meta["return"])` from `RenderDiagramHtml` (and call `ValidateReturnLink` in `DiagramLoader.Load`).
- **VERIFIED**

#### 10. Mixing Code Analysis (v3.3.5) with Core/CLI (v3.5.0) breaks `--ir` Code Analysis replay and serve tests from C1 through C19
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L109-L111), [L224-L228](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L224-L228); port [Prepare.cs](src/Archify.Net.CodeAnalysis/Page/Prepare.cs#L145-L169), [CodeAnalysisReplayTests.cs](tests/Archify.Net.Cli.Tests/CodeAnalysisReplayTests.cs#L127-L134), [CodeAnalysisServeTests.cs](tests/Archify.Net.Cli.Tests/CodeAnalysisServeTests.cs#L40-L49)
- **concrete case:** `Prepare.Deliver` runs `archify deliver architecture` in process when `--ir` is passed, which uses the v3.5.0 `upstream/assets/template.html` (from C1) and v3.5.0 architecture SVG (from C2/C7–C9), while `tests/fixtures/code-analysis/` goldens stay at v3.3.5 until C18/C19. Both `CodeAnalysisReplayTests.Packed` (`:127,134`) and `CodeAnalysisServeTests.PackedResponse` (`:47`) compare SHA-256 digests of `architecture.html` (`<SHA256:...>`) and the outer page (`<PAGE:...>`) against v3.3.5 goldens. Every `--ir` prepare/serve test therefore breaks starting at C1 and cannot turn green until C19 (after C9 + C18 re-mint). Meanwhile `Overlay.Build` (`Overlay.cs:22`) still finds `class="toolbar"` in v3.5.0 `template.html`, `Check.cs:97` accepts v3.5.0's additive `architecture.schema.json`, and `GitRunner` callers (`CSharpAdapter.cs:150`, `Prepare.cs:148`, `SourceChanges.cs:105`) remain compatible with C3's hardening.
- **fix:** Document this mixed-version breakage in the plan and in C1 Task 6 so `--ir` Code Analysis failures are mapped to C19 instead of halting Task 6 as *unexplained*.
- **VERIFIED**

#### 11. Security table omits `f8d912396`'s `homePrefix`/`isWithinHome` path-escape fix for `ExplainerRender.PortableBundle`
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L113-L125); upstream commit `f8d912396` (`archify/explainer/render.mjs:271-299`); port [ExplainerRender.cs](src/Archify.Net.Core/Explainer/ExplainerRender.cs#L614-L635)
- **concrete case:** All 7 existing rows in the security table accurately match the port's code (`GitRunner.cs`, `RepositoryEvidence.cs:349`, `ExplainerSources.cs:358,393`, `ExplainerRender.ScopeNativeCss`, `ExternalImport.cs:111,117`, `Serve.cs:47`, `CodeAnalysisCommand.cs:104`). However, commit `f8d912396` also fixed `homePrefix` and `isWithinHome` in `explainer/render.mjs:283-299` (case-insensitive `/Users/` and `/home/` matching and case-insensitive Windows path comparison so `portableBundle` does not emit relative paths escaping into another user's home directory). `ExplainerRender.PortableBundle` (`ExplainerRender.cs:614-635`) currently has no `HomePrefix`/`IsWithinHome` guard at all. (The remaining security hunks in `f8d912396` — `Object.hasOwn` in `eslint.mjs`, `try { new URL(...) }` in `serve.mjs`, and `node -e` base64 `<id>` quoting in `task-command.mjs` — do not apply to the port's `JsonObject`, `HttpListener`, or `TaskCommand.cs` under PORT-040 decision 4.)
- **fix:** Add a row to the security table for `ExplainerRender.PortableBundle` (`homePrefix`/`isWithinHome` case-insensitive guard) assigned to C17.
- **VERIFIED**

#### 12. C1 Task 5 lacks seeds for several changed v3.5.0 paths, leaving the "red list as only work list" assumption unproved for them
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L12), [L146](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L146), [L205-L218](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L205-L218); upstream [render-tree.mjs](upstream-clone/v350/archify/renderers/tree/render-tree.mjs#L531-L557), [finalize.mjs](upstream-clone/v350/archify/bin/finalize.mjs#L672-L787), [charts.mjs](upstream-clone/v350/archify/explainer/charts.mjs#L38-L540)
- **concrete case:** The plan rests on the red list being the work list, yet Task 5 adds no seeds for:
  - `guide --draft <type>` and `text-budgets` (C15, in `capture-cli-fixtures.mjs`),
  - `largestWaterfallGap` and `gridReleaseAdvice` finalize hints (`bin/finalize.mjs:672-787`, C15),
  - `render-tree.mjs:531-557` (`balancedLeafStacks`, C4 — Task 5 only seeds an overflowing Han tree),
  - `dataflow-compiler.mjs:82-92` (`withStageSpace` track-growth retry on an `eligible` showcase dataflow — see Finding 4),
  - `explainer/charts.mjs` rebuilt/rotated xychart x-axis labels (+500 lines in C16 — Task 5 adds no explainer chart seeds).
  Without seeds for these paths, they will not appear on the red list and could be silently missed or only half-verified.
- **fix:** Add coverage-probed seeds for these five paths in C1 Task 5 (in `v350-seeds`, `capture-cli-fixtures.mjs`, and `explainer-seeds`), or mark them as explicit per-card test requirements outside the red list.
- **VERIFIED**

#### 13. PERF-003 rework assumption has no test yet for `pitch = 16` or `portProbe`
- **severity:** ACCEPTED-RISK
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L76), [L149-L150](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L149-L150); upstream [workflow-routing.mjs](upstream-clone/v350/archify/renderers/workflow/workflow-routing.mjs#L892-L922); port [WorkflowCompilation.Routing.cs](src/Archify.Net.Core/Workflow/WorkflowCompilation.Routing.cs#L1132-L1169)
- **concrete case:** The monotonicity argument for `NextProbeOffset` still holds under v3.5.0's loop (`offset += pitch`, inner `offset == 0` try, and two O(1) post-loop tries including `portProbe` at `limit`) **provided** `NextProbeOffset` is parameterized on `pitch` (12 or 16) rather than hardcoded to `12` and `offset == 0` always runs. Existing `WorkflowProbeTests` only prove `pitch = 12`; no test exists yet for `parallelTracks` (`pitch = 16`) or `portProbe` at `limit` on wide nodes (`1e25`/`1e30`).
- **fix:** Add `pitch = 16` and `portProbe` cases to `WorkflowProbeTests` in C13's plan.
- **VERIFIED**

#### 14. Browser-category tests are skipped in C1 Task 6 even though Task 3 updates `metrics.js` and `measure-public-html.js`
- **severity:** ACCEPTED-RISK
- **file and line:** [2026-12-31-port049-upstream-350.md](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L192-L195), [L223-L228](docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L223-L228)
- **concrete case:** C1 Task 3 updates `upstream/viewer-gate/metrics.js` (`+8/-2`) and `upstream/explainer-gate/measure-public-html.js`, while Task 6 runs without the `Browser` category. Any contract drift in `BrowserCommandTests` or `ExplainerBrowserTests` caused by the updated scripts will not be recorded in `red-list.md` until the Browser suite is run in C15/C17.
- **fix:** Accept for C1 (per Martin's rule on Browser runs) and explicitly schedule a Browser-category run in C15 and C17.
- **VERIFIED**

---

### Assumptions & Proof Check (Question 9 summary)

| Plan assumption | Status / proof |
|---|---|
| `v3.5.0` resolves to `e34325a0509413d9e69b4c7a51ad7d79e6f28ab8` | Proved by C1 Task 1 Step 1 (`git rev-parse HEAD`). |
| `LICENSE`, `NOTICE`, `LICENSE-MIT`, `generated-brand-marks.json` unchanged; 20 HTML goldens keep their names | **Verified** against `v335..v350` diff; also checked by Task 1 Step 2 stop-and-report. |
| Named C1 anchors (`Doctor.cs:31`, `I18nTests.cs:7`, `diagram-semantics.mjs:135-160`, `utils.mjs:255-270`, `capture-gate-scripts.mjs` `(javascript=true)`, `capture-fixtures.mjs:780-781`, `:921` 4/10, `:3012-3040`, plus `archrouter`/`wfcov`/`joint-capture`/`wm`/`fixes.mjs`) | **Verified** against `v350` and port files — all line numbers and match counts are accurate. |
| Excluded commands (Decision 4) are not depended on by any ported command | **Verified** via `v350` import graph (only `bin/cli/text-budgets.mjs` is shared, and it is in C15). |
| Double-capture determinism (`tests/` hashes equal) | Proved directly by C1 Task 5 Step 2. |
| No import cycle in `v3.5.0`; card order matches call graph | **Disproved** for C4→C3, C8→C9, C13→C14 (Findings 1–3; also C16 `diagrams.mjs`, Finding 6). |
| Everything Decision 7 omits is behind `ARCHIFY_AUTOMATIC_REFLOW` / `ARCHIFY_CLASS_REPLAY` | **Disproved** for dataflow track growth (Finding 4); verified for the other 5 items. |
| Nothing except tree launches a browser during `render`/`validate`; port equals upstream without Chrome | Tree-only **verified**; Windows Edge fallback & CLI/explainer capture envs need fixing (Finding 7). |
| Red list + Task 5 seeds cover all changed v3.5.0 behavior | **No proof**; 5 concrete changed paths have no Task 5 seed (Finding 12). |
| PERF-003 `NextProbeOffset` invariant holds under v3.5.0 loop | Holds mathematically with `pitch` parameter; **no test yet** for `pitch = 16` / `portProbe` (Finding 13). |
| Code Analysis `defaults.json` digest filter preserves existing baselines | Proved in C18 by `CodeAnalysisFoundationTests` / `CodeAnalysisReplayTests`. |

BLOCKING: 5, SHOULD-FIX: 7, ACCEPTED-RISK: 2
