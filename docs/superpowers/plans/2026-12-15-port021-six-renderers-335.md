# PORT-021: timeline, tree, waterfall, lifecycle, sequence, class at v3.3.5 (chain card C3)

**Goal:** every input that upstream v3.3.5 renders for these six types renders to the same bytes in the port, class
without its relationship router. Branch `repin-335`, red by design; this card must not turn any green test red.

**Chain:** `docs/superpowers/plans/2026-12-14-port014-upstream-335.md`. **Surveys (git-ignored workspace, written by
subagents, measured with Node at both tags):** `.superpowers/sdd/2026-12-14-port014/survey-shared-timeline-tree-waterfall.md`
(sections 2a to 2c, 7) and `survey-erd-class-sequence-lifecycle.md` (sections 2.2 to 2.4, 3, 5).

**What the surveys measured:** on the shipped examples and the port's fixtures the six renderers differ from v3.2.0 only
in small always-on bytes (one `[data-emphasis]` CSS line per type, tree `data-reader-min-text="10"`, timeline lane
`data-graph-role="structural-frame"`, lifecycle `data-reader-fit-cards=""`, sequence header text y). Everything else new
runs only for inputs the corpus does not hold: uneven or tall trees, canvases that miss the readability floor, Showcase
inputs, notes, crowded lifecycles. So the red rows of this card are cheap, and the bulk of the work has **no fixture
yet**. This plan therefore mints fixtures first.

## Scope

In C3, per upstream file (`archify/renderers/<type>/render-<type>.mjs` at v3.3.5) and port file:

| Type | Port file | In C3 |
|---|---|---|
| tree | `Tree/TreeRenderer.cs` | `READER_MIN_TEXT = 10`; `measureRows` + `placeTree(compactRows)` with centre snap; `topAligned`; `chooseTreePlacement` (gapX narrowing for right trees under the floor); `tokenizeTreeLabel` and the grapheme hard break in `wrapText`; Showcase fallbacks (`stackLeafPairs`, `hasPureLeafPair` / `hasMixedLeafPair`, then `direction: right`); the emphasis CSS line; the gate side of `validateStructure` and of the canvas check (code, message, evidence of `tree/canvas-overflow`, `missing-parent`, `cycle`) |
| timeline | `Timeline/TimelineRenderer.cs` | lane `data-graph-role`; `chooseTimelinePlacement` / `placeTimeline(axisWidth)` / `layoutAxis`; `minimumTimelineCanvasHeight`; Showcase: `clearTimelineStems`, `routeTimelineStems` (polyline stems), `showOffsets` / `isRepeatedWallTime` / `spanHasMixedOffsets` / `offsetLabel` / `showYear` / `dateLabel`, `measureHeader` + `validateHeaderOverflow`; grapheme break in `wrapTitle`; the kind legend through `resolveLegend(tl.meta?.legend, ...)` (`semanticLegendEntries`, `render-timeline.mjs:578`: drawn without change marks when two or more event kinds are present, and v3.3.5 honours `meta.legend` where v3.2.0 passed `undefined`); the emphasis CSS line; `unknown-lane` code, message, evidence |
| waterfall | `Waterfall/WaterfallRenderer.cs` | `chooseWaterfallPlacement` / `canvasWidthAt` / `measureCanvas`; `waterfall/invalid-timing` rounding case; Showcase `waterfall/header-overflow` and `operationCaptionOffset` 10 / 28 with `waterfall/operation-caption-overlap`; the legend through `resolveLegend(wf.meta?.legend, ...)` with the service entries gated on `mode !== 'hidden'` (`render-waterfall.mjs:258-261`: drawn without change marks for two or more services or a span with status error, cancelled or incomplete); the emphasis CSS line; `missing-parent` / `cycle` code, message, evidence |
| class | `Class/ClassRenderer.cs` | the emphasis CSS line; grapheme `fillLines` with its ASCII fast path; the gates of `validateClassDiagram` that do not need the relationship plan (`class/type-outside-canvas`, `class/type-overlap(-summary)`, `class/shared-grid-cell`, `class/unknown-endpoint`, Showcase minimum text) |
| sequence | `Sequence/SequenceRenderer.cs` | header label y (`participantLabelY` 29, `participantSingleLabelY` 34, `participantSublabelY` 43, `fittedTextOffset`); notes: `NOTE_FONT_SIZE` 8.5 with `selectNoteFontSize`, `largerNotesLoseClearance`, `measureNote`, `noteBreakClusterIndex`; `automaticCanvasWidth`, `timelineLabelWidths`, `timelineLabelsFit`, `sublabelMinimumAt`, `participantSpreadGeometry(canvasWidth)`, `headerRowFits`; `contentBottom` activation filter; segment label placement refactor without the change pill; the two new activation rejections and the structured codes of `validateSequence` |
| lifecycle | `Lifecycle/LifecycleRenderer.cs` | `data-reader-fit-cards`; `legendCatalog` final rules and `meta.legend.mode`; `assignArcHeights`; `layout({spineGaps, clearanceRetry, topSelfLoops, loopLanes, leftPad, rightPad})` with `retryLabelClearance`; `retryTopSelfLoop` / `layoutTopSelfLoop` / `layoutLoopLanes`; `placeLabelsWithOutsideReturn`, `terminalExitBypass`, `routeSceneIsClear`; `placeLabels` (`horizontalOnly`, `alignLoopLabel`, arrowhead-avoiding candidates); the `compactSpine` recompile; `validateStructure` gate changes (`duplicateDeclarationDiagnostics`, the `states.has` guard) and `spineFloorPx` evidence |

