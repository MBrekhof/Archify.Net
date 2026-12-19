REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

Card PORT-042 in `C:\Projects\Archify.Net`, branch `code-analysis`: `archify code-analysis prepare` and the offline analysis
page, a C# port of upstream archify. The change is staged, not committed:
`git diff --cached -- src tests/Archify.Net.Cli.Tests tools` (the fixtures in `tests/fixtures/code-analysis`, `upstream/` and
`showcase/` are generated and not for review).

Key port files, in `src/Archify.Net.CodeAnalysis/`:
- `Page/Prepare.cs` (bin/prepare.mjs, bin/serve.mjs without the server and pull requests, overlay/page.mjs `analyzeRepository`);
- `Page/Overlay.cs` (overlay/inject.mjs `buildOverlay`, `collectSnippets`; overlay/client-assets.mjs);
- `Alignment.cs`, new `Indicators` (overlay/inject.mjs `indicators`, `cycleValue`) and `reviewTarget`;
- `Page/Atlas.cs` (overlay/atlas.mjs); `Page/AiTask.cs` (lib/task.mjs, lib/task-id.mjs, lib/module-summary.mjs, core/line-ranges.mjs);
- `Page/Verification.cs` (lib/verification-context.mjs, lib/verification-history.mjs); `Page/SourceChanges.cs`
  (overlay/source-changes.mjs); `Page/Shell.cs` (overlay/standalone.mjs, architecture-handoff.mjs, i18n.mjs);
- `TaskCommand.Start`, `Check.ExtractFacts` (now shared), and `src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs`.

Tests: `tests/Archify.Net.Cli.Tests/CodeAnalysisReplayTests.cs`, `CodeAnalysisPrepareTests.cs`; seeds:
`tools/code-analysis-page-seeds.mjs`, `tools/capture-code-analysis-fixtures.mjs`.

Upstream (the oracle): `C:\projects\archify\archify\modules\code-analysis` at tag `v3.3.5`.

## Design context

The card plan `docs/superpowers/plans/2026-12-19-port042-prepare-page.md`; its "Decisions" section overrides the chain plan
`docs/superpowers/plans/2026-12-17-port017-code-analysis.md`. The bar is byte identity with upstream's outputs on the same
input. `CodeAnalysisReplayTests` replays 102 captured cases, 33 of them in the new group `prepare` (56 command runs), and passes:
every written file, the page included, with the embedded assets and the delivered diagram compared by name or hash.

Deliberate deviations are in `docs/deviations.md` ("The analysis page") and marked in the code with `ponytail:`; review whether
one can change output on realistic input, not whether it exists.

## Earlier rounds

Round 1 (plan): `docs/reviews/2026-12-19-PORT-042/round-1-plan-out.md` and `round-1-plan-decisions.md`.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- No extractors: `--facts` is the only input. `--pr`, `--base`/`--head`, `start`, `serve`, `task` and `verify-change` are later cards.
- Integer-like object keys keep document order (V8 puts them first).
- .NET exception text where Node prints its own, for I/O errors and invalid JSON.
- The owner identity without device and inode.
- Pragmatic mode: realistic-input findings only; contrived inputs (files changing while they are read, control characters in
  paths, a 64 MiB diff) are not wanted.

## Scope

Whether the port's `prepare` differs from upstream's on a realistic repository (a byte difference in a file or the receipt, a
different exit code), whether it can lose or overwrite the user's earlier output, whether text from the analysed source can
break out of a script element or be run in the page, and whether a test claims coverage it does not have. Not wanted: style,
naming, praise, features deferred to later cards. An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). For finding
   2 check the argument in the decisions file.
2. `AiTask.cs` against `lib/task.mjs` and `lib/module-summary.mjs`: member order, undefined-against-null, JS truthiness, and the
   branches of `locationsOf`, `withExcerpt`, `keyEvidence`, `titleOf`, `acceptance` and the Markdown renderer that no golden reaches.
3. `Alignment.Indicators` and `Atlas.cs` against upstream: the same question. Check sorting and tie-breaking too.
4. `SourceChanges.cs`: git's exit codes, paths with spaces or non-ASCII names, CRLF sources against LF blobs, a file without a
   final newline, a subdirectory as the analysed root.
5. `Verification.cs`: which captures are kept after several runs, the byte limit, and what happens with a damaged
   `verification-history.json` or `findings.json` from the run before.
6. `Prepare.cs`: is the temporary input always removed, is the earlier `analysis` directory intact after every failure, and does
   anything from a failed run stay behind in `--out`?
7. `Overlay.cs`/`Shell.cs`: can a file name, source text, finding message or repository name reach the HTML unescaped?
8. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (a byte difference on realistic input, lost user output, script injection, or a wrong claim a
test rests on) / SHOULD-FIX / ACCEPTED-RISK; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the
code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
