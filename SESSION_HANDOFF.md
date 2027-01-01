# Session handoff — Archify.Net

Updated 2026-10-25: PORT-008, PORT-009 (the explainer type), TRANS-001 (English showcase drafts), CARD-2529 (patched explainer receipt/sidecar input path), PORT-012 (`#2396`, all PORT-008 deferred test/tooling/code minors and parked items) and PORT-013 cherry-picks (P2, P13) are merged and pushed on `master` (`1028558`).

Updated 2026-12-02: PORT-013 (`39b13e6`) is done and on `master`; see its section below.

Updated 2026-11-26: PERF-003 (`7fd83fe`, `d603770`) and UPSTREAM-002 (`349c5a7`) are done and on `master`; see their sections below.

Updated 2026-12-17: **the re-pin to upstream archify v3.3.5 is closed** (PORT-014, PORT-020 to PORT-034; C15 is
PORT-033) and `repin-335` is merged into `master`.

Updated 2026-12-17 (later): **PORT-017 is planned as a chain** on branch `code-analysis` (cut from `master` `12be031`).

Updated 2026-12-18: **PORT-040 (C1) is built, reviewed and pushed** on `code-analysis` (`3d0d7e7`); card in Review.

Updated 2026-12-19: **PORT-041 (C2) is built, reviewed and pushed** on `code-analysis` (`f665b91`).

Updated 2026-12-19 (later): **TZ-001** (`07a8dc3`) and **DIST-001** (`7fbe936`) are built and pushed, also on `code-analysis`.

Updated 2026-12-19 (evening): **PORT-042 (C3, `prepare` and the analysis page)** is built, reviewed and pushed on `code-analysis`.

Updated 2026-12-19 (night): **PORT-043 (C4, C# repositories)** is built, reviewed and pushed on `code-analysis`.

Updated 2026-12-19 (night): **PORT-044 (C5) closes the Code Analysis chain**; `code-analysis` is merged into `master`.

Updated 2026-12-19 (late night): **PORT-038 (`task`, questions about a function, `verify-change`)** is built, reviewed and merged.

Updated 2026-12-19 (last): **PORT-037 (`archify start`, the live Code Analysis page)** is built, reviewed and merged.

Updated 2026-12-19 (after PORT-037): **PORT-048 (any language a facts file declares)** is built, reviewed and merged.

Updated 2026-12-19 (after PORT-048): **DIST-003 (semantic version)** is built, reviewed and merged.

Updated 2026-12-27: **MCP-002 (`archify_get_template`, inline diagrams)** is built, reviewed and merged.

Updated 2026-12-27 (after MCP-002): **DIST-004 (version 1.2.0)**: the version is raised and the zip and tool packages are rebuilt.

Updated 2026-12-31: **the re-pin to upstream v3.5.0 is planned (PORT-049)** on branch `repin-350`, cut from `master` `c9e55ae`. No code yet.

Updated 2026-12-31 (later): **PORT-050 (C1: the oracle is at v3.5.0)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (last): **PORT-051 (C2: shared drawing)** is built, reviewed and pushed on `repin-350`; WB-001 (dictionary word breaks)
is built with it.

Updated 2026-12-31 (after PORT-051): **PORT-052 (C3: shared routing, checker, evidence)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (after PORT-052): **PORT-053 (C4: timeline, waterfall, tree)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (after PORT-053): **PORT-054 (C5: sequence, with self-messages)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (after PORT-054): **PORT-055 (C6: lifecycle)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (after PORT-055): **PORT-056 (C7: architecture router and authored positions)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (after PORT-056): **PORT-057 (C8: architecture adaptive grid)** is built, reviewed and pushed on `repin-350`.

Updated 2026-12-31 (after PORT-057): **PORT-058 (C9: architecture `layout.mode: auto`)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-058): **PORT-059 (C10: architecture `auto` at showcase)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-059): **PORT-060 (C11: ERD)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-060): **PORT-061 (C12: class)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-061): **PORT-062 (C13: dataflow)** is built, reviewed and pushed on `repin-350`, in two commits.

Updated 2027-01-01 (after PORT-062): **PORT-063 (C14: workflow without `layout.mode`)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-063): **PORT-064 (C15: workflow `layout.mode: auto`)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-064): **PORT-065 (C16: CLI, MCP, `guide --draft`, layout report v2)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-065): **PORT-066 (C17: explainer author model and charts)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-066): **PORT-067 (C18: explainer page, checker, patch, browser gate)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-067): **PORT-068 (C19: Code Analysis engine, importers, questions)** is built, reviewed and pushed on `repin-350`.

Updated 2027-01-01 (after PORT-068): **PORT-069 (C20: Code Analysis page, live server, zh-TW)** is built, reviewed and pushed on `repin-350`.

## Next

