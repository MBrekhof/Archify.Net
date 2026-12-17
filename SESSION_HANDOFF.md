# Session handoff — Archify.Net

Updated 2026-10-25: PORT-008, PORT-009 (the explainer type), TRANS-001 (English showcase drafts), CARD-2529 (patched explainer receipt/sidecar input path), PORT-012 (`#2396`, all PORT-008 deferred test/tooling/code minors and parked items) and PORT-013 cherry-picks (P2, P13) are merged and pushed on `master` (`1028558`).

Updated 2026-12-02: PORT-013 (`39b13e6`) is done and on `master`; see its section below.

Updated 2026-11-26: PERF-003 (`7fd83fe`, `d603770`) and UPSTREAM-002 (`349c5a7`) are done and on `master`; see their sections below.

Updated 2026-12-15: **PORT-014 (C1 of the re-pin to upstream v3.3.5) is done on the integration branch `repin-335`**, and
PORT-020 (C2, the shared layer), PORT-021 (C3, six renderers) and PORT-022 (C4, architecture without auto) followed the
same day; the chain continues with PORT-023 to PORT-033. See "State: the re-pin to v3.3.5" directly below. `master`
stays on v3.2.0 parity until that branch is green.

Updated 2026-12-16: PORT-023 (C5, ERD and class relationships), PORT-024 (C6, workflow), PORT-025 (C7, dataflow)
PORT-026 (C8, change marks) and PORT-027 (C9, layout reports) are done on `repin-335`, then PORT-028 (C10), PORT-031
(C13), PORT-029 (C11) and PORT-030 (C12); the chain continues with PORT-032 (C14).

Updated 2026-12-17: PORT-032 (C14, verified repair) is done on `repin-335`; only C15 (PORT-033) is left.

Updated 2026-12-17 (later): PORT-034 (the port's own notices block, decision 3) is done on `repin-335`. Pages carry the
repo-root four files; the test assemblies switch to upstream's through `SoftwareNotices.Override` (set in each
`UpstreamDefaults`), so goldens and receipts stay Node's. The four `showcase/explainer` pages were re-rendered. Plan:
`docs/superpowers/plans/2026-12-17-port034-notices-block.md`; reviews `docs/reviews/2026-12-17-PORT-034/` (Vibe 0/0/0
twice). Red unchanged: Core 2 of 7,274, Cli 1 of 1,067, Mcp 2 of 14 (Category!=Browser). Next: PORT-033 (C15).

## State: the re-pin to v3.3.5 (PORT-014, PORT-020 to PORT-022 done 2026-12-15, PORT-023 to PORT-031 2026-12-16, PORT-032 2026-12-17; PORT-033 open)

- The re-pin to archify v3.3.5 (commit `9045d283`) is a chain of fifteen cards, C1 to C15, on the integration branch
  `repin-335`. Plan with the chain: `docs/superpowers/plans/2026-12-14-port014-upstream-335.md`; its last section maps
  C2..C15 to the board cards PORT-020..PORT-033 with the red rows each one turns green. Martin's nine decisions are in
  the plan and on PORT-014. Each later card gets its own plan and plan review when it starts.
- **C1 (PORT-014) is done on `repin-335`:** `90970d5` (`upstream/` re-copied), `2788fdf` (Apache-2.0 licence files, the
  software-notices block), `8951100` (template FEEDBACK / DIAGNOSIS blocks, `EXPLANATIONS_DATA` / `PAYLOADS_DATA` filled
  empty, feedback footer off by default, `ru` and `th`, usage text), `cdab229` (capture tooling for v3.3.5 and every
  fixture re-minted), `2cd5e8b` (notices block on the contact sheet, two capture gaps), `9fb5ac4` (hand-written
  expectations), `ccdb20e` (capture gaps from the second implementation review). Reviews: `docs/reviews/2026-12-14-PORT-014/` (plan 2/8/1
  all taken; implementation Mistral Vibe 0/0/1, Fable 0/4/0 all taken).
