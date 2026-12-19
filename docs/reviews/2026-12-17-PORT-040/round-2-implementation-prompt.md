REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

Card PORT-040 in `C:\Projects\Archify.Net`, branch `code-analysis`: the C# port of upstream archify's Code Analysis `check`
command (`archify code-analysis check`), commits `092d192..code-analysis` (run `git log --oneline 092d192..code-analysis` and
`git diff 092d192..code-analysis -- src tests/Archify.Net.Cli.Tests tools`; the fixture folders `tests/fixtures/code-analysis`
and `upstream/` are generated and not for review).

Key port files, `src/Archify.Net.CodeAnalysis/`:
- `Check.cs` (bin/check.mjs, plus extractFacts with the `--facts` input), `Output.cs` (lib/output.mjs: lock, reclaim,
  atomic publish), `Config.cs`, `TaskCommand.cs`, `SourceInventory.cs` (extract/shared/files.mjs listFiles and the
  other-language counters);
- `ModuleGraph.cs` (graphs/module.mjs, buildGraph, validateFacts), `Evaluate.cs` and `Rules/*` (evaluate/index.mjs and the
  rules), `Review.cs` (lib/review.mjs), `Overview.cs` and `Alignment.cs` (overlay/overview.mjs, lib/architecture-brief.mjs,
  lib/diagram-mapping.mjs, overlay/inject.mjs), `Semantics.cs`, `Schemas.cs`, `Core.cs`;
- `src/Archify.Net.Core/Shared/SchemaValidator.cs` (uniqueItems, sourceReferencesOnly, named schemas);
- `src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs`, `src/Archify.Net.Cli/Cli.cs`.

Tests: `tests/Archify.Net.Cli.Tests/CodeAnalysis*.cs` and the usage edit in `CliTestHost.cs`.

Upstream (the oracle): `C:\projects\archify\archify\modules\code-analysis` at tag `v3.3.5`, and
`C:\projects\archify\archify\bin\archify.mjs:216-229`, `bin/cli/runtime.mjs:15-61`.

## Design context

The card plan `docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md`; its "Decided without asking" section
overrides the chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` for this card. The correctness bar is
byte identity with upstream's outputs on the same input. `CodeAnalysisReplayTests` replays all 53 captured cases (77 command
steps, 72 written files) and passes; every stage test also passes (163 CodeAnalysis tests).

Deliberate deviations are marked in the code with `ponytail:` comments; review whether one can change output on realistic
input, not whether it exists.

## Earlier rounds

Round 1 (plan): `docs/reviews/2026-12-17-PORT-040/round-1-plan-out.md` and `round-1-plan-decisions.md`.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- Upstream's extractors are not ported; `--facts` is the only input (chain plan). Without it: `extract/adapter-unavailable`.
- `external` sources (PORT-041) refuse with `external/not-ported`; duplicate detection (PORT-045) refuses with
  `duplicates/not-ported`; `prepare`/`serve`/`task`/`verify-change`/`drift`/`verify-drift`/`import-review` print a
  not-available line naming their card (PORT-042/037/038/039/019).
- The Linux branch of the output lock is ported but tested only on Windows.
- Integer-like object keys (V8 puts them first) are kept in document order (round 1 finding 5, accepted).
- `Overview.cs` readingWeight uses .NET `Math.Log2`, 1 ulp off V8 from fanIn 1375 up.
- No golden covers Go/Rust module grouping, the C/C++ rule branches, or the go/cpp/tsSdks parts of analysisContext.
- Pragmatic mode: realistic-input findings only; contrived inputs (control characters in Windows paths, races between two
  processes on the output lock, non-string ids in hand-written baselines) are not wanted.

## Scope

Whether the port differs from upstream `check` on realistic input (a byte difference in the receipt, text output or the
five `--out` files, or a different exit code), whether it can lose or corrupt a user's earlier `--out` documents or
baseline, and whether a test claims coverage it does not have. Not wanted: style, naming, praise, features deferred to later
cards. An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that
   test real and does it exercise that path?
2. `CodeAnalysisReplayTests.cs` normalises both sides (`Expected`/`Actual`): can any replacement hide a real difference
   (for example the `--facts` strip or the `<WORK>` replacement matching inside a document's content)?
3. `Output.cs`: compared with lib/output.mjs, is there a path where a failed run, a reclaim or a rollback leaves the user's
   previous five documents lost or mixed, or reclaims a lock a live run still owns? Check the Windows error-code mapping in
   `MkdirExclusive`/`ErrorCode` and `Rename` against Node's codes on the same failures.
4. `Check.cs` against bin/check.mjs: the order of checks (which error wins when two apply), receipt key order, the gate
   (`--fail-on`, `--new-only`, the adopt command), and `--accept`/`--revoke`/`--update-baseline`.
5. csharp and declared languages (PORT-017 decision 8): `ModuleGraph.cs`, `Rules/ImportCycle.cs`, `Rules/Cycle.cs`,
   `Rules/InternalLeak.cs`, `Check.cs FormatText`. Does any rule or graph branch treat them unlike Java where the decision
   says it should match?
6. `Review.cs SaveBaseline`/`LoadBaseline`: can a failed save leave a truncated or missing baseline?
7. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (a byte difference on realistic input, data loss, or a wrong claim a test rests on) /
SHOULD-FIX / ACCEPTED-RISK; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the code that
proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
