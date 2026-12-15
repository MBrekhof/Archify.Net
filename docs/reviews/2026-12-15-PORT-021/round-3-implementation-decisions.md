# PORT-021, round 3 (implementation, final): decisions

- **Reviewer:** Claude Fable 5.2, in-session subagent, fresh context, told not to open any `round-2-*` file. It ran in
  parallel with round 2 and saw no part of it.
- **Wall time:** about 15 minutes (spawned 15:36, review 15:51).
- **Tokens:** not metered.
- **Cost:** not metered.
- **Reviewed:** the commits `d4463e8..168bb29` on `repin-335` against upstream v3.3.5. The reviewer read the six renderers
  in five slices and ran upstream in Node; it did not run the port.

**Counts:** BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 0. Round 1 (plan): 1/6/1. Round 1 findings on code or fixtures: F1, F2,
F5 FIXED; F7 FIXED in code, but its row did not discriminate (T1 below); F3, F4, F6 OBSOLETE (plan text). No rendered-byte
divergence found for a schema-valid input.

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| S1. A sequence failure with more than one fault lists its diagnostics in another order than upstream | TAKEN | Reproduced: `node archify.mjs validate sequence` and the port's `validate` on the reviewer's input differ at the first two receipt entries (`participant-label-overflow` / `container-border-run` swapped). The port now runs validation and the SVG inside `WithIsolatedRecording` and republishes the thrown diagnostics, as `evaluateSequence` / `renderSequence` do. The new test fails without the fix with exactly the reviewer's order. Core and Cli failure lists unchanged otherwise. | `62066c3`, `ParityTests.Sequence_failure_lists_diagnostics_in_upstream_order` |
| T1. Row `astral-caption` cannot fail on wrong caption-width arithmetic | TAKEN | Checked with Node: each of the six classes flips the operation caption from y=72 to y=54 exactly between the counts the reviewer gives (flag, modifier, ZWJ, pictograph 18/19; astral letter, combining mark 29/30). Twelve rows `caption-<class>-<n>` added to `tools/v335-seeds/C3.json`, each with its y as the reach regex. The full capture changed nothing else; all 12 rows are green in the port. | `c9b12ba`, `V335_svg_is_byte_identical_to_upstream` |

## Notes for later cards (not findings against this card)

- C14 (PORT-032): `minimumTimelineCanvasHeight` is not ported; its only caller is the legend `widthRepair`
  (`render-timeline.mjs:831`). `widthRepair` also changes the `legend/label-too-wide` subject path and evidence keys
  (`legend.mjs:190-199`), not only the fix text.
- C5 (PORT-023): `ClassRenderer.cs:1030` builds the "Label … overlaps type" hint with the v3.2.0 call; upstream
  `render-class.mjs:1488-1492` passes `viewBox`, `[...types, ...markers]` and `{strictObstacles: true}`.
- C11: A3 is proven only by `compact-spine` and `loop-lanes*`, all Showcase; the standard branch of `repairOutputIsClean`
  has no row. Re-run those rows after the checker rewrite.
- Paths in scope with no seed row, equal by reading only (no row added: each would need a contrived input, Martin's
  2026-10-24 rule): timeline wide binary search, `legacyAxisWidth < 420`, the 90-day loop of `spanHasMixedOffsets`,
  the dense-group step tables of `routeTimelineStems`, `timeline/header-overflow`; waterfall `header-overflow`,
  `operation-caption-overlap`, `invalid-timing` rounding; `tree/canvas-overflow`.
- Stated choices confirmed by reading: the tree's narrowed catch is equivalent for every schema-valid input; the class
  `minimumClassSourceTextPx` count is exact (only tested for zero); the quality profile from options cannot disagree
  with upstream's `env || meta.quality_profile` through any caller.

## Fixed after the last review

`62066c3` (S1) and `c9b12ba` (T1) were written after both rounds read `168bb29`; neither round saw them. S1 changes one call
site and is pinned by a test that fails without it; T1 adds fixtures only.