- The hand-over zip in `dist\` is 1.2.0 (2026-12-27). Martin sends it to the coworkers.
- `v1.2.0` is `4da4be2`; there is no GitHub release. The server on Martin's machine is updated from `nupkg\` once every MCP client is closed.
- **PORT-070 (C21: close the re-pin: skill folder, version number, merge to `master`) is next**, on `repin-350`. Each card writes its own plan first (Gemini plan round, then an implementation round). The chain and the decisions are in
  `docs/superpowers/plans/2026-12-31-port049-upstream-350.md`. `master` stays at v3.3.5 until the chain closes.
- After the re-pin, each as its own card (Martin, 2026-12-31): `export-svg` (PORT-036) and `drift` (PORT-039). `compare` gets no card.
- The area surveys behind the plan are git-ignored, on this machine only: `.superpowers/sdd/2026-12-31-port049/`.
- `C:\projects\archify` is checked out at v3.5.0 (`e34325a0`). The untracked `excalidraw.log` there is not ours: leave it.
- Read CARD-3642 before adding text about languages to this repository.
- Open: PORT-039 (drift), PORT-047 (`task --base-root`), PORT-045 (duplicate code), PORT-046 (rare input). DIST-002: the zip ships NuGet DLLs without licence texts.
- The Browser category last ran on 2026-12-19, green (93), before PORT-038; the 4 tests of the live page ran with PORT-037. It runs when Martin asks.
- Not filed upstream: UPSTREAM-018 and UPSTREAM-019 (Martin, 2026-12-19), UPSTREAM-020 (to reproduce first), and UPSTREAM-022,
  UPSTREAM-023, UPSTREAM-024, UPSTREAM-025 and UPSTREAM-026 (reproduced; need the go of Martin).

## State: PORT-069 (2027-01-01)

- **The branch is red by design: 3 of 9,725 tests** (without the Browser category). What is left is the skill folder and the version number (PORT-070).
- **Large repositories on the live page:** above 8 MiB of source in the page, every source goes to `analysis/source-snippets/<sha256>.json` and
  `POST /source/<id>` returns it, from this run or the one before. `prepare` always keeps the sources in its page.
- There is no recorded fixture for a large page: `Sources_of_a_large_repository_are_read_on_demand` covers it, and the limit was compared with Node once.
- `zh-TW` has its own text table, `upstream/modules/code-analysis/overlay/messages.zh-TW.json`, written by the capture tool (`--copy`).
- `start` removes its own temporary folder when the server does not start; the start script goes before the last `</body>`.

## State: PORT-068 (2027-01-01)

- **The branch is red by design: 6 of 9,709 tests** (without the Browser category). What is left: the pages, the live server and the usage texts of
  Code Analysis (PORT-069), the skill folder and the version number (PORT-070). The engine, the importers, `task` and `verify-change` are green.
- **Kotlin is a known language** (`--language kotlin`, with `--facts`): it follows upstream's model, and `task --question` is closed for it as for Java. A
  facts file that wants questions declares `Kotlin` with a capital.
- Imported reports: `relatedLocations` and `categories` in `external.sources`, rule outcomes of SARIF, replies in a GitHub review. A path with a
  control character is refused, also when `pathBase` or `pathMappings` brings it in (the last is the port's own check).
- `upstream/modules/code-analysis` has the v3.5.0 client files of the page already; the C# that fills them is PORT-069.

## State: PORT-067 (2027-01-01)

- **The branch is red by design: 13 of 9,651 tests** (without the Browser category). No test that was green turned red. What is left: Code
  Analysis (PORT-068, PORT-069), the skill folder and the version number (PORT-070). The explainer is green, its browser tests too.
- **A page no longer carries its draft.** `patch` (and `archify_patch`) looks for the draft file beside the page, then in the folder it was
  rendered from. A page made from inline `markdown` over MCP has no such file: the tool descriptions say to save it.
- A patched page cannot be patched again until its draft is saved by hand, as upstream (UPSTREAM-028, CARD-3842: Martin chooses whether the port
  writes that draft).
- Pages name files with `/` on Windows too (UPSTREAM-027, CARD-3841): an edit in `tools/explainer-seeds/fixes.mjs`, `.fixed` goldens.
- The keyboard walk of the browser gate no longer stops early on pages with many stops (UPSTREAM-021, CARD-3649).

## State: PORT-066 (2027-01-01)

- **The branch is red by design: 170 of 9,623 tests** (without the Browser category). No test that was green turned red. What is left: the
  explainer page (PORT-067), Code Analysis (PORT-068, PORT-069), the skill folder and the version number (PORT-070).
- Charts: `ExplainerChartSeries` (`orientation=`, `series=`) and `ExplainerChartLabels` (category names written again, room for a horizontal
  chart, negative bars, series paired with their legend). New xychart seeds change the fuzz inputs; put new label cases in `wrapper.json`.
- `@meta allow_relative_links=true` is read, checked and rendered; the page parts of it (source list, checker) come with PORT-067.
- A prepared page freezes only the cited lines of a repository source, not the whole file.
- Decided in the plan for PORT-067: forward slashes for the paths in a page made on Windows, with a deviation row and new fixtures.

## State: PORT-065 (2027-01-01)

- **The branch is red by design: 586 of 9,602 tests** (without the Browser category). No test that was green turned red. What is left: the
  explainer (PORT-066, PORT-067), Code Analysis (PORT-068, PORT-069), the skill folder and the version number (PORT-070).
- `DraftGuide` is the port of `guide --draft`; `archify_get_template` answers from it. `Templates.cs` is gone.
- `--layout-format v2`: `ArchitectureCompiler.BuildLayoutReportV2` and `LayoutReport.WorkflowV2`.
- Renderer warnings are now in the receipts and on stderr (`Cli.RendererWarnings`). Only the route advisories of architecture write `subject`
  before `message`.
- Browser tests of the card are green. `FinalizeTool_ExplainerWithBrowserCheck_RunsTheBrowserGate` is red, and was before this card: the explainer
  page does not open the v3.5.0 Viewer yet (PORT-067).
- `node tools/capture-cli-fixtures.mjs --only layout-v2` records that group alone, in seconds.

## State: PORT-064 (2027-01-01)

- **The branch is red by design: 720 of 9575 tests** (without the Browser category). No test that was green turned red. All ten diagram
  types are at v3.5.0; what is left is the CLI, the MCP server, the explainer and Code Analysis.
- A showcase workflow with `layout.mode: auto` is compiled with up to 17 plans, and a rescue rail when none passes (`WorkflowRenderer.Plans`); `WorkflowChoice` checks and scores
  them. Any other automatic workflow goes through `WorkflowCompiler.Compile`, which tries the card grid first (`TryCardGrid`).
- `SemanticPlacement` assigns the columns, `LaneGrids` the folded grids.
- **The port differs from upstream on purpose**: a card in an undeclared lane gives `workflow/unknown-node-lane` instead of a TypeError
  (UPSTREAM-025).
- Speed: three slow diagrams, run one at a time, take 7, 29 and 49 s; Node takes 13, 39 and 79 s.

## State: PORT-063 (2027-01-01)

- **The branch is red by design: 732 of 9542 tests** (without the Browser category). No test that was green turned red. Workflow
  diagrams without `layout.mode` are complete.
- `WorkflowCompiler.Compile` is the entry: it compiles, and tries again with a `WorkflowFeedback` (channels, rescue rail, entry lanes, return
  fans, card sizes) until an attempt passes. `WorkflowCompilation` is one attempt.
- For PORT-064: a document with `layout.mode: auto` stops with an exception in `WorkflowModel.CreateReadableLayout`. The places that wait for
  it have a `ponytail:` comment.
- **The port differs from upstream on purpose**: the suggested row offset for overlapping cards (UPSTREAM-024).
- `RouteQuality.ShortestOrthogonalGridRoute` and `SpatialGrid` were rewritten for speed and serve every diagram type. A grid serves one thread.
- Speed: of three slow diagrams, run one at a time, two are faster than Node and one slower (5.6 s against 4.2 s).

## State: PORT-062 (2027-01-01)

- **The branch is red by design: 957 of 9507 tests** (without the Browser category). No test that was green turned red. The dataflow
  renderer is complete.
- `DataflowCompiler.Compile` is the entry; `Scene` keeps what its attempts share. The column widths are a stack per thread
  (`DataflowLayout`), pushed for the retries with wider stages.
- **The port differs from upstream on purpose**: four sources into one target can stop upstream with a TypeError (UPSTREAM-023); the port
  draws them. A comparison with Node needs a copy of upstream with that fix and the one of UPSTREAM-022.
- Layout reports of refused diagrams are not compared yet: `inspectLayout` belongs to PORT-065.
- Speed: the slowest dataflow diagrams of the comparison (stages with many cards, rows left out) take 4 to 7 s with the start of the
  process, about twice as long as Node. Over a whole random set it is 1.5 to 1.7 times. Not investigated.

## State: PORT-061 (2027-01-01)

- **The branch is red by design: 1093 of 9437 tests** (without the Browser category). No test that was green turned red. The class
  renderer is complete.
- `Scene.Compile` is the entry: it places types without cells and chooses between several candidates. `Scene.Build` compiles one.
- Comparing class with Node needs a copy of upstream with three defects repaired: the two marker definitions and UPSTREAM-022
  (docs/deviations.md).
- Speed: the three slowest class diagrams of the comparison (12 to 14 types) take two to three times as long as Node, 3 to 7 s with the
  start of the process. Over a whole set the two are about equal. Not investigated.

## State: PORT-060 (2027-01-01)

- **The branch is red by design: 1106 of 9416 tests** (without the Browser category). No test that was green turned red. The ERD
  renderer is complete.
- `ErdCompiler.Compile` is the entry: it places tables without cells and compiles several candidates. `new ErdCompiler` compiles one.
- For PORT-061: `GridPlacement` (`CompactGridPlacement`, `ExploreSwaps`, `CentreParents`, the retry and fallback of `SelectGridPlan`) and
  `GridCrossings` are ready for the class renderer. No test reaches the class-only parts yet; the implementation round compared them by eye.
- **The port differs from upstream on purpose** for a showcase ERD with a crossing on a hand-placed grid: the receipt has the repair
  "use automatic placement" (UPSTREAM-022). Class diagrams will have it too, so a comparison with Node needs a copy of upstream with the
  same fix, or must leave that repair out.

## State: PORT-059 (2027-01-01)

- **The branch is red by design: 1125 of 9395 tests** (without the Browser category). No test that was green turned red. The
  architecture renderer is complete; its red rows that are left are CLI and guide rows (PORT-065).
- `ArchitectureChoice` runs the proposals of `LayeredPlacement.Plans` and then the compiler strategies, and keeps the cheapest drawing that
  passes the checker. A prepared proposal has its own router (`plannedRoutes`); `router` is null there.
- **Use `DistinctBy` or an indexer before `ToDictionary` on card ids**: a repeated id reaches the planners, and validation reports it later.
  PORT-058 and PORT-059 both had this mistake. ERD and class planners will see the same input.
- Some showcase drawings take the port up to twice as long as Node (9.3 s against 4.9 s for `v350-477ac1`, on a busy computer); the time is
  spread over the router and the label search.

## State: PORT-058 (2026-12-31)

- **The branch is red by design: 1,150 of 9,368 tests** (without the Browser category). No test that was green turned red. Red
  architecture rows that are left: showcase drawings (PORT-059), and CLI and guide rows (PORT-065).
- The compiler keeps two scenes: `planned` (relationships in planning order, for the label repair) and `composition` (as declared, for
  output and diagnostics). The placement passes read `planningOrder`; the grid, the hub trunks and the route refinements read `connections`.
- Options in `AutomaticPlacement` without a caller yet (`AlternateAxis`, `MedianOrder`, `CompactLayers`, `strict`)
  belong to the chooser of PORT-059.
- To compare with Node without PORT-059, a loader hook switches off `chooseArchitecture`, `tryFrameChannel` and the text channels.
- `tools/v350-seeds/README.md` says how many conditions no seed pins.

## State: PORT-057 (2026-12-31)

- **The branch is red by design: 1,168 of 9,318 tests** (without the Browser category). No test that was green turned red. Red architecture
  rows that are left: drawings with `layout.mode` auto (PORT-058, PORT-059), and CLI and guide rows (PORT-065).
- `LayeredRouting` and `RouteExchange` already hold the branches for tiers (`grid` false), without a caller: PORT-059 brings it.
- `layered-text.mjs` (with `cardHeight` and `labelStation`) moved to PORT-059: on a grid every caption is measured, so nothing calls it.
- `JsMath.Cbrt` is fdlibm's `cbrt`, as in V8. `Math.Cbrt` of .NET may differ in the last bit.
- `tools/v350-seeds/README.md` says how many grid conditions no seed pins.

## State: PORT-056 (2026-12-31)

- **The branch is red by design: 1,203 of 9,293 tests** (without the Browser category). No test that was green turned red. Red architecture
  rows that are left: drawings with `layout.mode` grid (PORT-057) or auto (PORT-058, PORT-059), and CLI and guide rows (PORT-065).
- Eight `ClassErdRouterTests` rows were red before and wait for PORT-060 and PORT-061; six of them need `reservedSides` in the list of option
  names the test knows.
- `Labels.cs` is gone: the caption box of an architecture relationship is `RoutingGeometry.ConnectionLabelBoxAt`.
- `tools/v350-seeds/README.md` says which architecture conditions no seed pins.

## State: PORT-055 (2026-12-31)

- **The branch is red by design: 1,377 of 9,249 tests** (without the Browser category). No test that was green turned red. One lifecycle row
  waits for PORT-065 (`guide/draft-lifecycle-json`).
- The lifecycle renderer tries other layouts when the normal one is too wide or a caption finds no room (rows, narrower cards, a compact main
  path). Upstream's layouts behind `ARCHIFY_AUTOMATIC_REFLOW` are not ported.
- For the next renderer card: list the names of the switched conditions without `\r`, or every switch stays off and the check finds nothing.

## State: PORT-054 (2026-12-31)

- **The branch is red by design: 1,433 of 9,227 tests** (without the Browser category). No test that was green turned red. Three sequence
  rows wait for later cards: two `guide/draft-sequence*` rows (PORT-065) and the explainer page `diagram-sequence-zh` (PORT-066).
- Self-messages, the repairs of the schedule and the second evaluation without bar clearance are all in `SequenceRenderer.cs`.
- `tools/v350-seeds/README.md` says which sequence conditions no seed pins.

## State: PORT-053 (2026-12-31)

- **The branch is red by design: 1,503 of 9,207 tests** (without the Browser category). No test that was green turned red. Three
  `guide/draft-*` rows of these types stay red until the CLI card (PORT-065).
- The tree never measures labels in Chrome, as upstream does as a last resort (`docs/deviations.md`).
- Way to find missing rows, useful for every renderer card: collect the documents upstream's own tests compile (a Node load hook on the
  renderer), add random edits, render all with Node and the port, then again with each new branch disabled. Seeds come from the differences.

## State: PORT-052 (2026-12-31)

- **The branch is red by design: 1,609 of 9,197 tests** (without the Browser category). No test that was green turned red.
- `SideChannels`, `StackedRoutes`, `CompositionChoice` and the new options of `PlaceAutomaticLabels` have no caller in `src` yet; the renderer cards
  switch to them. `SharedRoutingTests` compares them with Node (`tools/routing-rows.mjs`, `fixtures/js/routing.json`).
- Git starts only from an absolute PATH entry, with every inherited `GIT_*` variable dropped, and is stopped after 60 s (10 s and 2 s in Code
  Analysis). PERF-002 (an optional timeout) is superseded by this.
- `tests/fixtures/evidence/comment-repo.fi` adds the branch `comments` to the evidence repository; its HEAD is pinned in
  `tools/capture-fixtures.mjs` (`EVIDENCE_COMMENTS`).
- Not filed upstream: `spawnSync('git')` on Windows runs a `git.exe` from the current directory.

## State: PORT-051 (2026-12-31)

- **The branch is red by design: 1,756 of 9,172 tests** (without the Browser category). No test that was green turned red.
- The new shared modules have no caller in `src` yet; the renderer cards switch to them: `ConnectorStyle`, `WrappedLines`, `NodeCard`,
  `TextFit.NodeLabelLayout` (the overload that takes the node), `Legend.ResolveVisualLegend`, `NodeCardStyle.AdaptiveGridStyle` and
  `WorkflowCraftStyle`. Options of v3.5.0 are parameters whose default is the v3.3.5 behaviour, except the default arrowhead.
- `SharedDrawingTests` compares them with Node (`tools/drawing-rows.mjs`). For every node and text of the examples and fixtures instead of
  the thinned rows: `node tools/drawing-rows.mjs --all tests/fixtures/js/drawing-all.json`, run the class, delete the file.
- Two rows moved: `v335-han-note` is compared on Windows again and is red until the sequence card (its line breaks are right already), and
  the router test has one more row (`v350-37ef18`, a seed added after the last capture), red like its 71 neighbours until PORT-056.

## State: PORT-050 (2026-12-31)

- 1,792 of 9,158 tests were red after this card. Every one belongs to a later card; the list per card
  is `.superpowers/sdd/2026-12-31-port049/red-list.md` (git-ignored, this machine only), the counts are on the cards. A card is done when
  its rows are green and no row outside the list is red.
- `upstream/`, the fixtures and the goldens are at v3.5.0.
- Three capture scripts mint the fixtures: `tools/capture-fixtures.mjs` (12 minutes), `tools/capture-cli-fixtures.mjs` (14 minutes) and
  `tools/v335-seeds/capture-c14.mjs`. After a new dataflow seed, run the first one twice.
- New seeds: `tools/v350-seeds/` (README there: what they reach, and what no document reaches).

## State: MCP-002 (2026-12-27)

- After a change to the templates, run `McpTemplateAndInlineTests` with the Browser category. Since PORT-065 they come from `DraftGuide`.

## State: DIST-003, versions (2026-12-19)

- `Directory.Build.props` holds `Version` and `ArchifyUpstreamVersion`. Rules and release steps: README, "Versions and releases". The
  version goes up at a release, not per card (Martin, 2026-12-19).
- `v1.1.0` is `b6cd61c`, the first tag. That build still reports itself as 1.0.0; DIST-003 came after it and is in no release yet.

## State: PORT-048, declared languages (2026-12-19)

- `src/Archify.Net.CodeAnalysis/Languages.cs` decides what a declared language is; the page script and upstream's question reader have the
  same test in `CLIENT_EDITS` and `QUESTION_EDITS`. A limitation text in `Question.cs` and its twin there change together.
- A producer follows `docs/deviations.md`, "More languages"; `tests/fixtures/code-analysis/question/declared.json` holds a small valid
  facts file (`an/raw-facts.json` in it).
- `tools/code-analysis-schema-patch.json` has two operations, `set` and `append`.
- A full mint of the code-analysis fixtures takes about 6 minutes; `--copy` alone takes seconds.

## State: PORT-037, the live page (2026-12-19)

- `src/Archify.Net.CodeAnalysis/Page/Serve.cs` is the server (`HttpListener` on 127.0.0.1), `Snapshot.cs` renders and writes a page.
  `Prepare.cs` is split into `WithSession` and `RunAnalysis`; `prepare` and the server share both.
- Fixtures `serve/*.json` come from upstream's own server: `node tools/capture-code-analysis-fixtures.mjs --only=serve`, seeds in
  `tools/code-analysis-serve-seeds.mjs`. A seed whose server starts without an error must stop by itself, or the capture hangs.
- The browser tests leave screenshots in `tests/Archify.Net.Cli.Tests/bin/Debug/net10.0/serve-screens`.

## State: PORT-038, tasks and questions (2026-12-19)

- `code-analysis task` and `verify-change` are in `src/Archify.Net.CodeAnalysis/TaskRun.cs`; a question's brief is built in `Question.cs`,
  the evidence check is `Page/Evidence.cs`. C# calls: `Extract/CSharpCalls.cs` (`csharp-source-v1`, adapter revision 2).
- Seeds: `tools/code-analysis-question-seeds.mjs`. `QUESTION_EDITS` are the edits to the temporary upstream copy; a limitation text in
  `Question.cs` and its twin there must change together. The question cases read `tools/code-analysis-question-facts.json`, which is
  the output of the port's own `code-analysis check --out` on the tree `CS_TREE`: write it again when the C# extractor changes.
- `JsMathTests.ToNumber_radix_literals_are_linear` measures time and can fail when all suites run at once; it passes alone.

## State: PORT-043, Code Analysis C4 (2026-12-19)

- `code-analysis check` and `prepare` read a C# repository without `--facts`: `src/Archify.Net.CodeAnalysis/Extract/CSharpAdapter.cs`
  (selection, roles, one Roslyn compilation, type dependencies) and `CSharpFunctions.cs` (function records). No oracle: hand-checked
  trees in `CodeAnalysisCSharpTests`, and a cross-check with mcpRoslyn (`docs/status.md`).
- No per-project compilation: names declared in two
  projects count as `unknown` (at most 10 per repository in five real ones).
- Roslyn adds about 10 MB to both published programs; `SatelliteResourceLanguages` is `en` in `Directory.Build.props`.

## State: PORT-042, Code Analysis C3 (2026-12-19)

- `archify code-analysis prepare <root> --facts … --out <dir> [--ir …]` writes `<dir>/analysis/repo.analysis.html`.
  `src/Archify.Net.CodeAnalysis/Page/`: `Prepare.cs` (the command), `Overlay.cs` (payloads and injection), `Atlas.cs`, `AiTask.cs`
  (task texts), `Verification.cs` (history and owner), `SourceChanges.cs` (git), `Shell.cs` (standalone page). Upstream's browser
  files are embedded from `upstream/modules/code-analysis/overlay/`; the capture tool copies them with three edits (`CLIENT_EDITS`).
- Goldens: group `prepare` (33 cases); seeds in `tools/code-analysis-page-seeds.mjs`. 102 cases and 251 runs in total.
- `AiTask.cs` is the base for PORT-038 (`task`), which still needs `assertFactsMatch`, the verification commands and the
  `declared-*`/`csharp-*` call resolutions. `resume.command` names `archify start`, which PORT-037 brings.
- A multi-line string in a `.cs` file that is printed needs `.ReplaceLineEndings("\n")`: `.gitattributes` checks them out as CRLF.

## State: TZ-001 and DIST-001 (2026-12-19)

- TZ-001, option (b): `Js.NamedOffsetMs` (`src/Archify.Net.Core/Js/JsTime.cs`) asks `TimeZoneInfo`, and Windows' `icu.dll` for
  ids it cannot resolve and for dates before `HistoryStart`, the start of the history `TimeZoneInfo` has. Against Node over 434
  ids and 351,045 instants: wrong rows 192,814 before, 49,446 after; from 2020 on 2,385 before, 787 after. Using ICU for
  everything before 2023 would leave 6,795 (783 from 2020 on), but goes beyond option (b); it is Martin's to choose.
- `time-zones.json` is written by the full `node tools/capture-fixtures.mjs`, not by `--shared-only`.
- DIST-001: `powershell -ExecutionPolicy Bypass -File tools\pack-handover.ps1` builds `dist\archify-net-win-x64.zip` (75 MB,
  gitignored). Its README is `tools/handover/README.txt`. Tested unpacked in a folder with a space, without .NET on PATH, with
  and without Chromium; not tested in Claude Desktop or on another PC. Not sent or published anywhere.

## State: PORT-041, Code Analysis C2 (2026-12-19)

- `config.external` imports SARIF 2.1.0, ESLint, Ruff and GitHub review reports: `src/Archify.Net.CodeAnalysis/External/`
  (`ExternalImport.cs`, `Sarif.cs`, `LintReports.cs`, `SourceText.cs`, `FileUrl.cs`, `LineFingerprints.cs`), merged into the
  findings by `Evaluate.AddExternal`. `SchemaValidator` knows `id` and three formats (`SchemaFormats.cs`).
- Goldens: group `external` (16 cases) and `units.json`; seeds in `tools/code-analysis-external-seeds.mjs`. The stage theories
  skip the group (`CodeAnalysisGoldens.CaseNames(external: true)` is for the replay only).
- Changing `THIRD_PARTY_NOTICES.md`, `NOTICE` or a license means rendering the four `showcase/explainer` pages again
  (`archify render explainer <name>.archify.md <name>.html` in that folder); a Core test compares them.
- Decisions of Martin, 2026-12-19: TZ-001 option (b); DIST-001 as a win-x64 zip (MCP server, skill folder, CLI); UPSTREAM-018/019
  not filed yet. The sections below predate this.

## State: PORT-040, Code Analysis C1 (2026-12-18)

- `archify code-analysis check` runs in the port with `--facts <raw-facts.json>` as its only input (no extractors yet).
  Project `src/Archify.Net.CodeAnalysis`: `Check.cs` (bin/check.mjs), `Output.cs` (lock + atomic publish), `ModuleGraph.cs`,
  `Evaluate.cs` + `Rules/`, `Review.cs`, `Overview.cs` + `Alignment.cs`, `Semantics.cs`, `Schemas.cs`, `Config.cs`.
  CLI glue: `src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs`.
- Commits: `253ebde`, `9348eaf` (foundation), stage branches `2ec784e` graph, `74c87f2` overlay, `7cb8d70` rules,
  `3f7a7b6` review (merged by `7cab304`, `4f34785`, `2b8ec44`, `34ac774`), glue `55097d8`, review fixes `3d0d7e7`.
- Goldens: `tests/fixtures/code-analysis` (53 cases, minted by `node tools/capture-code-analysis-fixtures.mjs`; a re-mint
  was byte-identical). `CodeAnalysisReplayTests` replays every case through `Cli.Run` (77 command steps, 72 written
  files, byte compare). Test totals after the docs commit (Browser included): Core 7272, Cli 1323 (167 code-analysis),
  Mcp 17, 0 failed. Docs: README "Code Analysis", `docs/status.md`, `docs/deviations.md` "Code Analysis (PORT-040)",
  `upstream/UPSTREAM.md`, the plan's Outcome.
- The top-level usage keeps upstream's `code-analysis check` line with `[--facts raw-facts.json]`; `UsageEdit` in
  `CliTestHost.cs` drops the other nine code-analysis lines.
- Refusals unique to the port: no `--facts` → `extract/adapter-unavailable`; `--language` ≠ facts → `cli/usage`;
  `duplicates.enabled` → `duplicates/not-ported` (PORT-045, CARD-3617); `external` → `external/not-ported` (PORT-041);
  other subcommands print the card that ports them.
- Reviews: `docs/reviews/2026-12-17-PORT-040/` (plan round 1, implementation round 2). Leftovers below the realistic bar:
  PORT-046 (CARD-3618).

## State: Code Analysis chain (PORT-017, planned 2026-12-17)

- Chain plan: `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` (Martin's nine decisions, the "decided without
  asking" list, the chain table). Plan review round 1 (Vibe) and its decisions: `docs/reviews/2026-12-17-PORT-017/`.
- Chain cards, in order: C1 PORT-040 (CARD-3605, engine and `check`, `--facts`) → C2 PORT-041 (CARD-3606, external
  imports/SARIF) → C3 PORT-042 (CARD-3607, `prepare` and the page) ; C4 PORT-043 (CARD-3608, Roslyn C# adapter) after
  C1; C5 PORT-044 (CARD-3609, docs and merge) last. Each card writes its own plan and gets its own review rounds.
- Split out: PORT-037 (`start`), PORT-038 (`task`/`--question`), PORT-039 (drift), PR impact on PORT-019. A producer of
  another language's facts has its own card on its own board.
- C1 must also mint the duplicate-code rule card (decision 9).

## State: re-pin to v3.3.5 (closed 2026-12-17)

- Pinned at tag `v3.3.5` (`9045d283`); `C:\projects\archify` is checked out detached there. Chain plan:
  `docs/superpowers/plans/2026-12-14-port014-upstream-335.md`; every card's plan with its Outcome is in the same folder and
  its reviews in `docs/reviews/` (`summary.md`, one row per card). Martin's decisions are on PORT-014 and in the plans.
- Not ported, each on its card: Code Analysis and `start` (PORT-017), stories (PORT-018), PR review packs (PORT-019),
  `export-svg` (PORT-036); the list of rare-input leftovers is "Not ported" in `docs/deviations.md`.
- One v3.3.5 seed row, `v335-han-note`, needs the OS dictionaries and is compared on Windows only (`ParityTests.HostDeviationSvgs`; WB-001,
  CARD-3587, built with PORT-051).
- Test totals at the close (`dotnet test`, Browser included): Core 7272, Cli 1156, Mcp 17, 0 failed.
- Seams the test assemblies switch on in `UpstreamDefaults.cs`: `TemplateWriter.FeedbackLinksWhenAbsent` (the port's public
  default is no feedback footer, decision 8) and `SoftwareNotices.Override` (the port's pages carry the repo-root notices,
  PORT-034), so goldens stay Node's output.
- Capture tooling: `node tools/capture-fixtures.mjs` (about 15 minutes; `--shared-only` in seconds) and
  `node tools/capture-cli-fixtures.mjs` (about 25 minutes, needs the Playwright headless shell); seeds per chain card in
  `tools/v335-seeds/`; explainer seeds in `tools/explainer-seeds/` (`run.mjs --oracle node --only <group>`; the `showcase`
  group pins each draft's text inline, so sync it when a draft changes).
- Comparing failure lists: theory names carry truncated path arguments, so compare per (method, first argument) with
  counts, never as sets of names.
- Agent worktrees: the Agent tool's `isolation: "worktree"` cuts from `master`; make worktrees by hand
  (`git worktree add -b <b> .claude/worktrees/<b> <branch>`). Background agents stall silently on their own background
  runs: tell them to run tests in the foreground, and run the stall check (memory `background-agent-stall-watch`).
- Open with Martin: UPSTREAM-018/019 ("not now", one issue for both when he says
  so); PORT-035 stays parked; packed tools / package releases are not refreshed (needs his go).

Standing rules for this repo since 2026-12-16: **no Fable final review** (token budget) and **pragmatic mode**:
realistic-input findings only, small seed sets, one Vibe plan round and one implementation round, edge cases at most a
line on a card. The review process and wrapper are in `~/.claude/docs/external-review.md`.

## What this repo is

C# port of [tt-a1i/archify](https://github.com/tt-a1i/archify) 3.2.0 (upstream tag `v3.2.0`, commit `208acba8`, local
checkout: repo root `C:\projects\archify`, skill package root `C:\projects\archify\archify`). Library first (`Archify.Net.Core`), then CLI, then MCP server. The reader-side
viewer stays JavaScript and is embedded verbatim. Correctness bar: rendered HTML byte-identical to upstream.

- Spec: `docs/superpowers/specs/2026-10-13-archify-csharp-port-design.md` (+ Opus spec review next to it)
- Phase 1 plan: `docs/superpowers/plans/2026-10-13-phase1-foundation-architecture.md` (+ Opus plan review);
  phase-1 rulings: `docs/superpowers/plans/2026-10-13-phase1-rulings.md`
- Phase 2 plan: `docs/superpowers/plans/2026-10-14-phase2-renderers.md` (+ Opus plan review)
- Phase 3 plan: `docs/superpowers/plans/2026-10-14-phase3-workflow-dataflow.md`
- Phase 4 plan: `docs/superpowers/plans/2026-10-15-phase4-erd-evidence.md`
- Phase 5 plan: `docs/superpowers/plans/2026-10-15-phase5-cli.md`
- Phase 6 plan: `docs/superpowers/plans/2026-10-15-phase6-mcp.md`
- Task state: **board-only**, ContextBoard project 46. Phase 1 is `PORT-001` (CARD-2166), phase 2 is `PORT-002`
  (CARD-2167), phase 3 is `PORT-003` (CARD-2168), phase 4 is `PORT-004` (CARD-2169); phases 5 and 6 are `PORT-005` and `PORT-006`. No `TODO.md` here.
- `master`, remote `origin` = https://github.com/MBrekhof/Archify.Net (private, `gh` account `MBrekhof`).

## State: PORT-007 (2026-10-22/23)

- Card PORT-007 (CARD-2357). Plan: `docs/superpowers/plans/2026-10-22-port007-upstream-320.md`. Ledger with every ruling:
  `.superpowers/sdd/2026-10-22-port007-upstream-320/progress.md`.
- Branch `port-007-upstream-320`, commits from `a8d8cd5` (plan) through `4c8d38a` (branch-review fixes) and the handoff after it. The tasks:
  - re-pin and re-mint;
  - timeline DST ticks and ms labels;
  - waterfall `timeNumber` and axis labels;
  - erd trunk bridges;
  - migration `semanticChecks` and git-value trim;
  - CLI `browserCheck`, `--browser-check` and `--writing`;
  - docs;
  - two waves of review minors.
- Test totals at `4c8d38a` (`dotnet test`, Browser category included): **3993 passed** (Core 3016, Cli 964, Mcp 13),
  0 failed, 0 warnings.
- Reviews:
  - Tasks 2–3 were reviewed by agy (Gemini). Tasks 4–6 were reviewed by Claude subagents after the Gemini quota ran out.
    That fallback was Martin's choice, 2026-10-22.
  - A Claude whole-branch review gave "with fixes": 1 Important, 7 Minor, all fixed in `4c8d38a`.
  - The Fable merge gate (2026-10-23) said "Ready to merge: Yes", 0 Critical/Important, 2 Minor, both fixed before the merge.
- The explainer type and its files are excluded until PORT-009 (see `docs/deviations.md`, `upstream/UPSTREAM.md`).
  `skill/archify/SKILL.md` keeps its 3.1.0 wording apart from the `--out-dir` sentences; PORT-009 re-derives it.

## State: PORT-008 (2026-10-23/24)

- Card PORT-008 (CARD-2358). Research: `docs/superpowers/specs/2026-10-23-port008-pele-research.md`. Plan:
  `docs/superpowers/plans/2026-10-23-port008-pele-charts.md`.
- Branch `port-008-pele-charts`, cut from master `09b4424`. Commits from `8e59b93` (plan) through `2c68fd8` (final
  wave), plus the docs commit after it. The work:
  - V8-identical `sin/cos/acos/atan2/log10` and `parseInt` (`7e0ef94`); `pow` uses a `10 ** p` table from Windows Node
    (Martin's ruling, option C);
  - the chart fixture pipeline and `chartFromData` (`57ecc7f`), the Pele core (`84a09be`) and front-matter YAML
    (`8b56183`);
  - one task per type: pie, xychart, quadrantChart, sankey, radar, venn, each with its review rounds;
  - the error-line remap for every type (`5f61449`, `57787fc`);
  - the final wave, part A (`2c68fd8`): XML-invalid characters, the pie message placeholder leak, the radar overflow.
- Parity at `2c68fd8`: ChartParity 2226/2226. Test totals (`dotnet test`, Browser category included): Core 5288,
  Cli 964, Mcp 13, 0 failed, 0 warnings. Per-group counts are in `docs/status.md`.
- Fixed upstream defects, each a stated deviation with a test and an upstream issue: `docs/deviations.md`, "Pele charts
  (PORT-008)".
- Martin (2026-10-24): contrived-input ("fails late") findings now get a card and are parked, not fixed in more rounds.
  Wrong output on realistic input is still fixed. The final wave's parts B and C went to PORT-012.
- Pele upstream is at 1.9.0. A future archify re-pin of Pele is its own card.

## State: PORT-009 (2026-10-24)

- Plan: `docs/superpowers/plans/2026-10-24-port009-explainer.md`. SDD ledger and every task report:
  `.superpowers/sdd/2026-10-24-port009-explainer/` (Task 9: `task-9-report.md`).
- Branch `port-009-explainer`, cut from master `ddc86b3`; nine tasks: Core (parser, validator, preparation, renderer, checker,
  patch), CLI (`validate`, `deliver`, `render`, `check`, `patch`, `finalize`), the explainer browser gate, then Task 9: the
  `archify_patch` tool, `writing` and `browserCheck` parameters, SKILL.md re-derived from 3.2.0, README, status, deviations and
  the showcase.
- Showcase: `showcase/explainer/` (four drafts, four pages, `index.html`), committed without `.delivery.json` sidecars.
  Pages serve from `master`, so the URLs answer 200 only after the merge and push (https://mbrekhof.github.io/Archify.Net/showcase/explainer/).
- Test totals (`dotnet test`, Browser category included): Core 6334, Cli 1037, Mcp 17, 0 failed, 0 warnings.
- Decisions (Martin, 2026-10-24): gzip payload is .NET's stream; branch lane label `Branch N` for non-zh locales (archify#1082); default locale `en` (no issue); the explainer browser gate is compared by verdicts only.
- UPSTREAM-016 (branch `upstream-016-patch-binding`, Martin's option a): a patched page no longer embeds the temporary
  `patched-draft.json`; fixed, not mirrored ([archify#1085](https://github.com/tt-a1i/archify/issues/1085)), see
  `docs/deviations.md`.
- Open: `viewer-target` is a stated platform difference of the headless shell, not an upstream defect. Parked items: card
  PORT-013 (CARD-2523), listed in `docs/deviations.md`.

## State: TRANS-001 (2026-10-25)

- The three Chinese showcase drafts (`first-rental`, `p99-tail-latency`, `finalize-delivery`) are English translations now
  (`locale=en`, every id unchanged, 0 writing warnings upstream). New seed group `tools/explainer-seeds/showcase.json`
  (`showcase: true` pins the draft to the repo file); `Showcase_pages_match_upstream` compares with those goldens. The `cases`
  group keeps upstream's Chinese drafts. Plan: `docs/superpowers/plans/2026-10-25-trans001-showcase-english.md` (no Gemini
  review, Martin 2026-10-25). The `upstream/examples` pages were already English (only viewer-script comments are Chinese).
- Test totals: Core 6341, Cli 1037, Mcp 17, 0 failed.
- PORT-012 (CARD-2396), CARD-2529 and PORT-013 cherry-picks (P2 `ExplainerShorthand.InferredId` lone-surrogate fallback, P13 `Diagnostics.FallbackDiagnostic` `PeleException => "PeleError"`): all completed and pushed (`1028558`).

## State: PERF-003 (2026-11-09)

- Fixed in `7fd83fe`, review follow-up `d603770`: `WorkflowCompilation.NextProbeOffset` skips port-probe steps that floating-point
  rounding makes no-ops, so a huge node `width`/`height` no longer hangs. Output is byte-identical wherever upstream finishes.
  Reported upstream as [archify#1072](https://github.com/tt-a1i/archify/issues/1072); listed in `docs/deviations.md`.
- Still open: the same huge node with huge edge widths (PERF-004, parked).

## State: UPSTREAM-002 (2026-11-26)

- Fixed in `349c5a7`. `check`, `browser-check` and `visual-check` answer an indeterminate sidecar namespace with a failed receipt
  (exit 1, nothing written) where upstream v3.2.0 and the port printed a stack trace. This is upstream's `cd62d505` behaviour
  ([archify#1071](https://github.com/tt-a1i/archify/issues/1071), fixed on upstream `dev` after v3.2.0), ported as two catches:
  `DeliveryStore.InspectProvenance` (`delivery/provenance-unknown`) and `BrowserEvidence.Persist` (`viewer/evidence-write`, empty
  `sidecars.files`).
- On `master` the 21 fixtures in `tests/fixtures/cli/sidecar-failure` are Node's output at `cd62d505`, minted by
  `tools/capture-sidecar-failure-fixtures.mjs`. On `repin-335` that script is gone: `tools/capture-cli-fixtures.mjs` mints
  the group from v3.3.5 (byte-identical rows) and the deviation is parity.
- Test totals: non-browser CLI suite 985 passed, 0 failed. The documented full totals (7462: Core 6387, Cli 1058, Mcp 17) are the
  earlier totals plus the 21 rows; the Browser category was not rerun for this card.
- Review: Mistral Vibe, two implementation rounds (`docs/reviews/2026-11-26-UPSTREAM-002/`). The two contrived leftovers are parked,
  unverified, on PORT-015 (CARD-3305).

## State: PORT-013 (2026-12-02)

- Done in `39b13e6`: three new explainer seeds with Node goldens (`validate/portable-output-component-bytes`,
  `check/revision-child-html-number`, `prepare/src-image-high-bit-header`, the last a stated deviation pinned by
  `Image_header_with_high_bit_bytes_is_refused`) and `tools/explainer-seeds/fixes.mjs`, the fixed oracle's edits shared by
  `run.mjs` and `capture-cli-fixtures.mjs`. Minting one group without the full capture: `node tools/explainer-seeds/run.mjs
  --oracle node --out <dir> --only <group>`, compare with `tests/goldens/explainer`, copy the new files in.
- The remaining contrived PORT-009 items are parked on PORT-016 (CARD-3414). Core tests 6390 passed.
- ContextBoard side findings from this session (on ContextBoard's board): SYNC-022 (CARD-3415, Martin chose option a: new
  projects default to board-only, so Archify.net stops showing File sync "never") and SYNC-023 (CARD-3416, the knowledge push
  reports `failed=1` for Archify.net on every run, item unnamed).

## Next

0. PORT-042 (C3, CARD-3607, `prepare` and the page) or PORT-043 (C4, CARD-3608, Roslyn C# adapter); each writes its card
   plan and gets a plan round. Work stays on `code-analysis`.

## State at end of phase 6

- Phase 6 (`PORT-006`) status: **Done**. Claude ran the exit demonstration headless in Claude Code against the packed tools; the record is
  `.superpowers/sdd/2026-10-15-phase6-mcp/task-6-exit-report.md`.
  - Run 1: a `claude -p` session with `--mcp-config` called `archify_render` on `web-app.architecture.json`. The HTML is
    byte-identical to `upstream/examples/web-app-rendered.html`.
  - Run 2: a fresh session that followed `skill/archify/SKILL.md` wrote a leave-approval workflow and called
    `archify_finalize` once. Every gate passed at showcase, with 0 diagnostics.
  - `src/Archify.Net.Mcp` (`archify-mcp` dotnet tool, `ModelContextProtocol` 2.2.0) exposes the 4 tools `archify_guide`,
    `archify_validate`, `archify_render` and `archify_finalize` in-process over `Archify.Net.Cli`.
  - `skill/archify/` is the self-contained agent skill package (`SKILL.md` with `## Archify.Net differences`, the 6 supported
    `references/*.md` files with `node bin/archify.mjs` replaced by `archify`, the 12 `schemas/*` files and the 32
    `examples/**/*.json` files).
  - `tests/Archify.Net.Mcp.Tests` tests the 4-tool catalog, `archify_guide`, `archify_validate` (including `--layout-json`),
    `archify_render`, `archify_finalize` (real Chromium and `NoChromium`), the `StdioClientTransport` subprocess smoke test and
    `SkillPackageTests`.
- Phase 6 commits (from `git log`):
  - `90327f0 docs: phase-6 plan (MCP server + skill), written by agy, Claude-reviewed`
  - `17abea8 feat(mcp): Archify.Net.Mcp server with the 4-tool catalog (validate, render, finalize, guide)`
  - `85f158f test(mcp): end-to-end render, finalize (Chromium and no-Chromium) and stdio subprocess tests`
  - `8ec3691 feat(skill): self-contained skill/archify package (SKILL.md, references, schemas, examples) with parity tests`
  - `11d20ea docs: phase 6 — MCP server and skill (exit demonstration pending)`
  - plus the docs commit that records the exit demonstration.
- Test totals at the end of the 2026-10-15 cleanup (`dotnet test` from the repo root, including the `Browser` category):
  **3885 passed, 0 failed, 0 skipped, 0 warnings**. Phase 6 itself closed at 3727.
  - `Archify.Net.Core.Tests`: 2937 passed
  - `Archify.Net.Cli.Tests`: 935 passed
  - `Archify.Net.Mcp.Tests`: 13 passed
  - `dotnet test --filter Category!=Browser` skips the Chromium-backed tests when running without a browser.
- Implementer: Gemini (agy); task reviews by Claude Opus 5.5. SDD workspace: `.superpowers/sdd/2026-10-15-phase6-mcp/`.

## State at end of phase 5

- Phase 5 (`PORT-005`) is done: the `archify` dotnet tool, `src/Archify.Net.Cli` (13 commands: render, deliver, finalize, validate,
  inspect, check, browser-check, visual-check, guide, examples, doctor, install-browser, demo). Tests: `tests/Archify.Net.Cli.Tests`.
  Commits `7eb87b6` through `568906c` (Tasks 1 to 12), plus the docs commit that updates README and this file.
- `dotnet test` from the repo root after the final fix wave: 3714 passed, 0 failed, no warnings (Core 2782, Cli 932; before the
  wave 3681 = 2772 + 909). The Cli total includes the `Browser` category (needs
  `archify install-browser`, about 2.5 min in all); `dotnet test --filter Category!=Browser` skips it.
- Exit criterion: `finalize` on all 25 upstream examples at both quality profiles (50 runs) gives the same outcome in C# as in Node.
  21 of 25 pass at each quality; upstream itself fails `async-job-roundtrip`, `event-stream`, `incident-response` and
  `release-delivery` (at standard in browser-check, `viewer/viewport-overflow`; at showcase in deliver, `composition/viewport-height`).
  Tracked as card UPSTREAM-001 (CARD-2181).
- Packaging: `dotnet pack` failed at first because warnings-as-errors turned NU5111 (Microsoft.Playwright's `.ps1` helpers) into an
  error; fixed with `<NoWarn>NU5111</NoWarn>` in `Archify.Net.Cli.csproj`. Then pack, `dotnet tool install --tool-path`, `--help`,
  `demo`, `doctor` and `validate` all ran with exit 0.
- Deviations: `docs/deviations.md`, "CLI (phase 5)".
- Reviews: implementers were Claude subagents (opus; Task 13 sonnet); task reviews by agy (Gemini). Task 12's agy review and the final
  whole-branch review are the controller's. Ledger with every ruling: `.superpowers/sdd/2026-10-15-phase5-cli/progress.md`.

### Final fix wave (done)

The wave's 21 items and their outcome: `.superpowers/sdd/2026-10-15-phase5-cli/final-fix-wave-report.md`. In short:

- Fixed, each with a test: deliver with an explicit `""` output; one shared `Receipts` class for the UUID v4, sha256 and `.html?`
  patterns, the identity and the JSON readers (the UUID pattern now ends in `\z`); JSON.parse semantics for user files through Core's
  `DiagramLoader.ParseNode`; the browser gates' catch-all; an unwritable evidence directory refused before the browser; LF-only crash
  text; `Args.RepoRoot`; the Core provenance message; a lone surrogate in argv read as Node reads it (U+FFFD); `GitOnPath`'s PATHEXT;
  `\\?\` for long native paths; and the test gaps of Tasks 2, 8, 9, 10 and 11.
- Found wrong: an `--out-dir` that is a regular file is not upstream's `viewer/evidence-write`. Upstream throws an indeterminate
  target sidecar namespace (a crash on the command line, like final review m7); the port does the same, now pinned by a Node fixture.
- Card candidates from the final review: m7 (an indeterminate sidecar namespace crashes `check`/`browser-check` in a read-only
  directory, as upstream does). Became UPSTREAM-002, fixed 2026-11-26.

## State at end of phase 4

- Phase 4 ran as 7 tasks: commits `17a8750` through `884f358`, plus the docs commit that updates README and this file.
- `ArchifyNet.Render` now covers all ten types (`src/Archify.Net.Core/Archify.cs`); `Renderers.For` has no throwing arm. Only
  `Check` with `RequireProvenance` still throws `NotSupportedException` (phase 5).
- Added in phase 4: the erd renderer (`src/Archify.Net.Core/Erd`, reusing `ErdGrid`), `RepositoryLocation` and the Js URI helpers
  (Node-pinned), and repository source evidence via git (`RenderOptions.RepoRoot`, `RepositoryEvidence.Verify` in the load gates,
  git on PATH).
- Parity: 16 erd goldens byte-identical, 16 erd layout reports and 11 erd failure receipts equal upstream's; 25 evidence scenarios
  plus the git-absent receipt equal upstream's, 13 evidence render rows byte-identical, `RepositoryLocation` 213 fixture rows, Js URI 71.
  The fixture repo is a git fast-import stream (`tests/fixtures/evidence/evidence-repo.fi`) with a pinned HEAD.
- `dotnet test` from the repo root: 2772 passed, 0 failed, no warnings (phase 4's earlier note of 2753 was stale).
- Task reviews were done by agy (Gemini); implementers were Claude subagents (opus, Task 7 sonnet). Fable was unavailable.

## Known deviations

Listed in `docs/deviations.md`. Phases 2 to 4 add the items below, also restated in the XML remarks
of `ArchifyNet.Render`:

- Word breaks: `Js.WordBreaks` matches V8's `Intl.Segmenter` word granularity except that Han, Hiragana, Katakana, Thai,
  Lao, Khmer and Myanmar runs split per grapheme off Windows (on Windows its ICU dictionaries are used; visible in sequence notes and wrapped
  automatic-showcase dataflow labels); V8 splits inside grapheme clusters the port keeps whole (a Prepend such as U+0600 before a space,
  a jamo next to a Hangul syllable) while the port splits across clusters V8 joins (a ZWJ before a pictograph after a letter,
  UAX #29 WB3c: `"a‍😀"` is one word in V8, two in the port; a Format/Prepend-led cluster after a letter: `"a؀b"`); and a non-POSIX host locale is assumed (under
  `LANG=C` V8 splits `api.example.com` at the dots).
- Time zones use the OS zone table: base offset before a zone's first transition (`Asia/Shanghai` at year 1 is
  `UTC+08:00`, upstream `UTC+08:06`), and the first adjustment rule extrapolated backwards (`Pacific/Chatham`,
  `Australia/Lord_Howe` in 1970).
- `Date.parse` outside the timeline schema's timestamp shape is NaN; the schema gate makes it unreachable.
- Evidence: `repository-evidence/root-identity-indeterminate` is unreachable (root identity via `git rev-parse --show-prefix`).
- Evidence: Node's spawn error strings are synthesised (`spawnSync git ENOENT`, `spawnSync git ENOBUFS`); an errno outside the
  port's table prints its number.
- Evidence: the `root-unreadable` message names the whole requested root where Node names the first missing path component.
- Evidence: `realRoot` resolves only the final link of `RepoRoot`; through a junctioned or symlinked parent, `repoRoot` in subjects
  and the paths in the `not a Git repository` and `root-not-top-level` messages differ from Node's (same verdict).
- Evidence: `Render` with `RepoRoot` runs git synchronously with no timeout (as upstream) and holds thread-pool threads per call.
- Evidence: five non-ASCII hosts WHATWG URL accepts are rejected (`IdnMapping` hyphen, label-length, empty-label rules), by input:
  `https://-bücher.example/x/y`, `https://bücher-.example/x/y`, `https://ü` + 70 `a` + `.example/x/y` (71-character label),
  `https://bücher..example/o/r`, `https://xn--bcher-kva..example/o/r`.
