REVIEW ONLY. Make no file changes in either repo, run no state-changing git command, run no dotnet build or test. You MAY run
`node` read-only to settle what upstream returns (import the upstream module by file URL from C:/projects/archify/archify, or a
plain `node -e` for a language question); a script you need goes in
C:\Users\marti\AppData\Local\Temp\claude\s\147100958874\scratchpad\r3\ and nowhere else. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5; read the older revision with
`git -C C:/projects/archify show v3.2.0:archify/<path>` and `git -C C:/projects/archify diff -w v3.2.0 v3.3.5 -- archify/<path>`.

Do not open any file named round-2-* in docs/reviews/2026-12-15-PORT-021: this is an independent final review.

# What is reviewed

An IMPLEMENTATION: the commits `d4463e8..168bb29` on branch `repin-335` of C:\Projects\Archify.Net
(`git log --oneline d4463e8..168bb29`, `git diff d4463e8..168bb29 -- src tests/Archify.Net.Core.Tests`). About 2,700 added
lines in eight files.

The repo is a C# port (.NET 10) of the Node tool archify (upstream checkout C:\projects\archify, skill root
C:\projects\archify\archify). The bar is output byte-identical to upstream. This card (PORT-021, chain card C3 of the re-pin
from v3.2.0 to v3.3.5) moves six renderers to v3.3.5 for inputs that render: timeline, tree, waterfall, lifecycle, sequence,
and class without its relationship router. The plan is docs/superpowers/plans/2026-12-15-port021-six-renderers-335.md: its
"In C3" table is the scope per type, its "Not in C3" table names what is deliberately left for later cards (written in the
code as inactive constants or comments marked `ponytail: C8` / `C14` / `C5` / `C9`), its "C# traps" list and its
assumptions A1 to A5. The branch is red by design until the chain ends.

Port file -> upstream file (upstream at v3.3.5, all under `archify/renderers/`):

| Port | Upstream |
| --- | --- |
| src/Archify.Net.Core/Timeline/TimelineRenderer.cs | timeline/render-timeline.mjs |
| src/Archify.Net.Core/Tree/TreeRenderer.cs | tree/render-tree.mjs |
| src/Archify.Net.Core/Waterfall/WaterfallRenderer.cs | waterfall/render-waterfall.mjs |
| src/Archify.Net.Core/Lifecycle/LifecycleRenderer.cs | lifecycle/render-lifecycle.mjs (+ `repairOutputIsClean`, shared/reference-repair.mjs:73-82) |
| src/Archify.Net.Core/Sequence/SequenceRenderer.cs | sequence/render-sequence.mjs |
| src/Archify.Net.Core/Class/ClassRenderer.cs | class/render-class.mjs |
| src/Archify.Net.Core/Archify.cs (`RenderDiagramHtml`) | the page assembly of cli.mjs `renderDiagramHtml` |

JS-semantics helpers in src/Archify.Net.Core/Js (`Js.Sort`, `Js.Round`, `Js.Hypot`, `Js.Graphemes`, `Js.CodePoints`,
`Js.WordBreaks`, `Js.IsPictographic` / `IsEmojiModifier` / `IsRegionalIndicator`, `JsMap`, `JsSet`, `JsRegex`), the shared
layer in src/Archify.Net.Core/Shared (ported at v3.3.5 by PORT-020). Tests: `ParityTests` in tests/Archify.Net.Core.Tests
(`Render_is_byte_identical_to_upstream`, `Evidence_render_is_byte_identical_to_upstream`,
`V335_render_is_byte_identical_to_upstream`, `V335_svg_is_byte_identical_to_upstream`); the 90 C3 fixture inputs are
tools/v335-seeds/C3.json (Node renders each and asserts by regex that it reached its branch, tools/capture-fixtures.mjs),
the goldens tests/goldens/v335-svg/, the manifest tests/fixtures/diagrams/v335-svg-manifest.json.

Measured on the branch at 168bb29 (Category!=Browser): Core 527 failing against 708 at d4463e8, none newly failing; every
C3 row is green except the two in the accepted list below.

# Earlier rounds, the plan, and what is accepted

- Plan: docs/superpowers/plans/2026-12-15-port021-six-renderers-335.md. Its decisions 1 to 5 and the "Not in C3" table
  override the surveys.
- Round 1 (plan): docs/reviews/2026-12-15-PORT-021/round-1-plan-out.md and round-1-plan-decisions.md. Read both.
- No assumption register exists for this target; the plan's "Assumptions" section (A1 to A5) stands in for it. Do not
  re-raise A3 or A4 (ACCEPTED-RISK in round 1) unless this diff affects them; then say how.
- Accepted for now, do not report (unless this change makes one worse; then say how):
  - everything in the plan's "Not in C3" table, each row with its card (C5 = PORT-023, C8 = PORT-026, C9 = PORT-027,
    C14 = PORT-032): change marks, emphasis, drilldowns, href, repair bundles and probes (`supportedFixes`,
    `verifiedRepair`, `candidates` filled by repair discovery), the class router, the layout report `ok` key;
  - row `v335-showcase-offset-seconds` (timeline, Africa/Monrovia 1972): the OS zone table has no history before the
    zone's first transition, a stated deviation (`docs/deviations.md`, card TZ-001);
  - row `han-note` (sequence): `Js.WordBreaks` splits Han per grapheme where V8's ICU uses a dictionary, a stated
    deviation (`docs/deviations.md`, the remarks of `ArchifyNet.Render`);
  - failing layout-report rows (C9), fault-receipt rows that differ only by repair content (C14), C8 rows of
    `V335_render_is_byte_identical_to_upstream`, explainer rows failing outside these renderers.