- **The branch is red by design: 892 of 7,706 tests** (Core 628, Cli 261, Mcp 3), every row mapped to a chain card. The
  work list is `.superpowers/sdd/2026-12-14-port014/red-list.md` with `red-cli.md`, `red-explainer.md` and `red-raw.md`
  beside it (git-ignored workspace; the counts per card are also in the plan and on each card). `master` stays on v3.2.0
  parity and green until the branch is green.
- `C:\projects\archify` is checked out detached at `v3.3.5`. Both capture scripts are deterministic at this commit:
  `node tools/capture-fixtures.mjs` (about 15 minutes) and `node tools/capture-cli-fixtures.mjs` (about 25 minutes, needs
  the Playwright headless shell). New in the capture: `taggedImport` (in-memory edits of upstream modules by anchor,
  through `module.registerHooks`), the `v335` group with `tests/fixtures/diagrams/v335-manifest.json` (each row names
  its chain card), the folded `sidecar-failure` group.
- Test seam for decision 8: `TemplateWriter.FeedbackLinksWhenAbsent` is `false` in the port; each test assembly switches
  it on in `UpstreamDefaults.cs` so that goldens stay Node's output.
- **C2 (PORT-020, the shared layer) is done on `repin-335`:** `5ac92ab` (repository evidence), `a380907` (leaf
  functions), `13cc108` (plan and plan review), `b9ec4f0` (diagnostics, load gates, the explanations / payloads data
  blocks), `366642e` (svg-semantics drilldowns), `b7f46f7` (geometry), `d90fece` (legend), `2f3de04` (route-crossings),
  `8093ad1` (svg-tags subset), `d0a80ef` (arrowhead), `0f4a531` (route-proposal-clearance), `a291ca4`
  (automatic-labels), `725e78e` and `14bd5e4` (review fixes). Plan: `docs/superpowers/plans/2026-12-15-port020-shared-layer-335.md`.
  Reviews: `docs/reviews/2026-12-15-PORT-020/` (plan 0/18/4; implementation Mistral Vibe 0/2/3, Fable 0/2/1).
  Every shared module has a fixture in `tests/fixtures/js/` read by `SharedLayerTests` (32 tests);
  `node tools/capture-fixtures.mjs --shared-only` re-captures only those in seconds. What C2 left for later cards is
  written on PORT-022 (the architecture-only options of `placeAutomaticLabels`), PORT-026 and PORT-032.
- **Red after C2: Core 618 of 6,586, Cli 258 of 1,149, Mcp 3 of 17.** One test has more red rows than after C1:
  `ParityTests.Invalid_diagram_diagnostics_match_upstream_receipt` (0 to 1), green at C14. `red-raw.md` was written
  before `ccdb20e`, so it lacks four Cli rows that commit added (`arguments/validate-with-layout-*` 3, C9;
  `finalize/no-update-notice-json`, C4).
- **C3 (PORT-021, six renderers) is done on `repin-335`** (2026-12-15): `f729d84` (plan and plan review), `4317b5d`
  (reference candidates, emoji classes, `validateTranslations`), `8badd9f` (90 C3 fixture rows), per type `0f719e0`
  waterfall, `206d0e4` timeline, `c20ac3a` sequence, `ed4dcb9` class, `f0e64fd` tree, `0260048` lifecycle, then
  `168bb29` (shared `ArchifyNet.RenderDiagramHtml`), `62066c3`, `c9b12ba`, `bda6187` (review fixes). Plan with its
  outcome: `docs/superpowers/plans/2026-12-15-port021-six-renderers-335.md`. Reviews `docs/reviews/2026-12-15-PORT-021/`
  (plan 1/6/1; implementation Mistral Vibe 0/1/3, Fable 0/2/0). The six type tasks ran in parallel worktrees under
  `.claude/worktrees/agent-*` (removed with their branches 2026-12-15; their commits are cherry-picked).