Not in C3, with the card that takes each:

| Upstream | Card | Why |
|---|---|---|
| `change-marks.mjs` and every call of it (`changeReviewFor`, badges, `changeMinW`, gutters, change CSS block, change legend entries, `-fixed` markers); `emphasis`, `drilldowns`, `href` on nodes | C8 (PORT-026) | The inactive review adds no bytes. The port writes the inactive result inline (a `false` / `0` / `""` at the call site with a `ponytail:` comment naming C8), so C8 replaces constants, not structure |
| `meta.legend.mode` on tree (its legend is `changeLegendEntries` alone) | C8 | |
| class `planClassRelationships`, `buildClassRouter`, `improveClassCorridors`, `classRelationshipSceneFits`, `placeRelationshipLabels` with rendered glyph boxes, `hasMarkerCapacityViolation` | C5 | behind the architecture router (C4) |
| `buildLayoutReport` `ok` key, `layoutReportFromSvg`, `--layout-json` | C9 | the `*_layout_report_equals_upstream_layout_json` rows stay red |
| verified repair: `reference-repair.mjs` consumers except the four pure functions of Task 1b, `supportedFixes` / `verifiedRepair` bundles, `proposeSchedule`, `addVerifiedSchedule`, `addPresentationRepair`, the sequence `repairOutputIsClean` call (`render-sequence.mjs:1658`, after `if (!error) return svg`), legend `widthRepair` advice, `/meta/viewBox` repairs | C14 | run only after a failure; the fault-receipt rows stay red |
| `compileX` export, `sameEntry`, CLI entry | none | structure of the Node entry point |

## Decisions taken in this plan (Martin may veto)

1. **New gates land with code, message and evidence, without repair bundles.** A rejection that is new or changed at
   v3.3.5 throws the v3.3.5 diagnostic minus `supportedFixes` / `verifiedRepair`. The existing fault-receipt tests compare
   the whole receipt, so they stay red until C14; C3 claims none of them.
2. **The lifecycle `compactSpine` recompile calls the port's existing checker** (`ArtifactChecker`, still at v3.2.0 until
   C11) where upstream calls `repairOutputIsClean(renderDiagramHtml(...))`. The C3 fixture for it is minted from Node, so a
   difference in the checker's verdict shows as a red row; C11 gets a note to re-run that row after its rewrite.
   `repairOutputIsClean` (`reference-repair.mjs:73`) is `checkRenderOutputHtml(html).ok` plus, for Showcase, no issue, no
   desktop-readability issue and no viewport-height issue, and for standard no issue of severity error. Upstream's
   `template &&` guard at `render-lifecycle.mjs:1488` and `:1525` is always true in the port (it always has the template).
   The upstream checker changed by 667 lines since v3.2.0, so equality of the verdict is assumption A3, not a fact.
3. **`process.env.ARCHIFY_QUALITY_PROFILE` reads become the effective profile the caller passes** (the port's rule: no
   environment variable as configuration; precedent `LegendLayout.QualityProfile` in C2).
4. **Fixtures are synthetic v335 rows, taken from upstream's tests where a test builds the input** (file and line in a
   comment), otherwise the smallest edit of a shipped example. Each row asserts in the capture that Node took the branch
   (a regex on the SVG or a comparison with the sibling row), and each must be red in the port before its feature lands;
   a row that is green from the start is replaced or its reason is written beside it.
