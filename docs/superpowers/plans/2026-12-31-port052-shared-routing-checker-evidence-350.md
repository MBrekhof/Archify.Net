# PORT-052: shared routing, checker and evidence at v3.5.0 (chain card C3)

**Goal:** port what changed or is new in the routing half of `archify/renderers/shared/`, in the artifact checker and in the repository
evidence between v3.3.5 and v3.5.0, each part pinned by rows captured from Node; and harden the git child process. Branch `repin-350`,
red by design. This card turns its remaining red rows green (143: 140 x `RepositoryLocationTests.Parse_matches_parseRepositoryRemote`,
2 x `RepositoryEvidenceTests.Verify_matches_upstream`, `ArtifactCheckerTests.Check_report_equals_node_checker_on_probe("sequence-notes.html")`)
and turns no green test red. Baseline: 9,172 tests without Browser, 1,756 failed.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-31-port051-shared-drawing-350.md`.

**The constraint that shapes the design:** the ten renderers stay at v3.3.5 until their own cards. A change here is therefore additive (a
new option defaults to today's output) unless upstream has no switch; those are listed under "Effects".

## Scope

| # | Upstream | Port target | What |
|---|---|---|---|
| 1 | `repository-location.mjs` | `Evidence/RepositoryLocation.cs` | `parseRepositoryRemote` returns `webUrl`: `https://host/path` for a known provider on its standard endpoint, over https or on a public forge; else null |
| 2 | (hardening, #2001) | `Evidence/GitRunner.cs` | drop every inherited `GIT_*` variable (any case) before the runner's own are added; `GIT_TERMINAL_PROMPT=0`; a 60 s timeout that kills the process tree and reports `spawnSync git ETIMEDOUT`; no console window |
| 3 | `repository-evidence.mjs` | `Evidence/RepositoryEvidence.cs`, `Shared/DiagramLoader.cs`, `Explainer/ExplainerSources.cs` | web links, `url`, `label` and `href` from `webUrl`; `citations` of relationships next to `sources` of nodes; `claims` in the payload; `uncited-symbol`; the comment-only warning; the two reworded messages; lines split on `\r\n?` and `\n`; `git show --no-textconv` |
| 4 | `spatial-grid.mjs`, `route-crossings.mjs` | `Shared/SpatialGrid.cs`, `Shared/RouteCrossings.cs` | `indexSegments`; `countRoundedRectCrossings`; the four-bound early exit of `drawnPathRectClearance` |
| 5 | `automatic-labels.mjs` | `Shared/AutomaticLabels.cs` | the options `coversRouteStrokeForBand`, `blockedShafts`, `pureBandChecks`, `preferClearOwnerSide`, `preferredPositions`; `ascent`; the band prefilters; `hasAuthoredLabelPlacement` for pinned labels |
| 6 | `side-channels.mjs`, `stacked-routes.mjs`, `composition-choice.mjs` (new) | new `Shared/SideChannels.cs`, `StackedRoutes.cs`, `CompositionChoice.cs` | whole files |
| 7 | `layout-report.mjs` | `Shared/LayoutReport.cs` | boundary `id`; `svgNodeBounds` (rect, circle, polygon); the viewBox split; label groups merged with their edge by id |
| 8 | `native-output-check.mjs` | `Shared/ArtifactChecker.cs` | see "The checker" |

Not in this card:

| Upstream | Where | Why |
|---|---|---|
| `route-quality.mjs` | nowhere | a rewrite of `shortestOrthogonalGridRoute` with typed arrays; same neighbour order, same tie-break, same path |
| `route-shape-cache.mjs` | nowhere; `cachedPolylinesBounds` goes with its only caller (C7) | a WeakMap memo of functions the port already has |
| `spatial-grid` stamps, the loop of `visibleCrossings` | nowhere | faster, same answers |
| `shared/diagram-markup.mjs` | nowhere | moved out of `explainer/check.mjs`; the new part is a cache |
| layout report v2 (`layoutReportToV2`, `layoutReportV2FromSvg`, `parseLayoutFormatArg`) | C16 | the chain table |
| `git show` in `explainer/sources.mjs` | C17 | the chain table |
| `ARCHIFY_CHECK_*` switches of the crossing broad phase | nowhere | no environment variables; the broad phase is always on |

## The checker

1. **Crossing broad phase.** Pairs whose bounds are disjoint (epsilon 1e-9) are skipped before the pair and segment budgets count.
2. **Hidden halo.** An underlay with `display:none`, `visibility` hidden or collapse, or `opacity` / `stroke-opacity` at or below 0 no longer
   counts as a crossover halo.
3. **Sequence edge keys.** In a sequence page a path takes `data-edge-key` from its parent `<g>`; note borders look their arrow up by that
   key and not by its position.
4. **Label clearance.** `indexedLabelClearance` and the new `subpathLabelClearance` return the minimum and the issues in one pass. Port:
   the nearest hit per label and relationship over all pieces, without the growing search radius, which only limits how much is measured.
   The order of the issues and the owner filter follow upstream. The answer is null when there is no label or fewer than two routes.
5. **Text width.** One estimate everywhere, `max(fontSize, textUnits * fontSize * 0.62)`; the 1.8 rule for wide characters and
   `LegendTextWidth` go.
6. `ProperSegmentIntersection` and `CrossProduct` of the checker go; `Geometry` has the same function.

## Decisions (Martin may veto)

1. **All `GIT_*` variables are dropped for every git child**, as upstream's explainer and drift capture do. Upstream's command line still
   passes them on for a plain render; there the port is stricter. Consequence: a `safe.directory` given through `GIT_CONFIG_*` variables no longer
   reaches git; one in the user's git config still does. Deviation row.
2. **The timeout is a constant of 60 s, not an option.** PERF-002 (CARD-2183) asked for an optional `RenderOptions.GitTimeout` with no
   default, because upstream had no timeout then. v3.5.0 has a fixed one, so parity covers the stall. PERF-002 is superseded by this card;
   README and the remarks that say "no timeout" change. `SourceChanges` takes upstream's 10 s.
3. **The `--no-textconv` step has no test that fails first.** Checked with git 2.52: `git show <rev>:<path>` of a blob does not run a
   configured text converter unless `--textconv` is given. The flag is added for parity and covers a git that behaves otherwise. The chain
   plan's line "git show runs a configured text converter" is corrected.

## Effects on code still at v3.3.5

| Change | Reaches | Expected |
|---|---|---|
| `ascent(label)` = `ly - y` | every caller of `PlaceAutomaticLabels` | the v3.3.5 renderers place `ly` 10 below `y`: same output. A caller that does not is found by the suite |
| text width (5) | legend clearance, note borders, readability of CJK text | reports move toward v3.5.0, which is what the expected files hold |
| broad phase, hidden halo | the checker on every page | same crossings; only budget counts and hand-made pages differ |
| `webUrl` | evidence payloads | equal to `url` for https remotes |
| comment-only warning, `uncited-symbol` | diagrams with `sources` | new diagnostics on real input, as upstream |
| dropped `GIT_*` | the explainer and Code Analysis callers | same output outside a git hook |

## How it is proven

- **Failing first:** `GIT_DIR` set in the parent process and pointing at another repository (the runner must read the one it was given);
  an alias or stub executable that sleeps longer than a short test timeout (error text, and the process is gone); `GIT_TERMINAL_PROMPT`
  seen by the child.
- **evidence**: new scenarios beside the present ones: ssh remote with web links; `citations` on relationships with and without id;
  `detail` with a cited and an uncited symbol; timeline and waterfall `schema_version` 1 (legacy detail); a comment-only range per comment
  syntax, a Rust nested comment, a string holding a comment opener; CR-only and CRLF files; a file of an unknown type.
- **automatic-labels**: the present seeded scenes run under new variants for each new option, alone and in the combination that dataflow and
  architecture pass; new scenes whose `ly` is not `y + 10`. The hash of all callback calls stays part of the row.
- **side-channels, stacked-routes, composition-choice**: a row script `tools/routing-rows.mjs` in the form of `drawing-rows.mjs`, writing
  `tests/fixtures/js/routing.json`: seeded stacks and banks (2 to 12 nodes, 1 to 20 edges, captions of 0 to 4 lines) through
  `sideChannels`, `pairedChannels` under each option set a renderer passes, `channelRoute`, `refineTracks` and `stackedRoutes` with and without
  `initial`; `compositionCost` over the example pages of each type; `countRoundedRectCrossings` over seeded paths and radii;
  `indexSegments` queries. The C# side is `SharedRoutingTests.cs`.
- **layout report**: rows of small SVG texts: circle and polygon nodes, a label group before and after its path, a boundary with id.
- **checker**: small HTML probes in `tests/fixtures/checker/`: a hidden halo per property, a sequence page with a reordered
  arrow, a relationship in two pieces with a label near the second (order and threshold of the hits), a label 88px from the
  nearest route, 340 disjoint arrows (over the pair budget without the broad phase), CJK sequence notes that decide the column space.
- Captures run twice (`--shared-only`) and once in full, byte-identical outside the new rows. Then the full suite without Browser
  against the baseline: no new red outside this card's new rows.

## C# traps

- `Array.prototype.sort` with comparators that can return NaN or 0: `Js.Sort` (stable). `sideChannels` sorts each side in place, so
  `extents` and the port loop see the sorted order.
- `Math.max(...[])` is `-Infinity` and `Math.max(0, ...[])` is 0. `side.sort` returns the same array.
- `measure(edge)` is spread after `lo`/`hi` in `sideChannels` and before `edge`/`sign` in `pairedChannels`: a measure may not carry these names.
- `labelPitch ?? …`, `portPitch ?? …`: null-coalescing, so 0 counts.
- `orderTracks` ranks with `-direction * left`: `-0` against `0` compares equal.
- `loops` and `paths` are Maps keyed by the edge object: reference keys, insertion order.
- `Math.atan` and `Math.log` are V8's: `JsMath.Atan` and `JsMath.Log` exist and only have to become public.
- `JSON.stringify([from, to])` as a bundle key and `from < to` compare UTF-16 units: ordinal.
- `Number.isFinite(n.x)` filters nodes without a box. `points.at(-1)`.
- `round` is `Js.Round(n * 100) / 100`.
- Comment scanning walks UTF-16 units; `(?<![\w$])` has ASCII `\w`.
- `splice(points, 1, 2)` and `Object.assign(card, …)` change the caller's objects.

## Order

1, 2 (failing tests first) -> 3 -> 8 -> 4, 7 -> 6 -> 5 -> captures -> full suite -> review -> commit. One commit for the card.

## Assumptions

- A1: no green test depends on the 1.8 width rule. The suite decides.
- A2: every v3.3.5 caller of `PlaceAutomaticLabels` has `ly = y + 10` or no `ly`. The suite and the present label rows decide.
- A3: the growing radius of `indexedLabelClearance` never changes the minimum or the set of issues below the threshold.
- A4: `shortestOrthogonalGridRoute` of v3.5.0 answers as v3.3.5 on every input; established by reading
  the code (the reviewer did so independently); no direct rows exist, the architecture goldens of C7 to C10 exercise it.

## After the plan review

The findings and what was done with them are in `docs/reviews/2026-12-31-PORT-052/round-1-plan-decisions.md`. They add to the plan:

- `source-required` now asks for a verified node source; citations alone do not satisfy it.
- `Question.cs` gets upstream's 2 s git timeout.
- git is started only from an absolute PATH entry. A bare name also finds a `git.exe` in the current directory, reproduced on Windows.
- Effects also reach `LayoutReport.FromSvg` (dataflow, lifecycle, sequence), `LayoutReport.BoundaryBox` (architecture), the sequence
  column space and note borders (text width), SSH remotes of public forges (now web links), and the checker's crossing tolerance
  (`1e-9` became `0.0001`).