- **Red after C3 (Category!=Browser unless noted): Core 527 of 6,691, Cli 172 of 1,060, Cli browser 43 of 89, Mcp 3 of
  14.** Two C3 rows stay red: `v335-showcase-offset-seconds` (follows TZ-001, still open) and `v335-han-note`
  (WB-001, CARD-3587: Martin chose (a) 2026-12-15, ICU `ubrk` on Windows, today's tokenizer elsewhere; not built yet). What C3 left for C5, C11 and C14 is written on PORT-023, PORT-029, PORT-032.
- **Comparing failure lists:** theory names carry truncated path arguments, so compare per (method, first argument)
  with counts, never as sets of names; and a list from another worktree differs in its paths.
- **C4 (PORT-022, architecture without `layout.mode: "auto"`) is done on `repin-335`** (2026-12-15): `6f73e96` (plan and
  plan review), `d97293f` (fixtures: 38 seeds in `tools/v335-seeds/C4.json`, `architecture-router.json`, the
  `v335-diagnostics` manifest and goldens), `95901f0` (`AutomaticLabels` architecture options), `00529b0` (v3.2.0 router
  renamed `Routing320`, kept for class and ERD until C5), `8eafe99` (v3.3.5 router), `7a2b480` (compiler, boundaries,
  composition, placement subset, output; `ArchitectureRenderer.cs` is now only the entry), `ef6db0e` (validation),
  `fc5018b` (diagnostic goldens captured inside a recording), `ebb4e18` (review coverage seeds, 47 seeds now). Plan with
  its outcome: `docs/superpowers/plans/2026-12-15-port022-architecture-non-auto-335.md`. Reviews
  `docs/reviews/2026-12-15-PORT-022/` (plan Vibe 0/2/1; implementation Vibe 0/0/0, Fable 0/2/2). `layout.mode: "auto"`
  throws `NotSupportedException` naming PORT-031 until C13. Tasks 2 and 3 ran in worktrees under `.claude/worktrees/`
  (removed with their branches; fast-forwarded). The Agent tool's `isolation: "worktree"` cut its worktrees from `master`,
  not from the current branch: make worktrees by hand (`git worktree add -b <b> .claude/worktrees/<b> repin-335`).
- **Red after C4: Core 508 of 6,800, Cli 150 (all categories), Mcp 2.** No test turned red. Every C4 row is green.
- **C5 (PORT-023, ERD and class relationships on the v3.3.5 router) is done on `repin-335`** (2026-12-16).
  - Commits:
    - `e4ff95b`: plan and plan review;
    - `061abf8`: Tasks 1 and 2. 19 seeds in `tools/v335-seeds/C5.json` and `tests/fixtures/js/class-erd-router.json`,
      replayed by `ClassErdRouterTests`; plus the class/ERD `createRouter` options, `Router.Ports` and `typeOwned`;
    - `f9b0087`: class `planClassRelationships`;
    - `8ca053c`: round 2 fixes;
    - `a162033`: ERD re-ported as `partial class ErdCompiler` in `Erd/ErdLayout.cs`, `ErdRouting.cs`, `ErdSvg.cs` and
      `ErdValidation.cs`, with `ErdRenderer.cs` now only the entry. Made in the hand-made worktree `c5-erd` and merged
      in `2513467`;
    - `4592711`: `Routing320.cs` deleted.
  - Plan with its outcome: `docs/superpowers/plans/2026-12-16-port023-erd-class-relationships-335.md`.
  - Reviews in `docs/reviews/2026-12-16-PORT-023/`:
    - plan, Vibe: 2/3/1;
    - implementation, Vibe: 0/2/0 and 0/0/0;
    - final, Fable: 0/0/1.
  - `erd-unplaced-labelled` is parity now: its deviation is gone.
- **Red after C5: Core 492 of 6,900, Cli 145, Mcp 2.** No test turned red.
- **C6 (PORT-024, workflow) is done on `repin-335`** (2026-12-16).
  - Commits:
    - `b867a00`: plan and plan review;
    - `37e0787`: Task 1, 31 seeds `tools/v335-seeds/C6.json` and the C6 capture loop with its two-path check;
    - `e6a58f6`: Task 2, layout;
    - `8293f41`: Task 3, gates and receipt;
    - `be81dcb`: Task 4, routing and retries (via the hand-made worktree `c6-layout`, merged in `7c910fb`);
    - `6d78b38`: Task 5, renderer warnings in Cli validate and deliver.
  - The C# files were patched, not re-ported: 171 of 250 upstream functions only moved.
  - Unlike C3 to C5, the port's v3.2.0 fix probing (`AcceptsFix`, the crossing and placement wrappers) stays until C14
    (plan decision 2).
  - Plan with its outcome: `docs/superpowers/plans/2026-12-16-port024-workflow-335.md`. The function map is
    `.superpowers/sdd/2026-12-16-port024/function-map.md`.
  - Reviews in `docs/reviews/2026-12-16-PORT-024/`: plan, Vibe 1/5/1; implementation, Vibe 0/0/0; final, Fable 0/0/1.
- **Red after C6: Core 390 of 6,934, Cli 134, Mcp 2.** No test turned red. The workflow rows still red are C9 (`ok`,
  `diagram_type`), C14 (`supportedFixes`, `verifiedRepair`) and C8.
- **C7 (PORT-025, dataflow) is done on `repin-335`** (2026-12-16).
  - Commits:
    - `5c0cb65`: plan and plan review;
    - `79d5470`: the re-port, made in the hand-made worktree `c7-dataflow`;
    - `b9151ed`: Task 1, 37 seeds `tools/v335-seeds/C7.json`, the C7 capture loop with its two-path check, and
      `tests/fixtures/js/dataflow-model.json` (the stage-row results and every bypass decision);
    - `da6edf5`: merge;
    - `fbe9434`: `DataflowModelTests` (53 rows).
    - `repin-335` was fast-forwarded to `fbe9434`.
  - Re-ported module by module, as the ERD was: one `partial class` per build, a file per upstream module. The bypass
    search recompiles the whole build per candidate. `DataflowCompiler.Automatic.cs` is gone.
  - No probe or repair code: gates at `discoverFixes: false`, everything else C14.
  - The spread-rows fallback verifies with the port's v3.2.0 `ArtifactChecker` (plan decision 3; noted on PORT-029).
  - `DataflowModelRecorder` is a test-only hook, null in every render.
  - Plan with its outcome: `docs/superpowers/plans/2026-12-16-port025-dataflow-335.md`. Function map, minimal inputs
    and the `Js.Sort` patch: `.superpowers/sdd/2026-12-16-port025/`.
  - Reviews in `docs/reviews/2026-12-16-PORT-025/`: plan, Vibe 0/4/2; implementation, Vibe 0/0/0; final, Fable 1/0/0,
    with 7,470 differential inputs. Its one finding is parked on PORT-035 (CARD-3592, Backlog): `Js.Sort` orders a
    NaN comparator result differently from V8. It is the same family as PORT-023 R4-1.
- **Red after C7: Core 380 of 7,024, Cli 134, Mcp 2.** No test turned red. The dataflow rows still red are C14
  (`df-unknown-endpoint`, `df-duplicate-node`: repair content) and C8 (`v335-change`, `v335-emphasis`).
- **C8 (PORT-026, change marks in all ten renderers) is done on `repin-335`** (2026-12-16).
  - Commits: `c5609fb` plan and plan review; `46dc01e` Task 0, `Shared/ChangeMarks.cs` and `change-marks.json`;
    `c288c69` Task 1, 83 seeds `tools/v335-seeds/C8.json`; renderers in three hand-made worktrees, T1 `77c9035`
    (architecture, workflow, sequence, dataflow, lifecycle), T2 `dc88e2f` `0af992d` `5994f8f` (ERD, class), T3
    `ef6993b` (tree, timeline, waterfall), merged in `e9951af`, `e160fae` and earlier; `c2dad55` router fixture rows.
    Worktrees and branches removed.
  - Two upstream class-marker defects are fixed in the port (known-deviation rows in `ClassMarkerDefinitionTests`,
    `docs/deviations.md`; UPSTREAM-018 CARD-3593, UPSTREAM-019 CARD-3594).
  - Plan with its outcome: `docs/superpowers/plans/2026-12-16-port026-change-marks-335.md`. Reviews in
    `docs/reviews/2026-12-16-PORT-026/`: plan, Vibe 0/5/2; implementation, Vibe 0/0/2. No Fable.
- **Red after C8: Core 351 of 7,126, Cli 119, Mcp 2.** No test turned red. The C8 rows still red: 3 render rows on
  auto layout (C13), 4 `layout/*` Cli rows (C9), 2 workflow `finalize --quality standard` Cli rows (C11).
- **C9 (PORT-027, layout reports) is done on `repin-335`** (2026-12-16): `59c20c4`. `--layout-json` for all ten native
  types (each renderer's own branch; dataflow, lifecycle and sequence through the new `LayoutReport.FromSvg`), reports
  lead with `ok` and `diagram_type`, `validate --json --with-layout`, the v3.3.5 explainer and `inspect` texts, MCP
  `withLayout`. Plan with its outcome: `docs/superpowers/plans/2026-12-16-port027-layout-reports-335.md`. Reviews in
  `docs/reviews/2026-12-16-PORT-027/`: plan, Vibe 0/2/0; implementation, Vibe 0/0/1.
- **Red after C9: Core 268 of 7,126, Cli 82, Mcp 2.** No test turned red. The validate rows still red are C11 (checker
  issues) and C14 (repair content); `Unclassified_render_failure_names_the_input` is stale since C5 (noted on PORT-033).
- **C10 (PORT-028, the HTML5 parser spike) is done** (2026-12-16): `b3339a3`,
  `docs/superpowers/plans/2026-12-16-port028-html-parser-spike.md`; scripts in `.superpowers/sdd/2026-12-16-port028/`.
  parse5 and AngleSharp 1.11.1 agree on tree shape and element start offsets on all 262 repository pages, but
  AngleSharp gives no position for `<svg>` and no end offsets, which `explainer/check.mjs` needs. **Martin chose D4
  (a) on 2026-12-16:** AngleSharp in Core plus a hand-written scanner for the missing offsets.
- **C13 (PORT-031, architecture `layout.mode: "auto"`) is done** (2026-12-16): plan and Outcome in
  `docs/superpowers/plans/2026-12-16-port031-architecture-auto-335.md`; reviews in `docs/reviews/2026-12-16-PORT-031/`
  (plan Vibe 0/3/1; implementation Vibe 1/1/3, the blocking one not reproduced). About 6,100 upstream lines, ported as
  Task P (main tree) and four parallel worktree tasks B, C, D1 and D2, then merged. All 21 auto rows are byte-identical:
  the 3 `v335-auto*` rows and 18 new `v335-c13-*` rows (`tools/v335-seeds/make-c13.mjs`: the 9 upstream examples as
  auto first drafts). **Red after C13: Core 265 of 7,144, Cli 82, Mcp 2.** No test turned red.
- **C11 (PORT-029: checker, viewer gate fields, finalize at v3.3.5) is done** (2026-12-16).
  - Commits: task B `f7b85b4` (merge `70bff7d`) and task A `be52ed0` (merge `d17b596`).
  - Plan and Outcome: `docs/superpowers/plans/2026-12-16-port029-checker-viewer-finalize-335.md`. Reviews: `docs/reviews/2026-12-16-PORT-029/` (plan 0/0/3, implementation 0/0/2).
  - AngleSharp 1.11.1 is now a Core dependency (`Shared/HtmlFragments.cs`, fragment decoding only).
  - export-svg was split off to PORT-036 (CARD-3595, Backlog). `codeAnalysisOffer` is not emitted (a row in `docs/deviations.md`).
  - The not-ported checker branches are listed on PORT-033.
  - **Red after C11: Core 262 of 7,144, Cli 52, Mcp 2.** No test turned red.
- **C12 (PORT-030, the explainer at v3.3.5) is done on `repin-335`** (2026-12-16).
  - Commits:
    - `41c18a6`: plan and plan review;
    - six tasks, each in a hand-made worktree, merged: A charts `c8a2a90`, B document `35750ef`, C page `c12e11c`,
      D checker `75be255`, F CLI and browser gate `5f8cf2c`, E prepare/sources/patch `5555d6a`;
    - `8766e22` and `96060c0`: two stale test facts (gzip level 6, the routing receipt);
    - `868bfb1`: showcase pages re-rendered, deviation rows;
    - `44ec72a`: round-2 fix (patch keeps the shorthand side tables).
  - The checker runs on an AngleSharp DOM view (`Explainer/ExplainerDomView.cs`). Offsets come from AngleSharp's
    `OnToken` stream, not from a hand-written scanner.
  - The four `showcase/explainer/*.html` pages are the port's render at the public default (no feedback footer). The
    test `Showcase_pages_are_the_ports_render_of_their_drafts` checks this. Node parity of the drafts stays in the
    `showcase` seed group. Re-translating the drafts is still PORT-033.
  - Plan with its outcome: `docs/superpowers/plans/2026-12-16-port030-explainer-335.md`. Ledger (skips, decisions):
    `.superpowers/sdd/2026-12-16-port030/ledger.md`. Reviews in `docs/reviews/2026-12-16-PORT-030/`: plan, Vibe
    0/4/1; implementation, Vibe 1/0/0 (reproduced, fixed).
  - Not-ported items (hostile input only) are on PORT-033; repair parts are on PORT-032.
- **Red after C12: Core 36 of 7,194, Cli 12, Mcp 2.** No test turned red. Every row left is C14 (repair content,
  including `prepare/dia-render-error` and the new `patch/md-replacement-shorthand-render-error`), the two C3 rows
  (TZ-001, WB-001), the stale `Unclassified_render_failure_names_the_input` (PORT-033) or C15 (the 2 Mcp skill rows).
- **C14 (PORT-032, verified repair) is done on `repin-335`** (2026-12-17).
  - Commits: `868562c` plan and plan review; `acbaa09` Task 0 (shared `Shared/ReferenceRepair.cs`, mutable
    `SupportedFixes` with `FixesOmitted`, `RebaseRepairIndex`, `RenderContext.ForCandidate`,
    `CloneDiagramWithBrandMarks`); six worktree tasks merged: A architecture `7740730`, B workflow `16b67f4`,
    C dataflow `e4f91c4`, D ERD and class `a65ecd9`, E sequence and lifecycle `3633965`, F tree, timeline, waterfall,
    explainer, finalize `f66692b`; Task H `a34cf1c`.
  - Task H: the v335 diagnostic goldens are now the real CLI's JSON receipts (one capture loop over the C4-C8 seeds), and
    `V335_architecture_diagnostics_match_upstream` asserts `supportedFixes` through `AssertReceipt`.
  - `Js.Sort` follows V8's small-array path below 64 entries (`ffcd433`): upstream's `compareAuthoredPointers` is
    inconsistent for prefix pointers, so a verified repair's primary depends on V8's order. 64 and up stays `OrderBy`
    (PORT-035, Backlog).
  - New seeds: `tools/v335-seeds/C14-<type>.json`, captured twice from the real CLI by `capture-c14.mjs` into
    `tests/fixtures/diagrams/c14-*`, replayed by `C14ReceiptTests` (50 rows); explainer seeds at the end of
    `tools/explainer-seeds/{prepare,patch}.json`.
  - Plan with its outcome: `docs/superpowers/plans/2026-12-16-port032-verified-repair-335.md`. Function maps and the
    wave ledger: `.superpowers/sdd/2026-12-16-port032/`. Reviews in `docs/reviews/2026-12-16-PORT-032/`: plan, Vibe
    0/1/2; implementation, Vibe 0/0/0.
- **Red after C14 (Category!=Browser): Core 2 of 7,271, Cli 1 of 1,066, Mcp 2 of 14.** No test turned red. Left: the two
  C3 rows (TZ-001, WB-001), the stale `Unclassified_render_failure_names_the_input` and the 2 Mcp skill rows (PORT-033).
- **Next in the chain:** C15 (PORT-033, close and merge to `master`; the merge needs Martin's go).
- **Background agents stall silently** when waiting on their own background runs (task A: about 6 hours on 2026-12-16).
  - Run a 20-minute stall check on agent worktrees (a cron job running the scratchpad's `stallcheck.py`; memory `background-agent-stall-watch`).
  - Tell agents to run their tests in the foreground.
- **Open with Martin:** (1) settled 2026-12-15 and built 2026-12-17 (PORT-034): the port emits its own notices
  block. (2) D4 settled 2026-12-16: (a). (3) TZ-001 (decides the Monrovia
  C3 row too). (4) UPSTREAM-018/019: Martin 2026-12-16 "not now"; one issue for both when he says so. (5) PORT-035
  stays parked (Martin 2026-12-16).

Martin's standing order for the arc: merge and push to `repin-335`; no deploy, no merge to `master`, no upstream
filing. Since 2026-12-16: **no Fable final review** (token budget) and **pragmatic mode**: realistic-input findings
only, small seed sets, one Vibe plan round and one implementation round, edge cases at most a line on a card.
External reviews run on Mistral Vibe since 2026-11-26 (Martin); the process and the wrapper are in `~/.claude/docs/external-review.md`,
and each card's record is in `docs/reviews/` (`summary.md` has one row per card).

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

1. DIST-001 (CARD-3304): a binaries-only hand-over package of the MCP server for use from Claude. It carries four open
   questions for Martin (ship the skill, include the CLI, which Claude client, which runtimes).
2. PORT-014 (CARD-3053): the re-pin to upstream 3.2.1, once it ships stable.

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
  Lao, Khmer and Myanmar runs split per grapheme (ICU uses a dictionary; visible in sequence notes and wrapped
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

Zone acceptance differs by host as well: ids the OS ICU list or `TimeZoneInfo` cannot resolve are rejected
(card TZ-001), and Windows without ICU accepts only UTC and fixed offsets (card TZ-002). Since GLOB-001 (`9f70132`), a host with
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
  - TZ-001: the 19 ids V8 accepts and the port rejects. A survey found that ICU `ucal_*` P/Invoke against Windows' `icu.dll` would fix
    them plus LMT and history. But Windows' ICU zone data is frozen at tzdata 2022g, so Africa/Cairo 2023+, America/Nuuk 2024+ and
    America/Asuncion 2025+ would go wrong, while Chihuahua, Ojinaga and Casablanca would go right. Options on the card:
    - (a) ICU on Windows;
    - (b) hybrid;
    - (c) keep as a stated deviation.

    Linux keeps `TimeZoneInfo` either way. Survey:
    `.superpowers/sdd/2026-10-15-cleanup-batch2/survey-tz.md`.
- **Parked:** TZ-002 (pre-1903 Windows / Server 2019 only; TZ-001's ICU route would cover `UseNls`). Revisit when a user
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
