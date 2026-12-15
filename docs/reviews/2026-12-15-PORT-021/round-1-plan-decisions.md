# PORT-021, round 1 (plan): decisions

- **Reviewer:** Mistral Vibe, `mistral-large-4-0` (the catalog's recommended model; the export names no active model),
  session `9890df79-cc56-dd6e-05c1-1b1d00860698`.
- **Wall time:** 9.7 minutes, one run, no failed runs.
- **Tokens:** 8,701,530 input (8,487,424 cached), 44,109 output.
- **Cost:** not priced by the tool.
- **Reviewed:** the plan `docs/superpowers/plans/2026-12-15-port021-six-renderers-335.md` against upstream v3.3.5 and the
  port tree. No code existed yet.

**Counts:** BLOCKING 1, SHOULD-FIX 6, ACCEPTED-RISK 1. No earlier rounds. The reviewer made no file changes.

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| F1. Timeline `meta.legend.mode` assigned to C8 on a false premise (BLOCKING) | TAKEN | Checked: `render-timeline.mjs:578` resolves the kind legend from `tl.meta?.legend`; v3.2.0 line 382 passed `undefined`. A timeline with two event kinds draws a legend without change marks. | Plan: timeline row of "In C3", the C8 row now names tree only, three `legend-*` timeline rows in Task 1 |
| F2. Gate evidence needs four pure functions of `reference-repair.mjs` | TAKEN | Checked the imports: `parentCandidates` / `referenceSceneSize` in tree and waterfall, `referenceCandidates` in timeline; none exists in the port. | Plan: Task 1b, `Shared/ReferenceCandidates.cs` |
| F3. Files more than one type task would edit | TAKEN | The F2 file and `validateTranslations` (`render-timeline.mjs:756`, `render-waterfall.mjs:380`, `:507`) are shared by two or three tasks. | Plan: Task 1b, done in the main session before the worktrees |
| F4. Decision 2 needs the meaning of `repairOutputIsClean` and of the `template &&` guard; the sequence call is not on a success path | TAKEN | Both added to decision 2; the sequence call (`render-sequence.mjs:1658`) is in the "Not in C3" table under C14. | Plan: decision 2, "Not in C3" |
| F5. The waterfall legend row is not optional | TAKEN | Checked: `render-waterfall.mjs:260` resolves from `wf.meta?.legend`; two services draw a legend without change marks. | Plan: waterfall row of "In C3", rows `legend-default`, `legend-hidden`, `legend-entries` |
| F6a. `two-participants` / `three-participants` cannot be red first | TAKEN | Kept as regression rows and marked exempt from the red-first rule. | Plan: Task 1 table |
| F6b. The class test input is ASCII and never reaches the grapheme branch | TAKEN | The row's source is now "new". | Plan: Task 1 table |
| F7. Traps list misses code-point iteration and the emoji property classes | TAKEN | Checked: `render-waterfall.mjs:455-461`, `:475-481`. `JsRegex` has no `\p{...}`; the three classes become range tables in Task 1b, and the trap is in the list. A waterfall `astral-caption` row and a sequence `han-note` row pin them. | Plan: traps, Task 1b, Task 1 table |
| Q4: `spanHasMixedOffsets` 250-year branch, Han note rebalance, mixed leaf pairs have no row | TAKEN | Rows `far-span`, `han-note`, `showcase-mixed-pairs`. | Plan: Task 1 table |
| F8. A3 and A4 cannot be verified by reading | ACCEPTED-RISK | A3 is now worded as an assumption guarded only by its fixture row until C11; A4 was already limited to the strings in the fixtures. | Plan: Assumptions |

## Fixed after the last review

Nothing beyond the plan edits in the table.
