The diff d4463e8..168bb29 is sound on rendered bytes: no divergence found for a schema-valid input that renders. Two findings, both SHOULD-FIX: one on failure-receipt order, one on a fixture that cannot fail.

Method: five parallel slices (timeline, tree + waterfall, lifecycle + page assembly, sequence, class) read each upstream file next to its port to the end. Upstream was run in Node where a question could be settled that way. The port was not run, so port behaviour is by reading. I re-checked both findings against the files myself.

## Findings

**S1 — SHOULD-FIX — a sequence failure with more than one fault lists its diagnostics in a different order than upstream. VERIFIED** (upstream run in Node; port by reading).

- **Where:** `src/Archify.Net.Core/Sequence/SequenceRenderer.cs:13` (bare `scene.ValidateSequence()`), `:962-976`, `:1014-1019`, `:1296`; upstream `render-sequence.mjs:1495-1500` and `:1687`.
- **Cause:** v3.3.5 runs `validateSequence()` inside `withIsolatedDiagnosticRecording` and republishes `error.archifyDiagnostics` once, in `problems` order. v3.2.0 called it bare (line 1096), and the port still does.
  - The `Geometry.Clean*Problems` helpers record straight into `ctx.Diagnostics` as they run (`Geometry.cs:1115` and siblings).
  - Participant diagnostics sit in a local list until the throw.
  - `DiagnosticSink.RendererFailure` returns `recorded` whenever it is non-empty (`Diagnostics.cs:164-166`).
- **Input** (schema-valid, at `C:\Users\marti\AppData\Local\Temp\claude\s\147100958874\scratchpad\r3\sequence\order.json`):
  - `meta: { quality_profile: "showcase", viewBox: [920, 520] }`
  - participants `a` (label "A participant with a very long label indeed"), `b`, `c`
  - `segments: [{ label: "phase", from: 200, to: 300 }]`
  - messages `a→c` at `y: 200` and `a→b` at `y: 260`
- **Upstream receipt:** `sequence/participant-label-overflow`, `composition/container-border-run`, `sequence/segment-message-border-run`.
- **Port receipt:** `composition/container-border-run`, `sequence/participant-label-overflow`, `sequence/segment-message-border-run`.
- **Why the accepted list does not cover it:** this is order, not repair content, and the "Not in C3" table does not name it. The fixtures of `Sequence_fault_diagnostics_match_upstream_receipt` (`ParityTests.cs:511`) each carry one fault, so no test sees it.
- **Fix:** in `Render`, run `scene.ValidateSequence()` inside `ctx.Diagnostics.WithIsolatedRecording(...)`, catch `ArchifyDiagnosticException`, and rethrow through `ctx.Diagnostics.ThrowDiagnosticError(e.Message, e.Diagnostics)`. Add one two-fault receipt fixture. Otherwise write it onto PORT-032 explicitly.

**T1 — SHOULD-FIX — row `astral-caption` cannot fail on wrong caption-width arithmetic. VERIFIED** (upstream run in Node; port read to the end).

- **Where:** `src/Archify.Net.Core/Waterfall/WaterfallRenderer.cs:450-506` (`SingleEmojiGlyph`, `RenderedWaterfallSvgWidth`, `ConservativeWaterfallCaptionWidth`); upstream `render-waterfall.mjs:449-501`.
- **Why the row is insensitive:** the width only decides `operationCaptionOffset` 10 or 28, or the overlap rejection. In the seed the long span name pushes the axis to x=377. The caption's right edge is about x=117 against a limit of about 360. Counting all 28 UTF-16 units at 1.06 em still gives about 325, so any plausible implementation produces the same golden.
- **Discriminating input:** the `showcase-caption` seed with `meta.locale: "en"` and `meta.translations["waterfall.operation"]` set to a repeated unit. Upstream flips from caption y=72 to y=54 between these repeat counts:

  | Unit | y=72 (offset 10) | y=54 (offset 28) |
  |---|---|---|
  | 🇹🇼 (flag) | 18 | 19 |
  | 👍🏽 (modifier) | 18 | 19 |
  | 👨‍👩 (ZWJ) | 18 | 19 |
  | 🚀 (astral pictograph) | 18 | 19 |
  | U+1D400 (astral letter) | 29 | 30 |
  | e + U+0301 (mark) | 29 | 30 |

