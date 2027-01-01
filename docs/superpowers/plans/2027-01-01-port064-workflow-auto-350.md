# PORT-064: workflow with `layout.mode: auto` at v3.5.0 (chain card C15)

**Goal:** a workflow with `layout.mode: auto` gives the page, diagnostics and layout report that upstream v3.5.0 gives. Branch `repin-350`, red by
design. This card turns the "C15" rows of `.superpowers/sdd/2026-12-31-port049/red-list.md` (12) green and turns no green test red. Baseline without
Browser: 732 of 9,542 red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Before it:** `2027-01-01-port063-workflow-350.md`, which already
ported the branches for `auto` inside the layout, the cards, the routing and the candidates. Nothing reached them until now.

## What is added

| # | Upstream (`renderers/workflow/`) | Port | What |
|---|---|---|---|
| 1 | `semantic-placement.mjs` | `SemanticPlacement.cs` (new) | `rankWorkflow` with its helpers, `semanticWorkflow` |
| 2 | `lane-channels.mjs` | `LaneChannels.cs`, `LaneGrids.cs` (new) | paired and stepped channels, `wrapLaneRanks`, `laneGrid`, `phaseColumns`, `alignedExitColumns`, `balanceBands`, `stepMainPath` |
| 3 | `workflow-compiler.mjs` | `WorkflowCompilation.cs` | the input preparation for `auto`, the order of the layout steps, `splitTitles`, the trial budget |
| 4 | `workflow-compiler.mjs` | `WorkflowCompiler.cs` | `compileWorkflowWithFeedback`, `foldWideRun`, `localHandoffs`, the retries of `compileRanked` and of the route order, `compileWorkflow({ twoDimensional, nativeOnly, layoutFeedback })` |
| 5 | `workflow-return-fan.mjs` | `WorkflowReturnFan.cs` | `withinTitleRoutingBudget`, `separateTracks` |
| 6 | `workflow-order.mjs`, `workflow-choice.mjs` | `WorkflowChoice.cs` (new) | reading order, caption shapes, scores, the winner and `data-layout-choice` |
| 7 | `render-workflow.mjs` | `WorkflowRenderer.cs` | the plan list, the rescue, the fallback with `nativeOnly`, `exceptionLaneAdvisories` |

`preserveTitle` of `shorterWorkflowPlan` has no caller in upstream's renderers: left out, as is `ARCHIFY_AUTOMATIC_REFLOW`. `--layout-format v2` is PORT-065.

## The search for `auto`

Showcase, `canFoldWorkflow`, at most 40 nodes and 64 edges: each plan of the list is a `compileWorkflow({ twoDimensional: true, layoutFeedback })`.

- Feedback with `rescue`, `wrap`, `channels` or `grid`: one `compileFolded` (no feedback loop, no budget).
- Otherwise `compileWorkflowWithFeedback` with a budget of `max(1, floor(1024 / (max(1, nodes) * max(1, edges))))` solver starts; running out gives
  `workflow/solver-budget-exhausted` with `evidence.attempts`.
- The chooser rejects a plan that fails, records a warning, fails the page check, has narrow cards, caption strips or a wrong reading order; scores
  the rest against each other; the fewest crossings and then the lowest score wins. With nothing left: the rail, then the native fallback, which
  must not build the rail a second time (`nativeOnly`).

Anything else (standard quality, authored widths, too many nodes): only the fallback, a full `compileWorkflow` without a budget.

`compileWorkflowWithFeedback` for `auto`, all inside one isolated recording:

1. the card grid with a `joinProbe`; if the probe was used, the result counts only when verified and its handoffs are local; else the card grid again without it;
2. `foldWideRun` on that result; then the verified result itself;
3. with a main path, no phases and a merged corridor or crossing: once with `reverseReadyTies` (and its fold), and with an exception lane one single
   attempt with `alignExceptions: false`, on the counter of the trial;
4. nothing: `compileRanked` with the options as given.

## Points to get right

- **The budget is a mutable counter shared by reference**, copied at four places: the trial, the probe, the alternate, and each pass of the
  relaxed retry (there at most 6). It is taken at the very start of `compileWorkflowInternal`, before validation. `TrialLimit` must pass every `catch` that
  handles `WorkflowLayoutFeedback` only.
- After a probe that was not used, the trial's budget continues with what the probe left. After one that was used, it does not.
- `joinProbe` is written by the placement, `rankedWorkflowCards`, and read by routing. Every attempt of a trial shares it, so it is filled again by each
  attempt; the sets and maps only grow.
- `foldWideRun` starts from an empty feedback (`grid`, `balanceMargins`, `exitColumns` only) but keeps the budget.
- `layoutFeedback` is replaced by the feedback that `rankedWorkflowCards` chose, for the rest of that attempt only.
- Errors: `semanticWorkflow` runs inside the same `try` as the schema, so a `Unresolved workflow column for "x".` and a JavaScript TypeError both become
  `workflow/input-contract` with the message as `evidence.reason`. The first is mirrored. For the TypeErrors see Proof.
- Nodes stay in authored order until the source indexes are built.
- `undefined` in `rankWorkflow`: `rowOf(undefined)` compares false with everything except another `undefined` under `===`. The port uses a nullable
  int, whose lifted `<`, `>` and `==` behave the same way.
- `Math.max()` of nothing is `-Infinity` (`laneGrid` without captions).
- `row.score` and `splitTitles`, the JSON key order of a candidate row (`strategy`, order metrics, caption metrics, `narrowCards`, cost, `rejected`),
  `null` for an infinite number, `encodeURIComponent`.
- `phases` that is absent becomes `phases: undefined` upstream; the port keeps null.
- A brand mark of a node must survive the copy made by the placement and the measuring (`ctx.Brands.CopyMark`).

## Proof

- The 12 red rows.
- Documents compared with Node (page, diagnostics, layout report): the 199 `auto` documents of the upstream tests, the 12 fixtures, and random ones with
  lanes, exception lanes, phases, groups, main path, forks, joins, returns, recoveries; standard and showcase; above and below 40 nodes.
- Documents with reference mistakes (unknown or repeated ids, unknown phase members). Where upstream's reason is the text of a TypeError, the port gives
  the same code and its own reason, recorded in `docs/deviations.md`, unless the case is one line to mirror.
- The documents of PORT-063 (without `auto`) once more.
- Each new condition switched once; a small set of seeds in `tools/v350-seeds/C15.json`.
- Time against Node: a showcase `auto` document compiles up to 20 plans.
- The full suite without Browser against the baseline.

## Steps

- [x] Gemini plan round, decisions.
- [x] Rows 1 to 7.
- [x] The comparison with Node.
- [x] The condition check; seeds where needed.
- [x] Full suite; Gemini implementation round; commit; card, summary row, handoff.