5. **Six type tasks run in parallel, each in its own git worktree**, one renderer file per task, merged by Claude in the
   main session with one diff review per type. Task 1 (fixtures) is done first in the main session because all six add
   rows to the same capture block.

## Tasks

### Task 1: fixtures (main session)

Add rows with card `C3` to the v335 block of `tools/capture-fixtures.mjs` (they go into `v335-manifest.json` and are read
by `ParityTests.V335_render_is_byte_identical_to_upstream`). At least these, each with its reach assertion:

| Type | Row | Branch it must reach | Source |
|---|---|---|---|
| tree | `uneven-down` | compact rows: canvas narrower than the v3.2.0 placement | `test/tree-rendering.test.mjs` |
| tree | `tall-right` | `topAligned`: root y near the top | `test/tree-rendering.test.mjs` |
| tree | `narrow-gap-right` | `chooseTreePlacement` narrows `gapX` | `test/tree-rendering.test.mjs` |
| tree | `emoji-label` | grapheme hard break (ZWJ emoji, combining marks, in a label longer than a line) | new |
| tree | `showcase-leaf-pairs`, `showcase-mixed-pairs`, `showcase-outline` | each Showcase fallback accepted; pure and mixed leaf pairs (`:238`) | `test/tree-timeline-showcase-layout.test.mjs` |
| timeline | `narrow-axis` | axis narrower than 960 | `test/timeline-rendering.test.mjs` |
| timeline | `showcase-stems` | at least one `<polyline data-timeline-stem` | `test/tree-timeline-showcase-layout.test.mjs` |
| timeline | `showcase-cleared-stems` | a card moved by `clearTimelineStems` (differs from the standard-profile render) | same |
| timeline | `showcase-years`, `showcase-offsets` | `YYYY-MM-DD` ticks; `UTC+hh:mm` suffixes across a DST change | `test/timeline-dst-ticks.test.mjs` |
| timeline | `emoji-title` | grapheme break in `wrapTitle` | new |
| waterfall | `wide-floor` | a width other than 760 chosen by `chooseWaterfallPlacement` | `test/waterfall-rendering.test.mjs` |
| waterfall | `showcase-caption` | `operationCaptionOffset` 28 | same |
| waterfall | `legend-default`, `legend-hidden`, `legend-entries` | two services: the service entries drawn, hidden by `mode: "hidden"`, relabelled by `entries` | new |
| waterfall | `astral-caption` | Showcase operation caption and tick label with an astral character and a ZWJ emoji (code-point iteration, the three emoji classes) | new |
| timeline | `legend-hidden`, `legend-all`, `legend-entries` | two event kinds without change marks: `meta.legend.mode` and an `entries` label / `visible` override change the legend | new |
| timeline | `far-span` | `spanHasMixedOffsets` on a span of more than 250 years (`render-timeline.mjs` about 350-360) | new |
| class | `grapheme-members` | a non-ASCII member token longer than a line (the test's own input is ASCII and takes the fast path) | new |
| sequence | `note-large`, `note-small` | `font-size="8.5"` and `font-size="7"` notes (a note that gains a line at 8.5) | `test/sequence-note-wrap.test.mjs` |
| sequence | `note-showcase-clearance` | Showcase: 7 because a later message loses clearance | same |
| sequence | `wide-canvas` | `automaticCanvasWidth` search result above the nominal width; a sublabel that forces it | `test/sequence-column-fit.test.mjs` |
| sequence | `two-participants`, `three-participants` | the 560 to 920 packing still holds; green from the start apart from the header y, because the packing loop is equivalent at v3.2.0: regression rows, exempt from decision 4's red-first rule | same |
| sequence | `han-note` | Han note rebalance and a note with an astral character (`render-sequence.mjs:249-260`) | new |
| sequence | `late-activation` | `contentBottom` ignores an activation with `to <= from` | new |
| sequence | `segment-titles` | segment label placement with a blocked title | `test/sequence-segment-labels.test.mjs` |
| lifecycle | `tall-arc-labels` | `assignArcHeights` with label + note arcs (rise differs from the level arithmetic) | `test/lifecycle-layout.test.mjs` |
| lifecycle | `label-clearance-retry` | `retryLabelClearance` kept | same |
| lifecycle | `top-self-loop`, `loop-lanes` | `retryTopSelfLoop` kept, with `partner` or `even` ports | same |
| lifecycle | `outside-return` | return route around the left margin | same |
| lifecycle | `terminal-bypass` | bottom rail | same |
| lifecycle | `compact-spine` | spine gap 40 where the plain layout is too wide | same |

The task ends with one full `node tools/capture-fixtures.mjs`, `git status` showing only new files and the manifest, and
a list of which rows are red in the port (expected: all of them; the exceptions are settled before Task 2).

**Outcome of Task 1 (2026-12-15):** 90 rows in `tools/v335-seeds/C3.json` (tree 12, timeline 19, waterfall 12, class 2,
sequence 30, lifecycle 15), each rendered by Node with its reach regex, listed in
`tests/fixtures/diagrams/v335-svg-manifest.json`. Only the diagram's `<svg>` element is kept per row
(`tests/goldens/v335-svg/`, 2 MB in all; 90 full pages would be 85 MB) and compared by
`ParityTests.V335_svg_is_byte_identical_to_upstream`. All 90 are red before the ports. Differences from the table:
`legend-entries` does not exist (the timeline and waterfall schemas allow only `meta.legend.mode`); `late-activation`
cannot be built (an activation with `to <= from` or an unknown participant is rejected at both versions, so the
`contentBottom` filter only runs on inputs that fail); three rows that share a name with a C8 row carry the prefix
`plain-`. About a third of the rows render the same SVG at v3.2.0 apart from the always-on bytes: they are regression
rows for code that was restructured, not discriminators.

### Task 1b: shared pieces more than one type needs (main session, before the worktrees)

Found by the plan review; each is pinned by a Node-captured fixture in `tests/fixtures/js/` and a `SharedLayerTests` fact.

| Piece | Upstream | Port | Needed by |
|---|---|---|---|
| `oneEditAway`, `referenceSceneSize`, `referenceCandidates`, `parentCandidates` (pure; no probing, no bundles) | `reference-repair.mjs:17-72` | new `Shared/ReferenceCandidates.cs` | evidence of tree and waterfall `missing-parent`, timeline `unknown-lane` |
| `validateTranslations` (`unknownKeys`, `placeholderMismatches`) | `i18n.mjs` | `Shared/I18n.cs`, over the existing `OverrideReport` pieces | timeline `validateHeaderOverflow`, waterfall `header-overflow` |
| `\p{Extended_Pictographic}`, `\p{Regional_Indicator}`, `\p{Emoji_Modifier}` as range tables, generated from Node like the existing tables | used at `render-waterfall.mjs:455-457`, `:475-477` | `Js/JsText.cs` | waterfall caption width; any type task that meets the same classes |

### Tasks 2 to 7: one per type (parallel, a worktree each)

Per type: port the v3.3.5 renderer function by function from
`git -C C:/projects/archify diff -w v3.2.0 v3.3.5 -- archify/renderers/<type>/render-<type>.mjs` next to the v3.3.5 file,
leaving out what the "Not in C3" table names. Done when every row of that type is green in
`Render_is_byte_identical_to_upstream`, `Evidence_render_is_byte_identical_to_upstream`,
`V335_render_is_byte_identical_to_upstream` (card C3 rows) and the explainer rows that embed the type, and no other test
of the type got redder (the layout-report and fault-receipt rows may stay as they are). Order inside a task: always-on
bytes first (turns the corpus green), then one fixture row at a time.

### Task 8: merge, full run, review

Merge the six branches, run the full capture once more (it must change nothing), full Core / Cli / Mcp run against the
PORT-020 numbers (Core 618, Cli 258, Mcp 3): expected about 77 Core and 40 Cli rows fewer, none more except rows this
plan names. Then the implementation review (Mistral Vibe) and the final review (Fable subagent).

**Outcome of Tasks 2 to 8 (2026-12-15):** one commit per type, cherry-picked onto `repin-335`: waterfall `0f719e0`,
timeline `206d0e4`, sequence `c20ac3a`, class `ed4dcb9`, tree `f0e64fd`, lifecycle `0260048`; then `168bb29` (one
`ArchifyNet.RenderDiagramHtml` for `Render` and the lifecycle rechecks, which had carried a private copy; the DST test's
header assertion moved to v3.3.5). Against `d4463e8` (failures listed per test, none newly failing): Core 708 → 527, Cli
without browser 189 → 172, Cli browser 69 → 43, Mcp 3 → 3. Every C3 row is green except two stated deviations:
`v335-showcase-offset-seconds` (Africa/Monrovia history, TZ-001) and `v335-han-note` (Han word breaks, WB-001). The
second full capture changed nothing beyond the T1 rows. Reviews `docs/reviews/2026-12-15-PORT-021/`: Mistral Vibe 0/1/3,
Fable 0/2/0, all three SHOULD-FIX taken (`62066c3` sequence failure order, `c9b12ba` 12 waterfall caption-width rows,
`bda6187` V8's `10 **` in the waterfall tick step). What C3 leaves for later cards is written on PORT-023, PORT-029 and
PORT-032.

## C# traps (from the surveys; each type task reads its survey section first)

- `Array.prototype.sort` is stable; `List.Sort` is not: `Js.Sort` or `OrderBy`. Comparators with ties: lifecycle
  `assignArcHeights` (four keys), `terminalExitBypass` proposals, `routeCost`; sequence `placed.sort(y)`, boundaries.
- `Math.round` rounds half up (`Js.Round`); `Math.max(...[])` is `-Infinity`, `Math.min(...[])` is `Infinity`.
- `Math.hypot` through `Js.Hypot`; number to string through the port's existing formatter (`-0` prints `0`).
- `Intl.Segmenter` graphemes: `Js.Graphemes`; keep upstream's ASCII fast paths so ASCII never reaches it. `/\p{Script=Han}/u`
  through the existing Han tokenizer in `JsText.cs`; `\s` through `JsRegex`.
- `Map` / `Set` iterate in insertion order (`JsMap`, `JsSet`); a `Set` of numbers treats `-0` and `0` as one.
- Lifecycle mutates `states` in `layout()` and restores them with `Object.assign` after a failed retry: copy and restore
  exactly the fields upstream restores (`x`, `cx`, `y`, `width`, `height`).
- Lifecycle uses exceptions as control flow: `retryTopSelfLoop` catches a diagnostic with code
  `lifecycle/crowded-side-transitions`; the `compactSpine` recompile swallows any error that carries diagnostics.
  `Diagnostics.WithIsolatedRecording` (C2) is the scope.
- Sequence caches segment label placement per segment object (`WeakMap`): key the C# cache by reference.
- `for (const ch of text)` and `Array.from(text)` iterate code points, not UTF-16 units (`render-waterfall.mjs:461`, `:481`:
  an astral character is one `ch` of `textUnits` 2): enumerate `Rune`s. A `u`-flag regex class such as
  `[^\s\p{Script=Han}]+` (`render-sequence.mjs:255`) matches whole code points; `JsRegex` rejects `\p{`, so these are
  hand-written tokenizers over runes with the range tables of `JsText.cs`.
- Timeline offsets and years: the port's time-zone code path (`TimeZoneInfo` against V8's ICU) decides the DST rows; the
  existing `dst-*` fixtures show the pattern.

## Assumptions

- A1. Without `change` / `emphasis` / `drilldowns` / `href` in the input, `change-marks.mjs` and the drilldown helpers add
  no byte and move nothing (both surveys, from the guards in the file; the C8 rows prove the other direction later).
- A2. The class corpus needs only the CSS line: `planClassRelationships` changes nothing on the five class inputs that
  render (survey 3, measured). A class input whose relationships v3.3.5 re-routes stays red until C5; the `grapheme-members`
  row has no relationship.
- A3. The lifecycle `compactSpine` verdict of the port's v3.2.0 checker equals upstream's for the fixture (decision 2).
  Not verifiable by reading; the fixture row is the only guard until C11.
- A4. `StringInfo` text elements equal V8's grapheme clusters for the emoji and combining sequences in the fixtures (the
  rows prove it for exactly those strings; a mismatch elsewhere is the known limit already written on `Js.Graphemes`).
- A5. No shared-layer function is missing: `meetsDesktopReadabilityFloor`, `maxWideReaderCanvasWidth`,
  `minimumRenderedTextWidth`, `conservativeHeaderTextWidth`, `findReadableLegendAxisWidth`, `Arrowhead`,
  `RouteCrossings`, `RouteProposalClearance`, the `AutomaticLabels` options are in the tree since PORT-020 (the plan review
  checked the imports of all six renderers; the three missing pieces are Task 1b). A function
  found missing during a type task is ported in that task and listed in the card conclusion.