- **Fix:** add the two rows either side of the boundary per class to `tools/v335-seeds/C3.json`. The port reads as producing the upstream value for all six, so this is a test gap, not wrong bytes.

## Q1 — round 1 findings marked TAKEN

| Item | Status | Evidence | Is the test real? |
|---|---|---|---|
| F1 timeline `meta.legend.mode` | FIXED | `TimelineRenderer.cs:366-370` against `render-timeline.mjs:578-581` | Yes. Rows `plain-legend-hidden` and `plain-legend-all` (four kinds) both differ from v3.2.0 output. |
| F2 `ReferenceCandidates` | FIXED | `TimelineRenderer.cs:688`, `:712-720`; `TreeRenderer.cs:356-368`; `WaterfallRenderer.cs:575-588`; `Shared/ReferenceCandidates.cs` | Partly. `SharedLayerTests.Reference_candidates_match_node` pins the pure functions. The call sites are thin: timeline `unknown-lane` only with `candidates: []`; tree and waterfall `missing-parent` receipt rows are red until C14. |
| F5 waterfall legend gate | FIXED | `WaterfallRenderer.cs:207-215` | Yes. `legend-default`, `plain-legend-hidden`, `legend-hidden-statuses` all reach it. |
| F7 code points and emoji classes | FIXED in code | `WaterfallRenderer.cs:444-506`, `Js.CodePoints`, tables pinned by `JsTextTests.cs:124` | No: the row reaches the path but does not discriminate (T1). |
| `far-span` | FIXED | `TimelineRenderer.cs:787-804` against `:342-358` | Weak. Both `far-span` rows skip the 90-day loop, and the result is the same if the port ran it anyway. The `> 250 * year` condition is correct by reading only. |
| `han-note` | Path ported | `WrapNoteText` at `SequenceRenderer.cs:415-441`, `HanTokens` at `JsText.cs:349` | Row exists and reaches the rebalance; it stays red only for the accepted `Js.WordBreaks` deviation. |
| `showcase-mixed-pairs` | FIXED | `TreeRenderer.cs:133-157` | Yes. Upstream accepts the `'mixed'` candidate for the seed (8 stacked accents). |
| F3, F4, F6 | OBSOLETE as code | Plan text and Task 1b only | n/a |

## Q2 to Q7 — nothing found

- **Timeline (Q2):** every function in the question was compared and matches: `clearTimelineStems`, `routeTimelineStems`, `zoneOffset` / `offsetLabel` / `isRepeatedWallTime` / `spanHasMixedOffsets`, `showOffsets` / `showYear` / `dateLabel`, `layoutAxis`, `wrapTitle` with the grapheme break, `resolveLegend` wiring, `placeTimeline`, `chooseTimelinePlacement`, `measureHeader`, `validateHeaderOverflow` without the C14 probe.
  - `minimumTimelineCanvasHeight` is not ported although the "In C3" row names it (`TimelineRenderer.cs:114`, `:1125` defer it). Its only caller is the legend `widthRepair` (`render-timeline.mjs:831`), which is C14, so no rendered byte depends on it. C14 should know that `widthRepair` also changes the `legend/label-too-wide` subject path and evidence keys (`legend.mjs:190-199`), not only the fix text.
- **Tree (Q3):** `measureRows` with the centre snap, `placeTree`, `topAligned`, `chooseTreePlacement`, `tokenizeTreeLabel`, `wrapText`, `validateStructure` and the canvas-overflow evidence match.
  - Fallback order is pure pairs, mixed pairs, then `direction: right`, gated as upstream (`TreeRenderer.cs:133-157` against `render-tree.mjs:516-535`).
  - The narrowed catch is equivalent for every schema-valid input. Inside the `try`, `validateStructure` has already passed on the same nodes and the canvas check needs an authored `meta.viewBox`, which the enclosing block excludes. So no diagnostic can be thrown there on either side.
  - What is left upstream is a `RangeError` from recursion depth, and the outer compile hits that depth first.
  - The port runs the canvas check in the constructor before `ShowcaseFallback` where upstream runs it after; harmless, the two are mutually exclusive on the authored canvas.