- Evidence tests: the `subdirectory-root` receipt is Windows-only (path separator).

Zone acceptance differs by host as well: ids the OS ICU list does not have are rejected, and Windows without ICU accepts only UTC and fixed offsets (card TZ-002). Since GLOB-001 (`9f70132`), a host with
`InvariantGlobalization` on works. Its only difference: the three localeCompare tie-breaks sort ordinally.

## Carried into later phases

- **`joinRoutePoints` identity memo: closed.** Upstream's memo (geometry.mjs:1327-1374) is unobservable in workflow and
  dataflow, and `GeometryTests.JoinRoutePoints_output_is_a_fixed_point_of_NormalizeRoutePoints` pins the property that makes it so
  on 6 hand-built shapes (the plan asked for 17 candidate shapes); the closure rests on no code comparing normalised arrays by identity.
- **`gateProfile` sites are review-checked only.** No phase-2 fixture makes a shared geometry gate fail, so a
  meta-only port would pass the same goldens. The phase-2 plan's Tasks 5 (sequence) and 7 (class) list the sites.
- **Erd entity width: closed.** `ErdGrid.ResolvedEntityWidth` takes a `GridEntity` only; the erd renderer uses
  `GridEntity.From(entity, 0)` there, and 16 erd goldens and layout reports confirm it.
