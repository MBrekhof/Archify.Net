# PORT-053: timeline, waterfall and tree at v3.5.0 (chain card C4)

**Goal:** port what changed between v3.3.5 and v3.5.0 in `renderers/timeline/render-timeline.mjs` (+145/-63), `renderers/tree/render-tree.mjs`
(+278/-122) and `renderers/waterfall/render-waterfall.mjs`. Branch `repin-350`, red by design. This card turns its 120 red rows green
(`.superpowers/sdd/2026-12-31-port049/red-list.md`, "C4") and turns no green test red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-31-port052-shared-routing-checker-evidence-350.md`.

The three renderers are leaves: no other renderer calls them, so nothing here needs an option that keeps the old output.

## Waterfall

The renderer is unchanged. Its red rows differ only in the page-level `detail` text (`element-details.mjs`, ported by PORT-051 and wired in
`Archify.cs`). Expected: green without work here, or a small gap in the wiring. What is still red after the timeline and the tree is
compared with its golden first.

## Timeline (`Timeline/TimelineRenderer.cs`)

| # | Upstream lines | What |
|---|---|---|
| 1 | `titleLine` 15 to 18 | the constant |
| 2 | `routeTimelineStems` | the search becomes `FindStem(endGap)`, called with `card.StemEndGap` if set, then with the clearance; the early exit per card moves into it |
| 3 | `placeTimeline` | after `clearTimelineStems`: for each outer card whose stem still passes a wrapped card one row further in, `heights[inner.row]` grows and `StemEndGap = laneStemGap / 2` |
| 4 | `wrapTitle` | short titles return `[trimmed]`; Han, kana, Hangul or a word longer than the limit goes through `IdentifierLines`; the rest packs `\S+\s*` words |
| 5 | `chooseTimelinePlacement` | the compact placement for three instants with one break: `times.length * cardMaxW` wide, taken only when sides, rows, breaks and height stay the same |
| 6 | date-only | `DATE_ONLY` on the first event; zone fixed to UTC; `timeline/date-only-timezone`, `timeline/mixed-time-precision`, the calendar-date wording of `timeline/invalid-timestamp`; `clockLabel` gives the date; `showYear` also outside Showcase; ticks of a day or more; the caption is the date range; the card context is the full date |
| 7 | `measureHeader(mixedOffsets, breakCount)` | the caption for a candidate's own number of breaks |

`Js.DateParse` reads the schema's instant only; it gets the date-only shape (UTC midnight, as ES says). `deviations.md` line 17 stays true:
the schema still rejects every other shape.

**Order of the diagnostics:** `date-only-timezone` or `invalid-timezone`, then `mixed-time-precision`, then lanes, then events, as upstream.

## Tree (`Tree/TreeRenderer.cs`)

| # | Upstream | What |
|---|---|---|
| 1 | `lineLimit`, `balanced`, `wrapText` | the limit is no longer floored; `tokenizeTreeLabel` goes; CJK text goes through `IdentifierLines`; words split after `/`, `.` or `·` before they split per grapheme |
| 2 | `linesAt` | `target` keeps the chosen lines (same result, one call less) |
| 3 | `balanceLines` | after the shared column widths are known, a label is wrapped again in the same number of lines |
| 4 | `splitLeafRun`, `balancedLeafStacks` | a Showcase tree that is readable but taller than the desktop: the lowest leaf stack of six or more is split in two; the candidate must pass the checker without composition issues |
| 5 | `fitsNarrower` and `readable` | the three narrower candidates are tried as before; `readable` is returned with the scene |
| 6 | `stemX`, `edgePoints` | a parent within 2px of a child's centre takes that x for the whole stem; no more rounding of the straight link |
| 7 | `connectorPath`, `renderJunctions` | corner radius from `ConnectorStyle`, junction dots with the paint of the branch, two CSS rules |

**Not ported:**

- `measureText` and `compileForDelivery`: Chrome inside a render (chain decision 8). Without Chrome, upstream keeps the first result, and
  `measureText` is `textUnits` everywhere. A deviation row says so.
- `chooseTreeLayout`: only with `ARCHIFY_AUTOMATIC_REFLOW=1`.

**Diagnostics of candidates:** `balancedLeafStacks` compiles inside `WithIsolatedRecording` and swallows only `ArchifyDiagnosticException`.
The other candidates record nothing special, as upstream.

## Proof

- The 120 red rows. They hold date-only seeds with and without lanes, a mixed one, one with a time zone, a Han overflow and two balanced
  stacks (one of them long).
- New rows only for branches that no existing row reaches. Checked by disabling each branch once and running the three renderers' tests:
  `StemEndGap`, the compact placement, `balanceLines`, `splitLeafRun`, `stemX`, the split after `/`, `.` and `·`, the mixed junction paint.
  A branch that stays green gets a seed in `tools/v350-seeds/` and a capture.
- The full suite without Browser against the state after PORT-052.

## Steps

- [x] Gemini plan round, decisions.
- [x] Timeline, with the date-only parse.
- [x] Tree.
- [x] Waterfall rows; the deviation row for Chrome.
- [x] The branch check above; seeds where needed (one full capture, one shared capture).
- [x] Full suite; Gemini implementation round; one commit; card, summary row, handoff.
