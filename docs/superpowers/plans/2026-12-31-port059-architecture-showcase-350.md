# PORT-059: architecture `auto` at showcase at v3.5.0 (chain card C10)

**Goal:** an architecture diagram with the effective quality profile `showcase` gives the page, diagnostics and layout report that upstream
v3.5.0 gives: the chooser with all its proposals, the text channels and the frame channel. Branch `repin-350`, red by design. This card turns
its rows green (`.superpowers/sdd/2026-12-31-port049/red-list.md`, "C10": 45 rows, of which 22 are still red after PORT-058: 20 drawings, one
example page, one layout report) and turns no green test red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-31-port058-architecture-auto-350.md`.

**The upstream files are the list of work, not the table below.**

## Files

| # | Upstream (`renderers/architecture/`) | Port (`Architecture/`) | What |
|---|---|---|---|
| 1 | `component-ranks.mjs` | `ComponentRanks.cs` (new; partial files if it gets long) | the graph, about 20 rank planners, the exchange search with its own random numbers |
| 2 | `layered-text.mjs`, `grid-metrics.mjs#cardHeight` | `LayeredText.cs` (new) | caption stations, tier width, wrapped card rows |
| 3 | `layered-placement.mjs` | `LayeredPlacement.cs` (new) | `layeredPlans`: names, pitches, widths and the order of the proposals; `measure` |
| 4 | `architecture-channels.mjs` | `ArchitectureChannels.cs` (new) | `needsTextChannels`, `textChannels`, `fitPorts`, `bankShift`, `channelPaths` |
| 5 | `peer-columns.mjs`, `dependency-columns.mjs` | `PeerColumns.cs`, `DependencyColumns.cs` (new) | fans, facing peers, shared dependencies |
| 6 | `frame-lane-placement.mjs` | `FrameChannelPlacement.cs` (new) | `frameChannelPlacement`, `improvesOutlineRuns` |
| 7 | `architecture-compiler.mjs` | `ArchitectureCompiler.cs` | the options `prepared`, `placementStrategy`, `alternateAxis`, `placementMemo`; `measuredChannels`; wrapped ranks; `frameChannelCandidates`, `compileFrameChannel`; `legendRows` |
| 8 | `render-architecture.mjs` | `ArchitectureRenderer.cs`, `ArchitectureChoice.cs` (new) | `chooseArchitecture`, `tryFrameChannel`, `data-layout-choice`; the same choice for the layout report |
| 9 | `architecture-boundaries.mjs#frameBounds` | `ArchitectureBoundaries.cs` | the frame sizes without a compiler, for `measure` |
| 10 | `architecture-composition.mjs`, `architecture-reading.mjs`, `architecture-output.mjs` | same names | cards with `channelRows`; `channelFont`; a route with a moved `labelBox`; `data-degradation-rung` |
| 11 | none (V8) | `Js/JsMath.cs` | `Exp`, as V8 computes it (fdlibm), with a fixture captured from Node |

Already in the port: `CompositionChoice`, `LayeredRouting` (its branches for tiers have no caller yet), `SideChannels`, `WrappedLines`, the
options of `AutomaticComponentPositions`, `BoundaryHierarchy` with `strict`.

## Left out: only with `ARCHIFY_AUTOMATIC_REFLOW=1`

Decision 7 of the chain. `reflow` is then "a strategy is given", which leaves these parts without a way in:

- the alternatives of the chooser when the tier planner has no proposal at all (`tiers.length || env`);
- `oversized`, since `canFold` needs no strategy and `oversized` needs `reflow`; `measuredChannels()` without banks runs only after
  `needsTextChannels`, and only without frames;
- the validation of a finished scene as a second reason to fold.

## Points to get right

- **Lazy or not.** Some rank searches run while the plan list is built, others when the proposal is considered. All write `x` and `y` on the same
  graph nodes, and several searches start from what the last one left. The port keeps every call where upstream has it.
- **`seen` and the memo.** `layeredPlans` has one `seen` for its whole list, so a second proposal with the same ranks gives nothing and is reported as
  `unavailable`. The placement memo returns the row of an equal placement, and that row never replaces the winner. The alternatives share the
  cache; its key holds the reflow flags, and the boxes with their `channelRows`.
- **`strategy` rows are output.** `data-layout-choice` prints every row: key order `strategy, score, coverage, crossings, bends, length, stretch,
  rejected`, an absent key stays absent, numbers as JavaScript writes them, then `encodeURIComponent`. The code of a rejected proposal is the first
  *recorded* diagnostic, a warning included, or the first of the thrown ones, or the first issue of the checker. A wrong diagnostic order inside a
  rejected candidate becomes visible here for the first time.
- **A rejected proposal leaves nothing behind**: no diagnostics, no change in the boxes, plans or brand marks of the next one.
- **The random search** of `exchangeRanks`: `Math.imul`, 32-bit unsigned state, `Math.exp`, `** 2`; `random()` is called for the band, then
  both members, and once more only when the score got worse. Empty cells are objects of their own, compared by identity.
- **Sorts in place**: `path`, `sinks`, `frames`, `row`, `graph.nodes.sort` in `entryComponents`; and `localeCompare` on ids and on the JSON text of a card.
- **Lists that grow or shrink while they are read**: `reachable`, `line` and `frame` in `throughFrameRanks`, `path` in `mainChain`.
- **`prepared` skips more than the placement**: the frame-sized cards, the component order of showcase, the crossed leaves, the last fold. Its router
  is not the general `Router`; whatever needs one after it (`crossingPairs`, repairs) must not run.
- **The banks have no router** until the channels supply one.
- **`frameComponentOrder` runs with a strategy**, but not with `prepared`.
- **The frame channel compiles once more** with `prepared` and adds the counters of both compiles in the report.
- **Limits**: 40 cards, 64 relationships, at least 5 cards and 8 relationships for the tiers. They keep the time bounded: up to 40 proposals,
  each one compiled, drawn and checked.

## Proof

- The red rows of the red list, among them upstream's new examples `deployment-auto` and `web-app-auto`.
- Documents compared with Node, now without any loader hook: page `<svg>` with its `data-layout-choice`, diagnostics, layout report. The
  7,000 automatic documents of PORT-058 at `showcase`, the `auto` documents of the upstream tests, and random ones aimed at the planners by name.
  Since the choice lists every row, one document compares up to 40 candidates.
- How often each strategy name appears, and how often it wins, over all documents. A name that never wins or never appears gets aimed documents.
- Each new condition switched once in one build, with the rewriter of PORT-058; a small set of seeds in `tools/v350-seeds/C10.json`.
- Documents with unknown or repeated ids (the finding of PORT-058's implementation round), at `showcase`.
- Time against Node on the slowest documents; Node needs 3 to 7 seconds for three of the seeds.
- The full suite without Browser against the state after PORT-058 (1,150 of 9,368 red).

## Steps

- [ ] Gemini plan round, decisions.
- [ ] Rows 11, 1, 2, 9 (no caller yet), then 3 to 6, then 10, 7 and 8.
- [ ] The comparison with Node; the strategy counts.
- [ ] The condition check; seeds where needed (one capture).
- [ ] Full suite; Gemini implementation round; one commit; card, summary row, handoff.
