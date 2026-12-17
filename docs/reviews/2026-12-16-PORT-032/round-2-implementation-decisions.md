# PORT-032 round 2 (implementation): decisions

- Reviewer: Mistral Vibe 3.1.4 (devstral, the wrapper's default), session `01cf3dbd-57f1-94c1-1630-807154bb4e54`.
- Wall time 16.3 minutes, 84 steps.
- Tokens: 12,046,257 input (11,790,848 cached), 72,294 output. Cost: not priced by the tool.
- Reviewed: `868562c..a34cf1c`, code-only diff (840 KB, not committed; rebuild with
  `git diff 868562c a34cf1c -- src tools 'tests/*.cs'`).
- Counts: 0/0/0. Round 1: F1 FIXED (`ParityTests.cs:449`, through `AssertReceipt`), F2 OBSOLETE (wave 1 merged; the
  shared clone is complete), F3 FIXED (`capture-c14.mjs` double run; capture-time, not in the suite).

No findings, so there is no table. The reviewer's notes, checked by Claude:

| Note | Decision | Reasoning | Where |
|---|---|---|---|
| `V8SmallSort` starts binary insertion at `runLength`; V8 starts at index 1 | REJECTED | V8's `ArrayTimSortImpl` calls `BinaryInsertionSort(low, low + currentRunLength, low + forcedRunLength)` (array-sort.tq, from Claude's reading of the source; no V8 checkout here): insertion starts at the end of the counted run, as the port does. Index 1 is only the start when the run is empty (`start == low`). The reviewer also found no realistic input where the two would differ. | `Js/Js.cs`, `920d8c8`→`ffcd433` |
| A1 (determinism) has a capture-time guard only, no in-suite test | ACCEPTED-RISK | The suite replays fixed receipts; a nondeterministic port would fail them run to run. Same position as round 1 F3. | `tools/v335-seeds/capture-c14.mjs` |
| `FixesOmitted` is never set true in `src` | REJECTED (no change) | Reviewer checked every `??=` site upstream: each raw diagnostic reaching one carries the key. The flag stays as the model for `??=`; no realistic input needs it. | `Shared/Diagnostics.cs` |

Fixed after the last review: none.
