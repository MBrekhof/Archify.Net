# PORT-040 round 2 (implementation): decisions

- Reviewer: Mistral Vibe 3.1.4 (mistral-large-4-0), session `4e09158c-7255-f17c-0dda-16e6e8d8e827`.
- Wall time 14 minutes, 38 steps; input 5,856,487 tokens (5,548,544 cached), output 83,138; not priced by the tool.
- Reviewed `092d192..55097d8`.
- Counts: BLOCKING 1, SHOULD-FIX 1, ACCEPTED-RISK 3. Round 1: findings 1-4 FIXED, 5 still ACCEPTED-RISK (Q1).

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `Resolve` trims a trailing separator that `path.resolve` keeps | REJECTED | Node 24 run: `path.resolve('./')` → `C:\Projects\Archify.Net`, `path.resolve('repo/')` → `…\repo`, `path.resolve('C:\\x\\y\\')` → `C:\x\y`, `path.resolve('C:\\')` → `C:\`. Node drops the trailing separator except at a root, as `Path.TrimEndingDirectorySeparator` does. Pinned. | `CodeAnalysisPortTests.Trailing_separator_is_dropped_like_path_resolve` |
| 2a The `reason` mask also rewrote every non-parser `reason` (baseline entries, `--reason`, rule evidence) | TAKEN | Verified about 150 `"reason"` values in the goldens (`unsupported-callee`, `first pass`, the default baseline text …) were masked. The mask now applies only to steps whose expected output carries `cli/input-not-json` or `cli/config-invalid`, and never to written files. Suite still passes with them compared. | `CodeAnalysisReplayTests.cs` |
| 2b The `--facts` strip matched at any position | TAKEN | The strip now requires `repo --facts <path>`: the adopt command's form (root, then facts). | `CodeAnalysisReplayTests.cs` |
| 2c File deletions were not compared | TAKEN | Each step now asserts every file present before still exists after. | `CodeAnalysisReplayTests.cs` |
| 3 Windows error 5 labelled EPERM, libuv says EACCES | ACCEPTED-RISK | Both codes sit in the same accept list at the only call site that branches on them (`Output.cs` `Claim`). | — |
| 4 `Js.LocaleCompare` pins root collation; upstream uses the process locale | ACCEPTED-RISK | Only the C/C++ cycle ordering calls it; the capture aborts under a non-en locale. Line on PORT-046. | PORT-046 |
| 5 `ToLowerInvariant` vs JS final-sigma `toLowerCase` in module slugs | ACCEPTED-RISK | Contrived (a directory name ending in Σ). The reviewer had the direction reversed: JS gives ς at word end, .NET gives σ. Line on PORT-046. | PORT-046 |

Also from the answers: Q1 #3 notes no golden runs the adopt command together with `--language`. The code passes the option
(`Check.cs` → `TaskCommand.Baseline`); that is a coverage line on PORT-046, not a finding.

## Fixed after the last review

The test changes above (2a-2c) and the trailing-separator test are unreviewed code; they change only tests, nothing Martin
can see or do.