- **Phase-3/4 coverage gaps: closed by cleanup batch 2** (TEST-002 `3563f82`, TEST-003 `0ce0060` + `4c57360`):
  - 33 `t2-*` workflow inputs pin the layout-feedback rounds, internal detours, pin-conflict throwers, placed-label and rhythm
    evidence, and both verified repairs. `pairOrdinal*9` and outside-right growth were already pinned by older goldens.
  - The erd trunk snap, bridge and delete, and every `validateEr` branch, are pinned. The non-finite-width check is dead
    upstream (the schema rejects it first), so `erd-width-infinite` pins the schema gate instead.
  - The evidence `object-unavailable` (partial clone) and both per-file fallbacks are pinned through damaged fixture repos
    (`EvidenceRepo.MakePartialClone`/`MakeBadType`/`MakeTruncated`).
  - TEST-004 `6f09f8a` pins the last reachable ones: the route-order-retry feedback catch, the 16px interior turn, the
    explicit-pin arm of `throwDiagnosticError`, and both sides of the dataflow `repairLabelRoutes` >80 guard (81 → 49
    diagnostics, 80 → 40). The unreachable ones carry their argument beside the C# code:
    - `throwDiagnosticProblems` (`WorkflowCompilation.Validation.cs`);
    - `readablePresetVia`'s success branch (`WorkflowCompilation.Pins.cs`);
    - `throwDiagnosticError`'s `solver-budget-exhausted` arm, not found (`WorkflowCompilation.Svg.cs`).