- Stated choices in the diff, review them:
  - Tree's Showcase `direction: right` fallback (`render-tree.mjs:528-534`, a bare `catch {}`) catches only
    `ArchifyDiagnosticException` in the port, on the reading that every throw site in render-tree.mjs is a diagnostic
    (`fail`, `throwDiagnosticProblems`, `throwDiagnosticError`), so any other exception is a port bug to surface.
  - Sequence and lifecycle read the quality profile from the render options (falling back to `meta.quality_profile`)
    where upstream reads `process.env.ARCHIFY_QUALITY_PROFILE` (plan decision 3).
  - Class `minimumClassSourceTextPx` counts every renderable labelled relationship until C5, where upstream counts
    `labelPlacement.labels` from the router.
  - Lifecycle's compactSpine and loop-lane rechecks call the port's v3.2.0 `ArtifactChecker` (plan decision 2).

Scope: the diff named above against upstream v3.3.5. Not wanted: style, naming, praise, features deferred to later
cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of round 1 marked TAKEN that concerns code or a fixture (not plan text): FIXED / NOT FIXED /
   OBSOLETE, with evidence (file:line or the test that proves it). Is that test real and does it exercise that path? In
   particular F1 (timeline `meta.legend.mode`), F2 (`ReferenceCandidates` in tree / waterfall / timeline evidence), F5
   (waterfall legend gated on `mode !== 'hidden'`), F7 (code-point iteration and the three emoji classes in the waterfall
   caption width), and the rows `far-span`, `han-note`, `showcase-mixed-pairs`.

For questions 2 to 8: read each upstream function next to its port, function by function, within the type's row of "In
C3". For every finding name file, line, a concrete input that passes the schema, and the two differing results;
"looks fine" needs no text. Weigh first what a fixture row does not reach (the plan says which rows exist).

2. Timeline: `chooseTimelinePlacement` / `placeTimeline` / `layoutAxis`, `minimumTimelineCanvasHeight`,
   `clearTimelineStems` / `routeTimelineStems`, `showOffsets` / `isRepeatedWallTime` / `spanHasMixedOffsets` /
   `offsetLabel` / `showYear` / `dateLabel`, `measureHeader` + `validateHeaderOverflow`, `wrapTitle` grapheme break, the
   kind legend through `resolveLegend`.
3. Tree: `measureRows` / `placeTree(compactRows)` with the centre snap, `topAligned`, `chooseTreePlacement`,
   `tokenizeTreeLabel` and the grapheme hard break in `wrapText`, the Showcase fallbacks and the order they are tried,
   `validateStructure` and canvas-check evidence. Is the narrowed catch (above) equivalent for every schema-valid input?
4. Waterfall: `chooseWaterfallPlacement` / `canvasWidthAt` / `measureCanvas`, the `invalid-timing` rounding case,
   `header-overflow`, `operationCaptionOffset` and `operation-caption-overlap`, the legend.
5. Lifecycle: `assignArcHeights` (stable sort, four keys), `layout()` mutation of `states` and the exact fields restored
   after a failed retry, `retryLabelClearance`, `retryTopSelfLoop` / `layoutTopSelfLoop` / `layoutLoopLanes` (exceptions
   as control flow: which diagnostics are caught, which escape, what is recorded), `placeLabelsWithOutsideReturn`,
   `terminalExitBypass`, `routeSceneIsClear`, `placeLabels`, the `compactSpine` recompile, `legendCatalog`,
   `validateStructure`.
6. Sequence: header label y and `fittedTextOffset`, `selectNoteFontSize` / `largerNotesLoseClearance` / `measureNote` /
   `noteBreakClusterIndex`, `automaticCanvasWidth` / `timelineLabelWidths` / `timelineLabelsFit` / `sublabelMinimumAt` /
   `participantSpreadGeometry` / `headerRowFits`, the `contentBottom` filter, segment label placement (per-segment cache
   keyed by reference), the activation rejections and structured codes of `validateSequence`.
7. Class: the grapheme `fillLines` with its ASCII fast path, `attributeTypeText`, the gates of `validateClassDiagram` in
   scope.
8. Every inactive C8 / C14 / C5 constant written in place of a call: for an input WITHOUT `change`, `emphasis`,
   `drilldowns` or `href`, is the constant exactly what upstream's call returns? Name any call site where it is not.
9. `ArchifyNet.RenderDiagramHtml` (Archify.cs) and its lifecycle caller: is the page the lifecycle rechecks build the
   same page upstream's `renderDiagramHtml` builds at `render-lifecycle.mjs:1488` and `:1525` (cards, locale, preset,
   explanations, payloads, diagram button)?
10. Every ASSUMPTION the design depends on (plan A1 to A5, and the stated choices above): name the test that proves it,
    or say none exists.

# Finding format

Each finding: a severity (BLOCKING = a wrong claim the design rests on, or wrong bytes on realistic schema-valid input;
SHOULD-FIX; ACCEPTED-RISK), the file and line, the concrete input that goes wrong, a fix, and VERIFIED (you ran upstream
or read both sides to the end) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
