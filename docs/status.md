# Parity status by phase

Summary table in [`README.md`](../README.md#status).

The suite runs 9727 tests without the Browser category: 8137 in `Archify.Net.Core.Tests`, 1542 in `Archify.Net.Cli.Tests` and 48 in `Archify.Net.Mcp.Tests` (UPSTREAM-028, 2027-01-01, 0 failed). The 121 tests of the Browser category ran on the same day, 0 failed. The sections below record each phase's state when it closed.

## Phase 1 — Foundation, validation gates, architecture renderer, artifact checker

- All 6 architecture goldens are byte-identical to upstream.
- All 20 checker reports on the goldens equal upstream's, and so do the 11 committed checker issue-path probes.
- The option-level showcase profile on the no-profile fixture equals upstream's environment-driven showcase output.
- The ajv-oracle schema battery (14 cases) and all Js parity fixtures pass.

## Phase 2 — erd/grid, sequence, lifecycle, class, tree, timeline, waterfall renderers

- All 26 phase-2 parity rows are byte-identical: the 10 upstream goldens, 2 Node-minted example goldens and 14 fixture goldens.
- The erd banded grid equals upstream's `erd/grid.mjs` on every row of its fixture, and the checker report on every new golden equals upstream's.
- Every phase-2 renderer's failure receipts equal upstream's diagnostics.
- The class, tree, timeline and waterfall layout reports equal upstream's `--layout-json`, and the nine golden.mjs schema cases pass.

## Phase 3 — workflow and dataflow renderers

- 38 phase-3 rows of `ParityTests.Render_is_byte_identical_to_upstream` (14 dataflow, 24 workflow), 70 rows in all. Every
  phase-3 golden is byte-identical to upstream's except `first-draft.mixed-port-recovery`, which differs only in one Han
  label's word break (see the word-break deviation in [`deviations.md`](deviations.md)). That case is a separate fact that pins the difference.
- Among them are the two upstream goldens (`dataflow-product-analytics.html`, `workflow-agent-tool-call-rendered.html`)
  and the Node-minted `event-stream`, `holiday-planning` (zh-CN), `incident-response` and `release-delivery`.
- 24 workflow receipts equal upstream's `--layout-json` (`WorkflowReceiptTests`), plus one for the quality option.
- 20 failure receipts equal upstream's diagnostics: 14 workflow (`wf-*`) and 6 dataflow (`df-*`), supported fixes included.
- Fixtures against Node: `word-breaks` 1601 rows, `label-capacity` 24 (14 label sizes, 10 blocked-label wraps),
  `joint-label-routing` 9 (plus the unchanged-input fact) and `workflow-model` 220 rows over the workflow model functions.
- A workflow render returns the compiler receipt as `RenderResult.Layout`, which is upstream's `--layout-json` output.
  A dataflow render returns `null` there.

## Phase 4 — erd renderer and repository evidence

- 16 erd rows of `ParityTests.Render_is_byte_identical_to_upstream` are byte-identical: the two upstream examples
  (`erd-orders`, `subscription-billing`) and 14 Node-minted goldens (three first-draft diagrams, i18n in five locales,
  three label-capacity variants, and `orders` with lanes, seven domains and the standard crossing profile).
- 16 erd layout reports equal upstream's `--layout-json` (`ErdTests`).
- 11 erd failure receipts equal upstream's diagnostics. An entity left unplaced by a labelled relationship fails with
  `internal/unclassified`; that one is pinned by code only (see the erd deviation in [`deviations.md`](deviations.md)).
- Repository evidence: 25 scenarios (`RepositoryEvidenceTests.Verify_matches_upstream`) equal the receipts and payloads
  Node produced against the fixture repo (`tests/fixtures/evidence/evidence-repo.fi`, a git fast-import stream pinned to
  one HEAD), plus the git-absent receipt and 8 integration facts.
- 13 evidence render rows (`ParityTests.Evidence_render_is_byte_identical_to_upstream`) cover per-type goldens with
  source badges and payloads, and one workflow failure receipt carries the evidence.
- `RepositoryLocation` equals `parseRepositoryRemote` on 213 fixture rows, and the Js URI helpers equal V8 on 71 rows
  (`js-uri.json`).

## Phase 5 — CLI, receipts, sidecars, lock and journal, Playwright browser and visual gates

- The `archify` CLI (`src/Archify.Net.Cli`) reproduces upstream's commands, messages, receipts and exit codes. Its expected values
  are fixtures minted by running upstream's `bin/archify.mjs` (`tools/capture-cli-fixtures.mjs`), compared after masking
  paths, receipt ids, timestamps and the Chromium executable path.
- `browser-check` and `visual-check` run upstream's measurement scripts, embedded verbatim, in Playwright Chromium. The real-browser
  receipts equal upstream's on all ten diagram types.
- `finalize` (deliver, check, browser-check) was run on all 25 upstream examples at both quality profiles, 50 runs. The C# outcome
  equals Node's on every run: exit code, `ok`, `failedStage`, gates, diagnostic codes and the artifact sha256.
- **Upstream itself fails 4 of the 25 examples** (`async-job-roundtrip`, `event-stream`, `incident-response`, `release-delivery`).
  At `--quality standard` they fail browser-check with `viewer/viewport-overflow`; at `--quality showcase` (the default) they fail
  deliver with `composition/viewport-height`. The port fails them in the same places. So 21 of 25 pass at each quality, in C#
  and in Node. This is tracked as card UPSTREAM-001 (CARD-2181).

## Phase 6 — MCP server and SKILL.md

- `src/Archify.Net.Mcp` is the `archify-mcp` stdio MCP server (`ModelContextProtocol` 2.2.0), exposing `archify_guide`,
  `archify_validate`, `archify_render` and `archify_finalize` in-process over `Archify.Net.Cli`.
- `skill/archify/` is the self-contained agent skill package (`SKILL.md`, the 7 supported `references/*.md` files with
  `node bin/archify.mjs` replaced by `archify`, the 13 `schemas/*` files and the `examples/**/*.json` files: 40 at v3.3.5, 43 at v3.5.0).
- `tests/Archify.Net.Mcp.Tests` tests the 4-tool catalog, `archify_guide`, `archify_validate` (including `--layout-json`),
  `archify_render` (byte-identical HTML output), `archify_finalize` with real headless Chromium and with Chromium unavailable,
  the `StdioClientTransport` subprocess smoke test and `skill/archify/` parity.

## PORT-007 — re-pin to upstream 3.2.0 (explainer excluded)

- `upstream/` and every fixture and golden are re-minted from tag `v3.2.0` (commit `208acba8`); both capture scripts are
  deterministic across two runs.
- New parity rows: timeline wall-clock ticks across DST (New York fall-back and spring-forward hours, Lord Howe's 30-minute
  shift, a round trip) and millisecond clock labels; waterfall `timeNumber` precision (a V8 table plus epoch offsets, a crowded
  axis, an endpoint shift and zero durations); erd trunk bridges blocked by an unrelated route, a wide route and an earlier
  bridge, bridges that survive nearby strokes (vertical and horizontal), and a horizontal blocked bridge; the new `ar` locale
  catalog; the `schema_version: 1` migration fallback with `semanticChecks`; git values that keep trailing spaces.
- CLI: finalize receipts and summaries carry `browserCheck`, `--browser-check` is accepted, and `--writing` is parsed as
  upstream parses it (see the explainer entry in [`deviations.md`](deviations.md)).

## PORT-008 — Pele charts

- `ExplainerCharts` (`src/Archify.Net.Core/Explainer`, over the Pele port in `src/Archify.Net.Core/Pele`) is compared
  byte for byte with archify 3.2.0's `explainer/charts.mjs` and its vendored Pele 1.3.0. Every expected value is a golden
  Node minted (`node tools/capture-fixtures.mjs`, charts section); two capture runs give the same hash.
- `ChartParityTests`: 2226/2226 at `2c68fd8`. That is 2191 `Matches_node` rows (the seeds equal to Node, plus one fuzz
  row per type) and 35 facts and theory rows that pin the stated deviations and the test method.
- Per group:

| Group | Seeds | Equal to Node | Deviation rows, each pinned by a fact | Fuzz cases | Fuzz cases that differ by a stated deviation |
|---|---|---|---|---|---|
| data | 80 | 79 | 1 | | |
| wrapper | 22 | 20 | 2 | | |
| pie | 116 | 113 | 3 | 1,000 | 79 |
| xychart | 468 | 410 | 58 | 1,000 | 80 |
| quadrantChart | 431 | 382 | 49 | 1,000 | 69 |
| sankey | 342 | 279 | 63 | 1,000 | 155 |
| radar | 473 | 444 | 29 | 1,000 | 74 |
| venn | 484 | 432 | 52 | 3,000 | 119 |
| lines | 73 | 10 | 63 | | |
| fixes | 59 | 17 | 42 | | |

- `data` is `chartFromData`, `wrapper` the fence-type redirects, `lines` the error-line remap and `fixes` the final wave's
  rows. A deviation row's fact compares it with a `-reference` row, a pinned message or a pinned output; see the
  "Pele charts (PORT-008)" section of [`deviations.md`](deviations.md#pele-charts-port-008). Each differing fuzz case is
  listed with its reason and its port output is pinned.
- `JsMathTests`: sin, cos, acos, atan2 and log10 equal V8 bit for bit on the fixture and on a 1,000,000-case run; pow
  equals Windows Node on the domain Pele reaches.
- The venn Q1 probe grid (1,386 probes) equals upstream with the Q1 fix written in.
- Test totals at `2c68fd8` (`dotnet test`, Browser category included): Core 5288, Cli 964, Mcp 13, 0 failed, 0 warnings.
- Re-pin note: Pele upstream is now at 1.9.0, while archify 3.2.0 vendors 1.3.0. A future archify re-pin of Pele is its
  own card.

## PORT-009 — the explainer type

- Ported: parser, validator, preparation, renderer, checker and panel patch (`src/Archify.Net.Core/Explainer`); the CLI's
  `validate`, `deliver`, `render`, `check`, `patch` and `finalize` on explainer drafts and the explainer browser gate
  (`src/Archify.Net.Cli`); the `archify_patch` MCP tool and the `writing` / `browserCheck` parameters; `skill/archify/SKILL.md`
  re-derived from the 3.2.0 skill (the explainer description, the `[archify explainer: ...]` mode rules and Output lines).
- Parity: every expected value is a golden Node minted from upstream 3.2.0 (`tools/explainer-seeds`, `node
  tools/capture-fixtures.mjs`, and `node tools/capture-cli-fixtures.mjs` for the CLI). Pages are compared byte for byte except
  their gzip payloads, which are compared inflated (Decision 1). Stated deviations, fixed upstream defects and the parked cases
  (card PORT-013, CARD-2523) are in [`deviations.md`](deviations.md#explainer-port-009). Both captures give the same hash on a
  second run, and `git status --porcelain tests/` is empty after a re-capture.
- Showcase: `showcase/explainer/` holds the four upstream cases (`first-rental`, `p99-tail-latency`, `tls-first-visit`,
  `finalize-delivery`) rendered by the port with `archify deliver explainer <case>.archify.md <case>.html --quality standard`,
  served by GitHub Pages (https://mbrekhof.github.io/Archify.Net/showcase/explainer/). Upstream's `first-rental`,
  `p99-tail-latency` and `finalize-delivery` are Chinese; the showcase drafts are English translations (TRANS-001).
  At v3.3.5 (PORT-033) the drafts follow upstream's changed v3.3.5 cases; the `showcase` golden is Node's render of the same
  draft, and the committed page is the port's render at its public defaults (`Showcase_pages_are_the_ports_render_of_their_drafts`).
  The Chinese originals stay in the `cases` group.
- Browser gate: compared with upstream by verdicts, group statuses and diagnostic codes (`Verdicts_match_node`). At v3.2.0,
  of upstream's four case drafts only `tls-first-visit` passed `finalize explainer --browser-check`; the other three failed on
  `explainer/browser-readability` (small workflow text), in upstream on its default Chrome as in the port (UPSTREAM-015,
  unfiled). At v3.3.5 the four English showcase drafts pass it except `first-rental`, which fails
  `explainer/browser-readability` in the port and in upstream alike (PORT-033, 2026-12-17).
- Test totals (`dotnet test`, Browser category included): Core 6390, Cli 1058, Mcp 17, 0 failed, 0 warnings. Without the
  Browser category: Core 6390, Cli 985, Mcp 14. (TRANS-001 added the four `showcase` parity rows; PERF-003 the 46 `perf3-*` and `WorkflowProbeTests` rows; UPSTREAM-002 the 21 `sidecar-failure` rows; PORT-013 the `validate/portable-output-component-bytes` and `check/revision-child-html-number` rows and `Image_header_with_high_bit_bytes_is_refused`.)

## PORT-014 to PORT-034 — re-pin to upstream 3.3.5

- `upstream/` and every fixture and golden are re-minted from tag `v3.3.5` (commit `9045d283`); `upstream/UPSTREAM.md` lists
  what was not copied (Code Analysis, stories, PR review packs). The chain plan is
  `docs/superpowers/plans/2026-12-14-port014-upstream-335.md`; each card's plan, outcome and reviews are linked from it.
- New parity groups: the `v335` manifest (example inputs, drilldowns, `ru`/`th`, auto layout), `v335-svg` (seed inputs per
  chain card, SVG compared byte for byte), `v335-diagnostics` (the real CLI's JSON receipts, verified repair included), the
  C14 receipts (`C14ReceiptTests`), and fixtures for the shared layer, the class/ERD router, change marks and the dataflow model.
- One `v335-svg` row (`v335-han-note`) needs the OS dictionaries and is compared on Windows only (`ParityTests.HostDeviationSvgs`, WB-001).
- Test totals at the close (`dotnet test`, Browser category included): Core 7272, Cli 1156, Mcp 17, 0 failed. Without the
  Browser category: Core 7272, Cli 1066, Mcp 14.

What came with 3.3.5 (the README list at the time):

- **Automatic architecture layout.** `"layout": {"mode": "auto"}` places components and routes relationships for you; a
  new architecture needs no coordinates. Hand-placed layouts still work as before.
- **Change review.** Elements of all ten diagram types take `change` (`added`, `modified`, `removed`,
  `unchanged`) to draw a before/after superset, with removed elements kept as ghosts, and `emphasis` to make an element
  read first without relying on colour.
- **Cross-diagram navigation.** In architecture, workflow, sequence, dataflow and lifecycle, a node's `href` or
  `drilldowns` links to sibling diagrams (overview → module → detail), and
  `meta.parentHref` gives the child a Back control.
- **Node explanations and payloads.** Architecture, workflow, sequence, dataflow and lifecycle nodes take an optional
  `explanation` the Viewer shows on demand; sequence messages and dataflow flows carry an optional JSON payload.
- **Layout reports for every type.** `validate --layout-json` now covers all ten types, `validate --json --with-layout`
  adds the report to a passing receipt, and `archify_validate` has `withLayout`.
- **Verified repair.** A failing diagnostic can carry `evidence.verifiedRepair`: a candidate edit the renderer has already
  re-rendered and checked, with the condition it rests on. An agent still confirms it matches the author's intent.
- **Better routing.** A new architecture router, the ERD and class relationships moved onto it, and reworked workflow and
  dataflow layout. ERDs on an automatic grid size tables to fit their fields.
- **Explainer and checker at 3.3.5.** The explainer pages, `patch` and the artifact checker follow upstream 3.3.5; the
  checkers read HTML through AngleSharp.
- **More locales and examples.** Russian and Thai Viewer locales, and eight new example inputs (`checkout-ledger`
  architecture, ERD and sequence; five drilldown diagrams).
- **Skill.** `skill/archify/SKILL.md` follows the 3.3.5 skill: an explainer page is offered for complex answers and made
  when asked, unless a `[archify explainer: ...]` rule says otherwise.
- **Licence and page defaults.** Archify is Apache-2.0 since 3.3.x and so is the port. Pages carry the port's own notices,
  and no feedback footer unless the input sets `meta.feedback_links: true`.

## PORT-040 — Code Analysis C1: the engine and `code-analysis check`

- `archify code-analysis check` runs in the port with facts read from `--facts <raw-facts.json>` (no extractors yet). Project
  `src/Archify.Net.CodeAnalysis`: config, module graph, every rule but duplicate code, review and baseline, overview,
  diagram alignment, the receipts and the `--out` lock with its atomic publish. Plan:
  `docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md`; deviations: `docs/deviations.md`, "Code Analysis (PORT-040)".
- Parity: `tests/fixtures/code-analysis` holds 53 cases minted from upstream v3.3.5 by
  `tools/capture-code-analysis-fixtures.mjs` (a re-mint is byte-identical). `CodeAnalysisReplayTests` replays all 77 command
  runs and their 72 written files byte for byte; stage tests compare 12 module graphs, 12 findings, 14 reviews, 7 baselines
  and 14 overviews.
- Test totals (`dotnet test`, Browser category included): Core 7272, Cli 1323, Mcp 17, 0 failed. The code-analysis tests are
  167 of the Cli total.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-17-PORT-040/`). Leftovers below the
  realistic-input bar: PORT-046.

## PORT-041 — Code Analysis C2: external diagnostics

- `external.sources` in the config imports saved SARIF 2.1.0, ESLint, Ruff and GitHub review reports into the findings of
  `archify code-analysis check` (`src/Archify.Net.CodeAnalysis/External/`). Plan:
  `docs/superpowers/plans/2026-12-19-port041-code-analysis-c2.md`; deviations: `docs/deviations.md`, "Code Analysis (PORT-040)".
- Parity: 16 new cases in the group `external` (118 command runs), 69 cases, 195 runs and 153 written files in total, all byte
  for byte. `units.json` compares URL resolution, line fingerprints, source decoding and the SARIF formats with upstream's own
  functions. The external branches that PORT-040 had ported without a golden (review, receipt, overview) are covered now.
- Test totals without the Browser category: Core 7272, Cli 1259 (193 code-analysis), Mcp 14, 0 failed.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-041/`).

## PORT-042 — Code Analysis C3: `prepare` and the analysis page

- `archify code-analysis prepare` writes upstream's offline analysis page from a facts file, standalone or on a delivered
  architecture diagram (`src/Archify.Net.CodeAnalysis/Page/`). Upstream's browser code is embedded; the C# side builds its data.
  Plan: `docs/superpowers/plans/2026-12-19-port042-prepare-page.md`; deviations: `docs/deviations.md`, "Code Analysis (PORT-040)".
- Parity: 33 new cases in the group `prepare` (56 command runs), 102 cases and 251 runs in total. Pages are compared whole, with
  the embedded assets and the delivered diagram replaced by a name or a hash on both sides. Masked: delivery ids, the temporary
  input name and the owner identity.
- Looked at in Chromium, light and dark, standalone and with a diagram: no console errors, Atlas and Atlas 3D draw.
- Test totals without the Browser category: Core 7274, Cli 1307, Mcp 14, 0 failed.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-042/`).

## PORT-043 — Code Analysis C4: C# repositories

- `check` and `prepare` read a C# repository without `--facts` (`src/Archify.Net.CodeAnalysis/Extract/`: `CSharpAdapter.cs`,
  `CSharpFunctions.cs`), with one Roslyn compilation and no restore or build. Upstream has no C# adapter, so there are no goldens:
  `CodeAnalysisCSharpTests` has hand-checked trees. Plan: `docs/superpowers/plans/2026-12-19-port043-csharp-adapter.md`; limits:
  `docs/deviations.md`, "Code Analysis (PORT-040)".
- Cross-check: for `GitRunner`, `SourceText` and `Glob` of this repository the adapter's referring files are exactly those of
  mcpRoslyn's `find_references` (6, 4 and 5 files).
- Run on five repositories of 121 to 1,026 C# files: 3 to 21 seconds, no parse errors, at most 10 references to a name of the
  tree left unresolved (against 877 to 18,249 resolved).
- `internal-leak` is off for `csharp` and declared languages.
- Test totals without the Browser category: Core 7274, Cli 1314, Mcp 14, 0 failed.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-043/`).

## PORT-044 — Code Analysis C5: skill, documents, merge

- `skill/archify/SKILL.md` has a Code Analysis section (when to use it, C# directly, other languages with `--facts`, how to read
  the exit code and the limits); the hand-over README has the command. `SkillPackageTests` follows.
- Review: Mistral Vibe, one implementation round (`docs/reviews/2026-12-19-PORT-044/`); a document card has no plan of its own.
- The chain is merged into `master` with this card. Open on their own cards: PORT-037, PORT-038, PORT-039, PORT-045, PORT-046.

## PORT-038 — Code Analysis: `task`, questions about a function, `verify-change`

- `archify code-analysis task` (`--finding`, `--verify`, `--question`) and `verify-change` run in the port (`TaskRun.cs`, `Question.cs`,
  `Page/Evidence.cs`, `Page/AiTask.cs`, `Page/Verification.cs` in `src/Archify.Net.CodeAnalysis`). The C# extractor writes the calls of
  every method (`Extract/CSharpCalls.cs`). Plan: `docs/superpowers/plans/2026-12-19-port038-task-question.md`; limits:
  `docs/deviations.md`, "Code Analysis (PORT-040)".
- Parity: 36 new cases (groups `task`, `question`, `change`), 138 cases and 400 command runs in total. Questions run through upstream's
  own code with a short list of edits that admit C# and declared languages. The C# bindings are hand-checked in `CodeAnalysisCSharpTests`.
- Cross-check: the callers of `GitRunner.Run`, `SourceText.RealPath` and `Ca.FactsSnapshotId` in this repository are exactly those of
  mcpRoslyn's `find_callers` (14, 11 and 3 calls).
- Run on five repositories of 121 to 1,026 C# files: 4 to 31 seconds (3 to 21 before the calls), facts files of 4 to 52 MB, 4,098 to
  62,050 calls. Where NuGet types carry most calls, many stay unbound: 79% in ContextBoard, 4% in this repository.
- Not ported: `task --base-root`, a question over two checkouts (PORT-047).
- Test totals without the Browser category: Core 7274, Cli 1358, Mcp 14, 0 failed.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-038/`).

## PORT-037 — Code Analysis: the live page

- `archify start` and `code-analysis serve` run in the port (`Page/Serve.cs`, `Page/Snapshot.cs`; `Page/Prepare.cs` split into a session
  and its runs, which the server and `prepare` share). Plan: `docs/superpowers/plans/2026-12-19-port037-start-server.md`; limits:
  `docs/deviations.md`, "Code Analysis (PORT-040)".
- A passing `finalize architecture` with `--repo-root` offers the command again (`codeAnalysisOffer`), for C# repositories.
- Parity: the group `serve`, 100 requests in six sequences to upstream's own server (guards, tasks, reviews, a diagram, a damaged view,
  Chinese). Status, type, body and written files are equal. One more `prepare` case holds the refused arguments.
- Browser: the live page in Chromium, with and without a diagram, dark and light: analyze, copy a task, accept, re-analyze after an edit.
- Run on this repository (31 seconds, a page of 16.8 MB) and on XafHeadless (5 seconds). A killed server does not block the next run.
- Not run on Linux or macOS.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-037/`).

## PORT-048 — Code Analysis: any language a facts file declares

- A facts file may name any language. One rule (`Languages.cs`) covers every id outside upstream's seven and `csharp`: structural cycles,
  no import-time claims, its id as its name, and questions about calls (`declared-calls-v1`). Plan:
  `docs/superpowers/plans/2026-12-19-port048-declared-languages.md`; for producers: `docs/deviations.md`, "More languages".
- The page no longer calls the dependencies of other languages "Java" (UPSTREAM-020).
- Parity: every case minted again; the question cases run through upstream's own code with the edits of `QUESTION_EDITS`. The case
  `question/declared` uses a made-up language.
- Browser: the page of a declared language, dark and light, and the four tests of the live page. The rest of the category did not run.
- Test totals without the Browser category: Core 7274, Cli 1385, Mcp 14, 0 failed.
- Reviews: Mistral Vibe, a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-048/`).

## MCP-002 — `archify_get_template` and inline documents

- `archify_get_template` returns a valid starting document per diagram type, and `archify_validate`, `archify_render` and
  `archify_finalize` take the document in the call. Plan: `docs/superpowers/plans/2026-12-27-mcp002-template-and-inline.md`.
- All ten templates pass showcase validation and the Chromium gate; with every text at its budget, in ASCII and in Chinese, they
  pass showcase validation.
- Tests: Mcp 69 (13 of them in Chromium), 0 failed. Core and Cli did not change and were not run.
- Reviews: Gemini, a plan round and an implementation round (`docs/reviews/2026-12-27-MCP-002/`).

## PORT-049 to PORT-070 — re-pin to upstream 3.5.0

- `upstream/` and every fixture and golden are re-minted from tag `v3.5.0` (commit `e34325a0`). The chain plan is
  `docs/superpowers/plans/2026-12-31-port049-upstream-350.md`; the plan of each card is in the same folder, its reviews are in `docs/reviews/`.
- 1,792 tests were red after the first card. Every later card turned its own rows green, and no green test turned red on the way.
- New parity groups: `v350-svg` and its receipts (seeds per renderer, `tools/v350-seeds/`, whose README says which conditions no seed pins),
  `guide --draft`, layout report v2, chart series and labels, `zh-TW` pages and live page.
- Not ported: see [`deviations.md`](deviations.md#re-pin-to-v350-port-049). Defects of upstream that the port does not copy: UPSTREAM-022 to -027, in
  the same file.
- Showcase: `finalize-delivery` is a translation of upstream's rewritten v3.5.0 draft; the other three drafts did not change. With
  `finalize explainer --browser-check`, `finalize-delivery` and `tls-first-visit` pass. `first-rental` and `p99-tail-latency` fail
  `explainer/browser-readability` (text below 10 px), in upstream with the same messages.
- Test totals at the close, without the Browser category: Core 8137, Cli 1541, Mcp 48, 0 failed. Browser category, complete: Cli 108, Mcp 13, 0 failed.
- Reviews: Gemini, a plan round and an implementation round per card.
