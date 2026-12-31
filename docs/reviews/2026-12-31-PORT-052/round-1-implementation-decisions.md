# PORT-052, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), session `27c20d96-dd5b-45c8-8a03-97832e24b1ad`, 9.9 minutes, one run. Tokens: 300,449 input, 5,437,862
cache read, 79,470 output. Cost: not priced by the tool. BLOCKING 0, SHOULD-FIX 5, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 A git that ends in the same instant as the timeout is reported as `ETIMEDOUT` | NOT TAKEN | It needs a run of exactly 60 (or 2) seconds, and the answer is then still true: the time was up. | - |
| 2 A process that outlives the kill holds the pipes, and the runner hangs | TAKEN | Reproduced: an orphaned `sleep 30` held a run with a 1 s timeout for 30 s. The three pipe readers now get the timeout plus 2 s; after that the run returns `ETIMEDOUT`, as Node does. | `GitRunner.cs`, `A_stalled_git_is_killed_and_reported_as_a_timeout` |
| 3 `OnPath`: an execute bit that is not ours, quotes inside a PATH entry | NOT TAKEN | A git that only root may run, ahead of the usable one, gives a clear `spawnSync git EACCES`. Quotes in the middle of an entry, or in a Unix directory name, are contrived. | - |
| 4 The `boundary` rows are captured but not compared | TAKEN | Two rows, one of them without an `id`. | `SharedRoutingTests.Layout_reports_match_node` |
| 5 The PATH test needs the temp directory on the drive of the checkout | TAKEN | The planted file is now below the current directory. | `Git_is_only_taken_from_an_absolute_PATH_entry` |

Not a finding, but in the answers: `opacity="-1e309"`, a U+FEFF around a `viewBox` and a `NaN` rectangle differ from Node. Contrived, left.
