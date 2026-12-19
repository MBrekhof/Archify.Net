REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The staged change in `C:\Projects\Archify.Net` (branch `port-038`; `git diff --cached -- src tools/*.mjs tests/*/*.cs skill docs/deviations.md
README.md`): PORT-038, `archify code-analysis task` (findings, `--verify`, `--question`) and `verify-change`, and the calls the C# extractor
now writes. Skip `tests/fixtures`: the replays there are minted by upstream's own code and pass.

Plan: `docs/superpowers/plans/2026-12-19-port038-task-question.md`. Round 1 and how it was settled: `round-1-plan-out.md` and
`round-1-plan-decisions.md` in `docs/reviews/2026-12-19-PORT-038/`. Upstream (v3.3.5): `C:\projects\archify\archify\modules\code-analysis\`,
`bin/{task,verify-change}.mjs`, `lib/{task,evidence,explain,question-calls,question-incoming,snapshot,verification,verification-history}.mjs`.

## Scope

Wrong output, a crash or a refusal in ordinary use: an agent that runs `check` or `prepare` on a C# repository, takes a task, edits the
code, verifies, and asks questions. Regressions in `check` and `prepare`. Not wanted: style, naming, praise, contrived or hostile input,
features of later cards, and limits that the decisions and `docs/deviations.md` already name.

## Questions

1. Round 1's findings: is each settled as `round-1-plan-decisions.md` says?
2. `TaskRun.cs`, `Page/AiTask.cs`, `Page/Evidence.cs`, `Page/Verification.cs` against upstream: which ordinary input gives another result,
   exit code or file than upstream, and is not covered by a case in `tools/code-analysis-question-seeds.mjs`?
3. `Extract/CSharpCalls.cs`: which ordinary C# call gets a wrong target or a wrong caller, or is lost without being named as a limit?
   Can `ToDictionary` throw on an ordinary repository?
4. `Question.cs`: can the brief tell an agent something false about callers, calls or freshness? Is "not known" ever shown as zero?
5. `--out` and the files it writes: can a source file, the facts or an earlier analysis be overwritten by mistake?
6. Is `skill/archify/references/function-analysis.md` and the Code Analysis section of `skill/archify/SKILL.md` correct for the port: does
   every command work as written, and is every field name right?
7. Do the new tests claim something they do not check?

## Finding format

Each finding: severity BLOCKING (wrong main result, crash or refusal in ordinary use) / SHOULD-FIX / ACCEPTED-RISK; file and line; the
concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
