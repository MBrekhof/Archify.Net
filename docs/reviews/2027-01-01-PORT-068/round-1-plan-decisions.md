# PORT-068, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 8.2 minutes. Tokens: 477,467 input, 6,264,202 cache read, 55,557 output. Cost: not priced by the tool.
BLOCKING 2, SHOULD-FIX 2, ACCEPTED-RISK 1. The code was written while the review ran; every finding was checked against it.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Decision 2 is wrong about the task text; three places that need Kotlin are not in the plan | Taken | The plan text was wrong: upstream's task text for a Kotlin cycle is the import-time one, not Java's. The three places were in the code already. The port keeps its own text for Kotlin, as for C#, because nothing in Kotlin loads at import time; no replayed case has a Kotlin task. | `AiTask.StructuralCycle`, `Alignment.Indicators`, `CLIENT_EDITS`; `A_structural_cycle_reads_like_javas_under_the_languages_own_name` |
| 2 Two anchors in `lib/explain.mjs`, the suffix gate and `DECLARED` | Taken | In the tools already; the plan now names them. | `tools/code-analysis-question-seeds.mjs` |
| 3 The usage of `task` does not name Kotlin | Taken | A real gap; the replay masks that text. | `TaskRun.Usage` |
| 4 The indicators are not in the output of `check` | Taken | The plan now says so. The item for imported boundaries gets a unit test here. | `Imported_boundary_findings_get_their_own_indicator` |
| 5 Control characters from `pathMappings` or `pathBase`; raw paths in notices and native locations | Half taken | One more check at the end of `RepoPath` closes the first. The second stays as upstream: `check` escapes its output, and the raw values are JSON in the task and on the page. | `ExternalImport.RepoPath` |

From the answers: a facts file that says `kotlin` with `declared-calls-v1` was accepted as a declared language and is now refused. Nobody could have one from
upstream 3.3.5, which has no Kotlin. `docs/deviations.md` says which ids are known.
