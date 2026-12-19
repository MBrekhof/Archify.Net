REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The plan `docs/superpowers/plans/2026-12-19-port042-prepare-page.md` (card PORT-042) in `C:\Projects\Archify.Net`, branch
`code-analysis`: the C# port of upstream's `archify code-analysis prepare`. Code for it may appear in the working tree while you read;
review the plan, not that code.

Upstream, the oracle: `C:\projects\archify\archify\modules\code-analysis` (v3.3.5): `bin/prepare.mjs`, `bin/serve.mjs:60-330`,
`bin/analyze-run.mjs`, `overlay/{page,inject,atlas,standalone,architecture-handoff,source-changes,client-assets}.mjs`,
`lib/{task,task-id,module-summary,verification-context,verification-history,task-command}.mjs`.
The port so far: `src/Archify.Net.CodeAnalysis/`, the command in `src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs`, the replay
test `tests/Archify.Net.Cli.Tests/CodeAnalysisReplayTests.cs`, the capture tool `tools/capture-code-analysis-fixtures.mjs`.

## Design context

Byte identity with Node's output is the bar; stated deviations are in `docs/deviations.md`. Facts come only from `--facts`. The chain
plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` holds Martin's decisions; they are settled.

## Earlier rounds

None for this card.

## Accepted for now, do not report

- No PR mode, no pinned commits, no drift, no server, no `task` command (other cards).
- `resume.command` names `archify start`, which is not ported yet.
- Edge cases no realistic repository reaches (pragmatic mode).

## Questions

1. Does anything reachable from `prepare` without `--pr`/`--base`/`--head` miss from the file table?
2. Is there a value in the outputs that depends on the clock, randomness, the host or an absolute path, and that the plan does not mask?
3. Which branches of `task.mjs`, `inject.mjs` `indicators`, `atlas.mjs` and `source-changes.mjs` would the listed cases never reach,
   although a realistic Python, Java, C# or LimsBasic repository does? Name the branch and a seed that reaches it.
4. Decision 9: is there any reader of `calls` in `prepare`'s call graph?
5. Decision 6: can leaving out device and inode make a realistic run keep or lose history that upstream would not?
6. `--ir`: what in `DeliverCommand.Run` (exit codes, stdout, lock and sidecar files, paths relative to the working directory) behaves
   differently in process than upstream's child process, so that the outputs or the receipt differ?
7. Every ASSUMPTION the plan depends on: name the check that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING / SHOULD-FIX / ACCEPTED-RISK; file and line; what goes wrong with a concrete input; a fix; VERIFIED (you
read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls. An empty list is the right answer when the plan is sound.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