- **Waterfall (Q4):** `chooseWaterfallPlacement`, `canvasWidthAt`, `measureCanvas` (including both binary searches), `invalid-timing` rounding, `header-overflow`, `operationCaptionOffset`, `operation-caption-overlap` and the legend match.
- **Lifecycle (Q5):** all functions in the question match.
  - `assignArcHeights`: the four-key comparator goes through the stable `Js.Sort`.
  - The restore covers `Width, Height, X, Cx, Y, Cy, Offset`, the full set `layout()` writes, at the three restore sites (`LifecycleRenderer.cs:428`, `:512`, `:692`).
  - Only `lifecycle/crowded-side-transitions` is caught in the top-self-loop retry; everything else escapes on both sides.
  - The compactSpine and loop-lane rechecks swallow any error that carries a diagnostic; others rethrow. Discarded candidates record nothing into the outer sink on either side.
  - `placeLabelsWithOutsideReturn`, `terminalExitBypass`, `routeSceneIsClear`, `placeLabels`, `legendCatalog`, `validateStructure` match.
- **Sequence (Q6):** header label y 29/34/43 with `fittedTextOffset`, the note functions, `automaticCanvasWidth` and its helpers, the `contentBottom` filter, segment label placement with reference-keyed caches, and every `validateSequence` gate match. No rendered-byte difference; S1 is the only finding.
- **Class (Q7):** `fillLines` (ASCII fast path decided per over-long piece, as upstream), `attributeTypeText` and the in-scope gates match in order, codes, messages and evidence.

## Q8 — inactive constants

Every C8 / C14 / C5 constant equals what upstream's call returns for an input without `change`, `emphasis`, `drilldowns` or `href`, in all six types. No call site differs.

## Q9 — page assembly

Same page, same verdict. The lifecycle rechecks call the one `ArchifyNet.RenderDiagramHtml(ctx, svg, RenderCards(lifecycle.cards))` that `Render` uses; locale, preset, explanations and payloads derive from `ctx.Diagram`, and the diagram button is off for lifecycle on both sides. `RepairOutputIsClean` (`LifecycleRenderer.cs:555-564`) has the showcase and standard conditions of `reference-repair.mjs:73-82`.

## Q10 — assumptions and the tests that prove them

| Assumption or choice | Test |
|---|---|
| A1 (inactive change marks add no byte) | The C3 rows of `V335_svg_is_byte_identical_to_upstream`, none of which carries those fields. |
| A2 (class corpus needs only the CSS line) | The five class corpus rows of `Render_is_byte_identical_to_upstream`. |
| A3 (v3.2.0 checker verdict equals upstream's) | Only rows `compact-spine` and `loop-lanes*`. All 15 lifecycle seeds are showcase, so the standard branch of the verdict has no test. No row combines a recheck with `cards` or `meta.legend`. |
| A4 (graphemes) | Only the strings in the emoji rows. |
| A5 (no shared function missing) | None as such; the green rows imply it. |
| Tree narrowed catch | None. Equivalence is by reading. |
| Quality profile from options (sequence, lifecycle) | None for these two types. Every C3 row sets `meta.quality_profile` and none passes `RenderOptions.Quality`; the option tests cover workflow, dataflow, architecture and ERD. No caller can hit a disagreement, since upstream's only entry passes `env \|\| meta.quality_profile`. |
| Class `minimumClassSourceTextPx` count | None, and none needed: the count is exact. `placeAutomaticLabels` never drops a label and the function only tests the count for zero. |
| Lifecycle rechecks on `ArtifactChecker` | Same rows as A3. |

Paths in scope with no seed row, compared by reading only:

- **Timeline:**
  - the wide binary search of `chooseTimelinePlacement` (a one-lane timeline with a 215 to 275 character lane label reaches it);
  - the `legacyAxisWidth < 420` return;
  - the 90-day loop of `spanHasMixedOffsets`;
  - the dense-group step tables of `routeTimelineStems`;
  - the `timeline/header-overflow` throw.
- **Waterfall and tree gates:** `header-overflow`, `operation-caption-overlap`, `invalid-timing` rounding, `tree/canvas-overflow`.

For C5, not a finding against this card: `ClassRenderer.cs:1030` still builds the "Label … overlaps type" hint with the v3.2.0 call; upstream `render-class.mjs:1488-1492` now passes `viewBox`, `[...types, ...markers]` and `{strictObstacles: true}`.

BLOCKING: 0, SHOULD-FIX: 2, ACCEPTED-RISK: 0
