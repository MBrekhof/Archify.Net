# PORT-042 round 1 (plan, Mistral Vibe): decisions

0 blocking, 6 should-fix, 2 accepted risk.

| # | Finding | Decision |
|---|---|---|
| 1 | `analysisStartCommand` has no home | **Taken.** `TaskCommand.Start`, next to `Task` and `Baseline`. |
| 2 | `assertFactsMatch` has no home | **No change.** `Check.ExtractFacts` recomputes `snapshotId` from the facts it just read, and the findings of a page are computed from that same object in the same run, so the two cannot differ. The check belongs to `task` (PORT-038), which reads saved files. |
| 3 | Relative CLI path in the refused-diagram line | **Taken.** The replay reads `node ..\skill\bin\archify.mjs` as `archify`. |
| 4 | In-process `deliver` underspecified | **Taken.** Own writers; on failure the captured receipt text is parsed as upstream parses the child's stdout; any exception ends in `analysis/prepare-failed`, exit 2. |
| 5 | Branches of the task texts and indicators without a case | **Mostly covered by the seeds written after the plan** (`java-cycle`, a function over 60 lines, more than 12 locations, two external sources, GitHub review, accepted cycle, boundaries, a component without modules). Added: `ir-ignored` (suppressed cycle and hub checks). |
| 6 | Atlas and source-change branches without a case | **Taken:** two modules called `ui`, a filled blank line, a cp1252 blob (`git-latin1`). `py-rules` already runs with the concentration config. Not added: facts without `functions`, which no extractor writes. Symlinks and non-UTF-8 Java stay `unavailable`, as upstream. |
| 7 | Owner identity without device and inode | **Accepted,** recorded in `docs/deviations.md`. |
| 8 | Text of a failed `git rev-parse --show-toplevel` | **Accepted,** same family as `check`'s spawn errors. |
