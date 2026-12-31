### Findings

1. **BLOCKING** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L49)
   - **Issue:** Tree row 7 omits `TREE_CONNECTOR_CLAMP = { segment: CONNECTOR_CORNER_CLAMP.segment }` (i.e. `approach = 0`) from [render-tree.mjs](file:///C:/projects/archify/archify/renderers/tree/render-tree.mjs#L820-L848). In the port, both `ConnectorStyle.ConnectorPath` and `ConnectorRoute` ([ConnectorStyle.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ConnectorStyle.cs#L6-L39)) default `approach` to `ConnectorStyle.CornerApproach` (`20`).
   - **Concrete input:** Any downward tree at default `gapY = 56` (e.g. `payment-platform.tree.json`) has a `28px` final segment; with default `approach = 20`, the final corner clamps to `8` instead of `12`, altering every elbow `<path d=...>` and junction coordinate.
   - **Fix:** Specify passing `approach: 0` to both `ConnectorStyle.ConnectorPath` and `ConnectorRoute` in Tree row 7.
   - **Status:** VERIFIED

2. **BLOCKING** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L49)
   - **Issue:** Tree row 7 omits `isStackedLeafJunction` ([render-tree.mjs](file:///C:/projects/archify/archify/renderers/tree/render-tree.mjs#L828-L850)), which suppresses branch dots on stacked leaf runs in two places: pre-filtering parents whose children are all `stacked === true` before `connectorJunctions`, and post-filtering returned junctions whose member edges are all `stacked === true` (mixed groups).
   - **Concrete input:** Any downward tree with a stacked leaf list (`v350-balanced-stack.tree.json`, `v335-showcase-leaf-pairs.tree.json`, `v335-showcase-mixed-pairs.tree.json`) would emit spurious `<circle data-connector-junction=...>` dots along stacked leaf spines.
   - **Fix:** Add both `isStackedLeafJunction` filters to Tree row 7.
   - **Status:** VERIFIED

3. **BLOCKING** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L48)
   - **Issue:** Tree row 6 omits two exact geometry changes in `edgePoints` ([render-tree.mjs](file:///C:/projects/archify/archify/renderers/tree/render-tree.mjs#L619-L636)):
     1. Stacked child with `parent.toggleAt !== null`: changed from `[start, [spine, end[1]], end]` to `[start, [start[0], end[1]], end]` (avoids a `0.5px` diagonal when `spine` is fractional and `toggleAt = Math.round(spine)`).
     2. Rightward straight link (`Math.abs(start[1] - end[1]) < 2`): changed from rounded midpoint `y = Math.round((start[1] + end[1]) / 2); [[start[0], y], [end[0], y]]` to `[start, [end[0], start[1]]]` (uses `start[1]`, not an unrounded midpoint).
   - **Concrete input:** `v335-showcase-leaf-pairs.tree.json` / `v350-balanced-stack.tree.json` for (1); `archify-repository.tree.json` / `payment-platform.right.tree.json` for (2).
   - **Fix:** State both point lists explicitly in Tree row 6.
   - **Status:** VERIFIED

4. **BLOCKING** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L46)
   - **Issue:** Tree row 4 under-specifies `balancedLeafStacks` ([render-tree.mjs](file:///C:/projects/archify/archify/renderers/tree/render-tree.mjs#L36-L46), [L529-L552](file:///C:/projects/archify/archify/renderers/tree/render-tree.mjs#L529-L552)), omitting: `!splitLeafRun` in `automaticDown` (prevents candidate recursion), `all.length <= 48`, the height threshold `viewBox[1] * 10 / minimumFont > 774` (`900 - 126`), `>=` tie-breaking in `last`, candidate checks `candidate.readable`, `height + group.rowH <= viewBox[1]`, `projectedNodeTextPx(minimumFont, width) >= 6` (930px legacy floor), `clearBranches(report)` (node-node overlap and edge-through-non-endpoint-node — `ArtifactChecker` does not check tree edges because they have no `marker-end`), and checking the **full rendered HTML** via `ArchifyNet.RenderDiagramHtml` rather than bare SVG (bare SVG lacks `<meta name="archify-reader-contract" content="declared-wide-v1">` and falls back to the 930px budget).
   - **Concrete input:** A 6+ leaf stack Showcase tree whose split is readable at 1346px but fails the 930px `projectedNodeTextPx` floor, or whose split routes an edge through a sibling node (`clearBranches` fails while `ArtifactChecker` passes), or a declared-wide split checked on bare SVG.
   - **Fix:** Record all `balancedLeafStacks` guards, `clearBranches`, `!splitLeafRun`, and `ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(...))` in Tree row 4.
   - **Status:** VERIFIED

5. **SHOULD-FIX** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L24-L26)
   - **Issue:** Timeline row 5 omits the compact-placement entry guards (`automaticShowcase && !changeReview.active`, `events.length >= 2 * times.length && events.length <= 64`, `initial.cards.every(c => c.row === 0)`, `initial.segments.some(s => s.x1 - s.x0 > initial.viewBox[0] / 2)`) and acceptance guards (`compact.legendFits`, `measureHeader(false, compact.breaks.length).headerRight + layout.margin <= width`, `meetsDesktopReadabilityFloor`) ([render-timeline.mjs](file:///C:/projects/archify/archify/renderers/timeline/render-timeline.mjs#L735-L745)). Row 3 omits the inclusive x-check (`inner.left <= outer.x && outer.x <= inner.left + inner.width`, vs strict `<` in `clearTimelineStems`) and `Math.max(heights[inner.row], inner.height + laneStemGap - laneRowGap)` (computed from `inner.height`, not `heights[inner.row]`) ([render-timeline.mjs](file:///C:/projects/archify/archify/renderers/timeline/render-timeline.mjs#L643-L651)).
   - **Concrete input:** A 3-instant, 1-break timeline with `< 6` events, stacked rows, or an overflowing header/legend (would wrongly compact without those guards); a Showcase lane where an outer stem aligns exactly on a wrapped inner card's left/right border.
   - **Fix:** Spell out the entry/acceptance guards in Timeline row 5 and the inclusive x-bound + `inner.height` formula in Timeline row 3.
   - **Status:** VERIFIED

6. **SHOULD-FIX** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L25), [L43](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L43)
   - **Issue:** Both `render-timeline.mjs:550` and `render-tree.mjs:188` pass `Infinity` to `identifierLines`, while [WrappedLines.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/WrappedLines.cs#L272) declares `int maxLines = 3`. Separately, Tree row 1 says "`tokenizeTreeLabel` goes", but its port helper `Js.CjkWrapTokens` is directly called by the currently green [JsTextTests.Tree_and_timeline_splits_match_V8](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/JsTextTests.cs#L45-L51).
   - **Concrete input:** Passing `double.PositiveInfinity` to `WrappedLines.IdentifierLines` fails to compile; deleting `Js.CjkWrapTokens` breaks `JsTextTests.Tree_and_timeline_splits_match_V8`.
   - **Fix:** Note passing `int.MaxValue` (safe since `units >= 1` in both callers) or widening `maxLines` to `double`, and keeping `Js.CjkWrapTokens` (or updating `JsTextTests.cs` if removed).
   - **Status:** VERIFIED

7. **SHOULD-FIX** — [2026-12-31-port053-timeline-waterfall-tree-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md#L61-L62), [deviations.md](file:///C:/Projects/Archify.Net/docs/deviations.md#L15)
   - **Issue:** The Proof branch list misses seven new branches that no existing row reaches (see Q8 below). In addition, [deviations.md:15](file:///C:/Projects/Archify.Net/docs/deviations.md#L15) claims "Every other text path (tree, class, timeline wrapping; zh-CN locale) is byte-exact", which ceases to hold once `tree` and `timeline` send Han text through `WrappedLines.IdentifierLines` → `Js.WordBreaks` (ICU dictionary on Windows, grapheme fallback off Windows).
   - **Concrete input:** Off-Windows rendering of a Han tree label or timeline title where ICU dictionary breaks differ from per-grapheme balancing; any unexercised branch listed in Q8.
   - **Fix:** Expand the Proof branch list to include the unreached branches in Q8, and update [deviations.md:15](file:///C:/Projects/Archify.Net/docs/deviations.md#L15) in the same step that adds the Chrome-measurement deviation row.
   - **Status:** VERIFIED

---

### Answers to Questions

1. **Completeness of the two scope tables (hunk by hunk):**
   - **Waterfall (`render-waterfall.mjs`):** Compilation and SVG are unchanged; the diff only updates `renderFile()` for `rendererEnv`/`rendererContext`, `sourceWarnings`, and `diagram: wf` (CLI/PORT-065; `Archify.cs` already wires `ElementDetails.WithElementDetails`).
   - **Timeline (`render-timeline.mjs`):** Table omits:
     - Hunk 4: `findStem` still uses `clearance` (`4`) for box/rail clearance when `endGap = stemEndGap` (`8`), and `card.stem ??= findStem(clearance)`.
     - Hunks 7–8: `timeline/date-only-timezone` checks `tl.meta.timezone !== undefined` (even `"UTC"` fails); `timeline/invalid-timestamp` tests `DATE_ONLY.test(event.at)` per event for both message and `supportedFixes`.
     - Hunk 9: `fullDate` zero-pads year digits to 4; `showYear` also triggers `disambiguated = showYear || showOffsets` (`DISAMBIGUATED_TIME_ADVANCE` and `minimumTimeCardWidth`).
     - Hunk 10: `graphemeSegmenter` removed; non-CJK packing trims with `trimEnd()`.
     - Hunk 11: inclusive x-overlap and `inner.height + laneStemGap - laneRowGap` (Finding 5).
     - Hunk 12: compact placement's full entry/acceptance guards (Finding 5).
     - Hunks 16–18: `renderFile()` CLI wiring (PORT-065).
   - **Tree (`render-tree.mjs`):** Table omits:
     - Hunks 2 & 8: `clearBranches`, `checkTree` on HTML, `MAX_COMPARISON_NODES = 48`, `!splitLeafRun`, height threshold `> 774`, `last` `>=` tie-break, `height + group.rowH <= viewBox[1]`, `projectedNodeTextPx >= 6` (Finding 4).
     - Hunk 3: `balanced()` slash-word bailout, `Math.min(limit, units - 1)`, trim/filter, and per-line `<= limit` check; in `wrapText`, grapheme splitting after `[/.·]` now calls `append(segment)` onto `current` rather than unconditionally flushing `current` first.
     - Hunk 6: `balanceLines` runs on all `measured.values()`, requires equal line count, and accepts on `CJK.test(text)`, `candidate.join(' ') === text && lines.join(' ') !== text`, or strictly shorter max line width.
     - Hunks 7 & 10: `minimumFont` hoisted once above `chooseTreePlacement` over `measured.values()`.
     - Hunk 9: stacked `toggleAt` elbow `[start[0], end[1]]` and rightward straight link `[start, [end[0], start[1]]]` (Finding 3).
     - Hunks 12–15: `TREE_CONNECTOR_CLAMP` (`approach = 0`, Finding 1), `isStackedLeafJunction` pre/post filtering (Finding 2), `edgePaint`/`junctionPaint` maps, shared `data-tree-ancestors` intersection, and emitting junctions after edges.
     - Hunks 1, 11, 16–17: `chooseTreeLayout` (deferred), `compileForDelivery`/`measureGlyphs` (deferred), `renderFile()` CLI wiring (PORT-065).

2. **Timeline, date-only at every instant-expecting site:**
   - *Parsing:* `Js.DateParse("YYYY-MM-DD")` returns UTC midnight (`DaysFromCivil * 86_400_000`) with `ValidCalendarDate` rejecting impossible dates. Use `\z` (not `$`) in C# `DATE_ONLY` so trailing `\n` does not match. Matches Node.
   - *DST & offset scans:* `timezone` is pinned to `"UTC"`, so `ZoneOffset` is always `0`, `showOffsets` and `tickMixedOffsets` short-circuit to `false`, and `showSeconds` is `false`. Matches Node.
   - *Ticks:* `(!dateOnly || candidate >= DAY)` forces whole-day intervals; `wallClockTicks` in UTC hits exact UTC midnights; `clockLabel` returns `dateLabel(w)`. Matches Node.
   - *Breaks:* All timestamps are exact multiples of `DAY`; break detection and `formatDuration` match Node.
   - *Legend & header repairs:* `measureHeader` formats `fullDate(firstWall)` (plus ` – ${fullDate(lastWall)}` with U+2013 if `multiDay`) and uses `breakCount`; `lastWall` must be a `Scene` field (currently local at [TimelineRenderer.cs:339](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Timeline/TimelineRenderer.cs#L339)) and `breakCount` must default safely before `this.breaks` is assigned. Matches Node.
   - *Reference repairs:* `SchemaValidator` already accepts `YYYY-MM-DD` and `referenceProbe` recompiles `TimelineRenderer` cleanly. Matches Node.
   - *Layout report:* `timezone: "UTC"`, raw `"YYYY-MM-DD"` in `events[].at`, UTC midnight ms in `events[].t` and `ticks[].t`. Matches Node.
   - *Viewer attributes:* `data-timeline-at` keeps `"YYYY-MM-DD"`, `data-timeline-ms` is UTC midnight ms, `data-node-context`/`<title>` uses `fullDate(wall(card.t))` without clock/offset, and `showYear` enables `disambiguated` width calculation. Matches Node.

3. **Timeline `placeTimeline` / `routeTimelineStems` order, wrapped-card condition, and `findStem` second attempt:**
   - *Order:* Per lane: pack rows & initial `heights` → `clearTimelineStems` → wrapped-card loop (grows `heights[inner.row]` and sets `outer.stemEndGap = laneStemGap / 2`) → compute `aboveExtent`, `lineY`, `aboveOffset`/`belowOffset`, `card.top`, `lane.height` → after `chooseTimelinePlacement`, run `routeTimelineStems` once.
   - *Exact condition?* No. Upstream ([render-timeline.mjs:643-651](file:///C:/projects/archify/archify/renderers/timeline/render-timeline.mjs#L643-L651)) runs only inside `automaticShowcase && !changeReview.active && members.length <= 64`, uses `members.find` with **inclusive** `card.left <= outer.x && outer.x <= card.left + card.width`, and sets `heights[inner.row] = Math.max(heights[inner.row], inner.height + laneStemGap - laneRowGap)` (from `inner.height`, not `heights[inner.row]`).
   - *Second attempt of `findStem`:* Move `baseEnd` and `(baseEnd - baseStart) * direction < 0` inside `findStem` returning `null` (not `continue` on the card loop), keep `clearance` (`4`) for box/rail clearance even when `endGap = stemEndGap` (`8`), and leave `baseStart`, `boxes`, `rails`, and `others` unmutated across attempts.

4. **Tree text (`balanced` vs `IdentifierLines`, fractional numbers):**
   - `balanced(text, limit)` still differs from calling `IdentifierLines` directly in four ways: (1) returns `null` if any whitespace word containing `/` has `textUnits(word) > limit`; (2) passes `Math.min(limit, units - 1)` instead of `limit` (forces a wrap in `balanceLines` when a widened column has `limit >= units`, and caps fractional `limit` in `(units - 1, units)`); (3) trims and drops empty lines; (4) returns `null` unless every line has `textUnits(line) <= limit`.
   - `lineLimit(font, maxWidth) = Math.max(4, maxWidth / (font * ADVANCE))` is now fractional (previously `Math.floor`). That fractional value reaches `IdentifierLines` (via `Math.min(limit, units - 1)`, affecting both line-fit bounds and `Balance`'s `(1 - width / limit)^2` raggedness cost) from `wrapText` (CJK labels) and from `balanceLines` (all multi-line labels and sublabels).

5. **Tree `readable` and constructor-first / fallback-after order:**
   - Yes, `readable` is computed once per `Scene` from its `ChooseTreePlacement` `viewBox` (with `minimumFont` computed over `measured.values()` before `ChooseTreePlacement`); if a fallback candidate wins, that candidate `Scene` is returned with its own `readable`.
   - Yes, constructor-first / fallback-after still holds:
     - *Authored `viewBox`:* `automaticDown` requires `authoredBox is null`, so authored canvas checks run in the constructor and `ShowcaseFallback()` returns `null` immediately.
     - *Throwing candidate:* `balancedLeafStacks` runs `Compile(..., splitLeafRun: group.Stack[0], discoverFixes: false)`, `RenderSvg()`, and `CheckTree` inside `WithIsolatedRecording`, catching only `ArchifyDiagnosticException`; `splitLeafRun != null` suppresses recursion.
     - *Checker on HTML:* Constructor-first ensures `edges` and paints are built before `candidate.RenderSvg()`, and `ArchifyNet.RenderDiagramHtml(ctx, svg, Utils.RenderCards(tree.Arr("cards")))` is side-effect-free on `ctx` and supplies the HTML `<meta name="archify-reader-contract" content="declared-wide-v1">` that `ArtifactChecker.Check` requires.

6. **Tree junctions (key order, paint, `data-tree-ancestors`):**
   - *Key order:* `ConnectorStyle.ConnectorJunctions` accumulates keys into a `JsSet<string>` in insertion order across `(x, y)` pairs (`x < y`) of `junctionEdges` (passed in ascending `edge.index` order), so `data-junction-keys` lists keys in first-seen ascending `edge.index` order.
   - *Paint:* Each member maps to `junctionPaint.get(edge.to)` (`tree-junction-trunk` for `edge.from === authoredRoot.id`, else `tree-junction-hued tree-hue-<hue>`). If every member shares the exact same non-empty class, that class is used; otherwise it falls back to `tree-junction-trunk`.
   - *`data-tree-ancestors`:* Intersects `ancestorsOf(edge.to)` across all member edges in `chains[0]` order (nearest common ancestor first, up to root); omits the attribute if empty.

7. **Existing green test this card can turn red:**
   - [JsTextTests.Tree_and_timeline_splits_match_V8](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/JsTextTests.cs#L45-L51), if deleting `tokenizeTreeLabel` also deletes `Js.CjkWrapTokens`.
   - Verified to stay green on current fixtures: `JsTimeTests`, `McpTemplateAndInlineTests`, `ParityTests.Timeline_dst_fixture_crosses_both_transitions`, `ParityTests.Tree_layout_report_equals_upstream_layout_json` (`tree-payment-platform`), `ParityTests.*_fault_diagnostics_match_upstream_receipt`, and `C14ReceiptTests`.

8. **Unreached branches and seeds to reach them:**
   - Already reached by existing rows: `StemEndGap` happy path (`v335-showcase-stems.timeline.json`), `balanceLines` (`v350-balanced-stack-long.tree.json`), `splitLeafRun`/`balancedLeafStacks` (`v350-balanced-stack*.tree.json`), and `stemX` (`v335-extra-cjk-labels.tree.json`, `archify-repository.tree.json`).
   - **Not reached by any existing row:**
     1. Timeline compact placement (`chooseTimelinePlacement`): Showcase timeline (no `change`, no `layout.width`) with 3 distinct instants, 1 break, 6+ events all on `row === 0`, and one segment `> viewBox[0] / 2` (e.g. 2 lanes × 3 events at `10:00`, `10:05`, `22:00`).
     2. Timeline `findStem(stemEndGap)` → `findStem(clearance)` fallback: Showcase lane where an outer card sits over a 2-line inner card (`stemEndGap = 8`) alongside a taller (3-line) inner-row neighbour that blocks the `8px` horizontal turn while `4px` clears it.
     3. Timeline `wrapTitle` CJK branch: Timeline with a Han/kana/Hangul event title exceeding 26 units (e.g. 16+ Han chars).
     4. Timeline date-only multi-year `showYear` outside Showcase: `standard` (or omitted profile) date-only timeline spanning two years (`2025-12-20`, `2026-01-10`).
     5. Timeline date-only `candidate >= DAY` tick filter and date-only break: Date-only timeline with a wide break and a 1–2 day segment (`2026-01-01`, `2026-01-02`, `2026-12-01`).
     6. Timeline `timeline/invalid-timestamp` calendar-date wording: Date-only timeline with an invalid date (`2026-02-30`).
     7. Timeline `timeline/mixed-time-precision` `!dateOnly` arm: Timeline whose first event has a time+offset (`2026-10-01T10:00:00Z`) and a later event is date-only (`2026-10-02`).
     8. Tree `wrapText` split after `/`, `.`, or `·`: Tree with a long path/dotted non-CJK label exceeding `limit` (e.g. `services/payments/reconciliation.worker.mjs`).
     9. Tree `balanced()` slash-word bailout: Tree with a CJK label containing a `/`-separated word longer than `limit` (e.g. `支付 services/payments/reconciliation/worker`).
     10. Tree mixed-paint junction fallback (`names.every(...)` false): Defensive/unreachable in a valid non-overlapping tree (every node has one parent, so edges sharing a start point belong to the same parent and same paint class, and no two edges share an end point); no realistic tree seed reaches it.

BLOCKING: 4, SHOULD-FIX: 3, ACCEPTED-RISK: 0