- **Non-empty `Layout.Report.diagnostics`: closed.** Phase 5 pins it: the `tests/fixtures/cli/layout` failure fixtures carry
  non-empty `diagnostics`, and `workflow-measured-failure` pins upstream's `{…, diagnostics, ok:false}` order. `t2-xrep-standard`
  pins a success receipt with a warning.

## Dev-time tooling

`tools/capture-fixtures.mjs` mints fixtures from upstream. It needs Node 24 and the upstream repo `C:\projects\archify` at
`v3.2.0` (`208acba8`); it reads the skill package root `C:\projects\archify\archify`. CI never runs it; the test suite only reads what it committed.
The SDD ledgers (git-ignored, on disk) are `.superpowers/sdd/2026-10-14-phase2-renderers/progress.md`,
`.superpowers/sdd/2026-10-14-phase3-workflow-dataflow/progress.md`,
`.superpowers/sdd/2026-10-15-phase4-erd-evidence/progress.md`,
`.superpowers/sdd/2026-10-15-phase5-cli/progress.md` and
`.superpowers/sdd/2026-10-15-phase6-mcp/`, `.superpowers/sdd/2026-10-15-cleanup-batch1/` and
`.superpowers/sdd/2026-10-15-cleanup-batch2/` (with the TZ, TEST-002 and TEST-003 surveys), `.superpowers/sdd/2026-10-15-test004/`
and `.superpowers/sdd/2026-10-15-perf003/`: every ruling and the deferred minors.

