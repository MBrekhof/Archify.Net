# PORT-026: change marks, emphasis, drilldowns, explanations, payloads at v3.3.5 (chain card C8)

**Goal:** every input that uses `change`, `previousType`, `emphasis: true`, `drilldowns`, `href`, `meta.parentHref`,
`explanation`, `payload` or `meta.legend.mode` renders byte-identical to upstream v3.3.5, in all ten renderers. A
rejection caused by these fields matches upstream's code, message, subject and evidence at `discoverFixes: false`.
Branch `repin-335`, red by design; this card must not turn any green test red.

**Chain:** `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (row C8). **Function map:**
`.superpowers/sdd/2026-12-16-port026/function-map.md` (git-ignored). It lists the 26 names in `change-marks.mjs`, about
95 renderer sites with their C# anchors, the shared sites, the schema fields, the tests, the split and the JS traps.
**Card:** PORT-026 (CARD-3575). 80 red rows: Core 41 (`V335_render_is_byte_identical…`, manifest card C8), Cli 39
(deliver 8, finalize outcomes 16, validate 14, examples 1).

**Where the port stands:**
- Already ported in C2, not redone here:
  - the explanation and payload collectors and data blocks;
  - `payload/missing-id`;
  - the drilldown helpers in `SvgAttrs`, and `data-parent-href`;
  - `PaintedRouteStrokeWidth`, `FixedArrowheadScales`;
  - the `legend.change.*` strings.
- Architecture already wires drilldowns.
- `Shared/ChangeMarks.cs` holds only `ChangeEdgeLabelExtraWidth`.
- Every renderer marks its left-out sites with a comment, spelled `C8`, `PORT-026` or "until change marks land (C8)".
  Class has almost none.

## Scope

| Piece | Upstream | Port |
|---|---|---|
| Shared | `renderers/shared/change-marks.mjs`, all of it: `changeReviewFor`, the attribute helpers, the badge sizes and positions, `centredTextBox`, `frameTitleBox`, `changeFrameBadgeWidth`, `renderChangeBadge`, `renderChangeEdgePrefix`, `changeLegendEntries`, `reviewLegendEntries`, `renderChangeLegendSwatch`, `fixedMarker`, `changeMarkerDefinitions`, `changeMarkerFor`, `changeMarkerTone`, `changeStrokeVar` | `Shared/ChangeMarks.cs`; `Shared/Legend.cs` `LegendEntry` gains `Change`, `ClassName`, `Marker`, `Dash` |
| Graph renderers | architecture, workflow, sequence, dataflow, lifecycle: review context, badges, marker definitions and marker scales, edge prefix, legend review entries, drilldown marks and anchors (all but architecture), explanation and payload attributes | `Architecture/*`, `Workflow*`, `Sequence/*`, `Dataflow/*`, `Lifecycle/*` |
| Data-model renderers | ERD and class: row and member marks, `previousType`, the 18px gutter, row badges, the marker-id suffixes, the synthetic `modified` parent, the CSS block, the legend | `Erd/*`, `Class/*` |
| Chart renderers | tree, timeline, waterfall: `changeMinW`, `badgeClearance`, lane gaps, `diffGutter`, the legend (it exists only with change marks; `meta.legend.mode`), the CSS blocks, badges, derived edge marks | `Tree/*`, `Timeline/*`, `Waterfall/*` |
| Gates | three, all reachable at `discoverFixes: false` (review F1, F2): | the three renderers |
| | - timeline and waterfall legend-fit diagnostics with the `legend.change.<state>` translation key and path (timeline `:835-838`, waterfall `:640-645`). `legend.mjs:186-200` runs `widthRepair` on every call; only its probe needs `discoverFixes`. Upstream tests: `timeline-rendering.test.mjs:509-527`, `waterfall-rendering.test.mjs:645-660`; | |
| | - sequence `segment-title-overlap` and `segment-label-overlap` with the `'change badge'` part, subject `/segments/<i>/change`, and `evidence.badge` (`render-sequence.mjs:1046-1128`; C# `SequenceRenderer.cs:1139`, `:1181`); | |
| | - the generic `legend/*` codes, which can now fire in every renderer because the change entries add four legend entries. | |

Left out, each with a `ponytail:` comment naming its card:

| Left out | Card |
|---|---|
| `svg-bake.mjs` `flowPulseMarkup`, `withoutDrilldownNavigation` (SVG export) | C11 (PORT-029, `export-svg`) |
| repair probes that read change marks, including `workflow-compiler.mjs:844-850` (`routedRepairGeometry`) and `architecture-composition.mjs:447-456` (`routeArrowheads(routes, true)`, called only from repair code). The function map lists both as renderer sites; T1 leaves them out (review F5) | C14 (PORT-032) |
| architecture drilldown widths in `architecture-compiler.mjs:46-63` (`automaticComponentSize`, auto layout) and `:307-326` (`componentCapacitySize`, repair). The sentence "architecture already wires drilldowns" holds for the non-auto render path only (review F7) | C13 (PORT-031) and C14 |
| `repository-evidence.mjs:303` (`change === 'removed'`), already ported in C2 (`RepositoryEvidence.cs:249`, review F6) | done (C2) |
| `--layout-json` for these inputs | C9 (PORT-027) |

## Decisions taken in this plan (Martin may veto)

1. **The shared layer comes first, against its own fixture.** Upstream's `change-marks.mjs` is pure functions.
   - The capture records `tests/fixtures/js/change-marks.json` by calling the real module over a grid:
     - `changeReviewFor` cases;
     - badge positions with and without `avoid`, `rightInset` and `minTop`, and the `maxRight` fallback;
     - the `changeMarkerFor` and `changeMarkerTone` matrix, including unknown fallbacks;
     - the legend entry functions;
     - the definition strings.
   - `ChangeMarksTests` replays it. The renderer tasks start only once it is green, so a renderer mismatch cannot hide
     a shared one.
   - The grid runs in a fresh child process before any diagram load, or inside `withScopedLocale` (review F3).
     `translateMessage` reads `DOCUMENT_CATALOGS`, which `registerLocale` changes on every load in `cli.mjs:38`. Left
     unguarded, `changeLegendEntries` could record a label overridden by a document.
2. **The API takes the renderers' `JsonObject` items and returns strings,** as upstream's takes objects.
   - Clones stay clones: ERD, class and timeline pass `{...type, change: 'modified'}`. The synthetic value must never
     reach the document, because `typeChangeAttrs` tests the original.
   - Truthiness is copied site by site. Upstream mixes truthy `x.change` (which includes `unchanged`) with
     `isChangeMarked`, and for `unchanged` emits a stray whitespace line in timeline and waterfall. That is copied
     exactly.
3. **Renderer work runs in three parallel worktrees** made by hand from `repin-335` after Task 0 lands:
   - T1: the graph renderers;
   - T2: ERD and class;
   - T3: tree, timeline and waterfall.

   Each touches only its renderers' files and its own tests. A needed change in a shared file goes back to the
   coordinator, not into the worktree. The tasks merge one after another, each with the full Core suite.
4. **Seeds widen the manifest rows** (Task 1, main tree, in parallel with Task 0). The 41 manifest rows mark only
   three nodes and one relationship per type. `tools/v335-seeds/C8.json` covers the gaps listed in section 5 of the
   function map:
   - frames per type;
   - ERD columns and class members with `previousType`;
   - every emphasis combination;
   - `unchanged`;
   - long and CJK labels on marked edges;
   - brand and source badges together with change badges;
   - tall and short nodes, for both `avoid` branches;
   - `legend.mode` all, hidden and auto in review mode on the graph types, plus a legend that wraps or fails;
   - drilldown arrays, `href`, `href` with drilldowns, an invalid `href`, an invalid `parentHref`;
   - an `explanation` that is whitespace only, and a payload without an id.

   Render seeds become SVG rows; failing seeds become diagnostics rows at `discoverFixes: false`, with the two-path
   check of C6 and C7.

   Load-time rejections are captured through the loader / `validate` path instead, because the compile loop calls
   `load()` unguarded (review F4). They are:
   - an invalid `href`, an invalid `parentHref` and an invalid `change` value (schema);
   - a payload without an id (`payload/missing-id`).

   No upstream test reaches some targets, so they are generated:
   - a marked workflow lane;
   - a marked architecture boundary;
   - emphasis together with `removed`;
   - `href` and `drilldowns` on one node;
   - the `unchanged` whitespace in timeline and waterfall.

   Upstream tests name the rest (round 1, question 5).
5. **Cli rows:** Task 4 runs the 39 Cli rows after the renderer merges. A row that is still red, and owned by C9, C11
   or C14, is named with that card; it is not fixed here. The examples count in `RenderCommandTests.cs:48,54` goes
   from 15 to 20 (hand-written edit 4 of `red-cli.md`).

## Tasks

- **Task 0 (main tree, blocking):**
  - `ChangeMarks.cs` complete and the `LegendEntry` extension;
  - the `change-marks.json` capture (`--shared-only` group) and `ChangeMarksTests`.
- **Task 1 (main tree, in parallel with Task 0):** `tools/v335-seeds/C8.json`, the C8 seed loop, the goldens and
  manifests. Two full captures, byte-identical.
- **Tasks T1, T2 and T3 (worktrees, after Task 0; they merge `repin-335` once Task 1 lands):** the renderer sites of
  the function map, sections 2 and 7. Done when green:
  - the type's manifest C8 rows;
  - the type's C8 seeds;
  - every row of that type that passes today.
- **Task 4 (main tree):**
  - the Cli rows and the examples count;
  - full Core / Cli / Mcp against the PORT-025 numbers (Core 380 of 7,024, Cli 134, Mcp 2), none more red;
  - then the implementation review (Mistral Vibe) and the final review (Fable subagent, differential).

## C# traps (function map section 7)

- `round1` is `Js.Round(n * 10) / 10`, and numbers print through `Js.Num` (for example -0 prints as `0`).
- `data-change` is written for any of the four states; `data-emphasis` only when `emphasis === true`. Attribute order:
  change, emphasis, context.
- `changeReviewFor`:
  - `frame.members || frame.wraps || []`: an empty `members` array is truthy and does not fall through;
  - `edgeContext` tests only the changed node ids, while `nodeContext` also uses neighbours of marked edges. The
    asymmetry is kept.
- `avoid` may hold `false` entries.
- `minTop` goes through `Number.isFinite`.
- Text widths:
  - `centredTextBox` measures `String(text ?? '')`;
  - `frameTitleBox` measures `text` as given.
- `fixedMarker` text matters byte for byte (a leading newline and 10-space indentation). `FixedArrowheadScales` parses
  it.
- `Object.entries(FIXED_FALLBACK_TONES)` keeps insertion order.
- `changeMarkerTone` slices `'arrowhead-'`; for `*-fixed` it strips the suffix first.
- `reviewLegendEntries`:
  - `entry.dash || LINE_TYPE_DASH[className]`: an empty dash falls through;
  - the spread keeps every other field.
- Label capacity and lifecycle label boxes add the 12px extra inside the rounding, exactly where upstream does.
- CSS block placement:
  - tree, waterfall, class and ERD put it between fixed lines;
  - timeline appends it to the end of the `.tl-tick` line.

## Assumptions

- A1. The template CSS for change classes ships with C1's template, so no CSS outside the renderers' own blocks is
  missing. The manifest goldens show it.
- A2. Apart from `payload/missing-id`, which is already ported, no load-time gate is new for these fields. Shape
  errors are schema-level. At render time, the gates in the scope table's Gates row are the change-dependent ones.
  The function map, section 4, was wrong to say there are none (review F1, F2).
- A3. The C8 sites in the recently re-ported renderers (dataflow, ERD and class, architecture, workflow) are found by
  upstream line anchors, not by comment line numbers.
- A4. The rows green today stay green; they are the check.

## Outcome (2026-12-16)

- **Commits on `repin-335`:**
  - `c5609fb`: this plan and its review;
  - `46dc01e`: Task 0, `Shared/ChangeMarks.cs` (all of `change-marks.mjs`), `LegendEntry` gains `Change`,
    `ClassName`, `Marker` and `Dash`, `tests/fixtures/js/change-marks.json` and `ChangeMarksTests`;
  - `c288c69`: Task 1, 83 seeds in `tools/v335-seeds/C8.json`, the capture loops, load-time rows read by
    `V335_architecture_diagnostics`;
  - `77c9035`: T1, architecture, workflow, sequence, dataflow and lifecycle;
  - `dc88e2f`, `0af992d`, `5994f8f`: T2, ERD and class, plus two fixes of upstream defects (below);
  - `ef6993b`: T3, tree, timeline and waterfall;
  - merges `efc1d62`, `20343e9`, `468c293`, `cccc43e`, `e9951af`, `e160fae`;
  - `c2dad55`: `class-erd-router.json` gains the two class marker inputs.
- **Red at `c2dad55`: Core 351 of 7,126 (C7: 380), Cli 119 (C7: 134), Mcp 2.** No test turned red. 38 of the 41 C8
  render rows are green; the 3 left use `layout.mode: "auto"` (C13).
- **C8 Cli rows still red, owned elsewhere:**
  - C9 (`--layout-json`): `layout/drilldown-api.dataflow`, `layout/checkout-ledger.sequence`,
    `layout/checkout-ledger.erd`, `layout/drilldown-api.sequence`;
  - C11: `finalize` of `release-delivery.workflow` and `incident-response.workflow` at `--quality standard`.
- **Fixed upstream defects** (known-deviation rows in `ClassMarkerDefinitionTests`, recorded in `docs/deviations.md`):
  - a change-marked hierarchy bus references `cl-triangle-start-<change>` without defining it (UPSTREAM-018);
  - legend swatches reference markers that are not defined when every relationship of a kind is marked, or
    `legend.mode: all` lists an unused kind (UPSTREAM-019).

  Martin 2026-12-16: the upstream issues are not filed now; one issue for both when he says so.
- T3 also ported the legend `widthRepair` with the `legend.change` key and `minimumTimelineCanvasHeight`. PORT-032's C3
  note listed both as C14 work; they are done.
- **Not reached by any seed:** the timeline lane badge fallback (unreachable by construction) and the workflow group
  badge fallback.
- **Reviews** in `docs/reviews/2026-12-16-PORT-026/`: plan, Vibe 0/5/2 (all taken); implementation, Vibe 0/0/2 (the two
  fixes above, already recorded). No Fable final review (Martin 2026-12-16: token budget).