## Other open cards

The open cards on the board (project 46) beyond the PORT-008/009/012 chain above are:

- **Waiting on Martin:**
  - UPSTREAM-001: four upstream examples fail upstream's own gates. Report it upstream, or fix our copies of the examples?
  - PERF-002: an optional GitRunner timeout. It would be a new deviation from upstream, so it needs a decision on the
    diagnostic code.
- **Parked:** TZ-002 (pre-1903 Windows / Server 2019 only). Revisit when a user
  runs such a host.
- **Done in cleanup batch 1** (plan `docs/superpowers/plans/2026-10-15-cleanup-batch1.md`, all four reviewed by agy):
  - GLOB-001 `9f70132`;
  - CLEAN-001 `2ee032b`;
  - PERF-001 `19a178f` (thread use only);
  - TEST-001 `ac72624` (12 more Node goldens and receipts).
- **Done in cleanup batch 2** (plan `docs/superpowers/plans/2026-10-15-cleanup-batch2.md`, each task reviewed by agy):
  - TZ-003 `5ab0465` (ZoneWall keeps DST past `DateTime.MaxValue`);
  - TEST-003 `0ce0060` (erd) and `4c57360` (evidence);
  - TEST-002 `3563f82` (workflow).
  - PERF-003: **a huge node `width`/`height` hangs upstream and the port alike.** Two automatic edges between the same
    pair, with a width of 1e30, never return. The cause is `automaticPortCandidates`' `offset += 12` probe loop, at
    upstream :4492 and C# `WorkflowCompilation.Routing.cs:1113`. Options on the card:
    - (a) report it upstream;
    - (b) a minimal loop guard (a deviation);
    - (c) a schema cap.

    The recommendation is (a) + (b). Report and inputs: `.superpowers/sdd/2026-10-15-perf003/`. Done since: see
    "State: PERF-003" above.
- **Done after batch 2:** TEST-004 `6f09f8a` (plan `docs/superpowers/plans/2026-10-15-test004.md`).
- **Ready to work:** the chain under "Next" above. The rest waits on Martin, or is parked.

## Phase 4 closed (2026-10-15)

- All 7 phase-4 tasks passed their agy reviews. The final whole-branch review and the push are the controller's.
- The phase-4 ledger with every ruling: `.superpowers/sdd/2026-10-15-phase4-erd-evidence/progress.md`.
