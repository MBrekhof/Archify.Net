REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

Card PORT-041 in `C:\Projects\Archify.Net`, branch `code-analysis`: the import of external diagnostics (SARIF 2.1.0, ESLint,
Ruff, GitHub review) into the C# port of upstream archify's `code-analysis check`. The change is staged, not committed:
`git diff --cached -- src tests/Archify.Net.Cli.Tests tools` (the fixture folder `tests/fixtures/code-analysis` and
`upstream/` are generated and not for review).

Key port files:
- `src/Archify.Net.CodeAnalysis/External/ExternalImport.cs` (lib/external.mjs), `Sarif.cs` (import/sarif.mjs),
  `LintReports.cs` (import/common.mjs, eslint.mjs, ruff.mjs, github-review.mjs), `LineFingerprints.cs`
  (import/fingerprints.mjs), `SourceText.cs` (lib/evidence.mjs readInside and decodeSource, core/source-decoding.mjs,
  core/typescript-text.mjs), `FileUrl.cs` (Node's `new URL`);
- `src/Archify.Net.CodeAnalysis/Evaluate.cs` `AddExternal` (lib/analysis.mjs:109-126), `Check.cs` (passes the root);
- `src/Archify.Net.Core/Shared/SchemaValidator.cs` (`id`, `format`) and `SchemaFormats.cs` (ajv-formats fullFormats, the two
  URI patterns copied by script).

Tests: `tests/Archify.Net.Cli.Tests/CodeAnalysisExternalTests.cs`, `CodeAnalysisReplayTests.cs`, `CodeAnalysisGoldens.cs`,
`CodeAnalysisFoundationTests.cs`; seeds: `tools/code-analysis-external-seeds.mjs`, `tools/capture-code-analysis-fixtures.mjs`.

Upstream (the oracle): `C:\projects\archify\archify\modules\code-analysis` at tag `v3.3.5`.

## Design context

The card plan `docs/superpowers/plans/2026-12-19-port041-code-analysis-c2.md`; its "Decided without asking" section
overrides the chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` and the C1 plan
`docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md` for this card. The correctness bar is byte identity with
upstream's outputs on the same input. `CodeAnalysisReplayTests` replays 69 captured cases, 16 of them in the new group
`external` (118 command runs), and passes; `units.json` compares URLs, line hashes, source decoding and SARIF formats with
upstream's own functions, and passes.

Deliberate deviations are marked in the code with `ponytail:` comments; review whether one can change output on realistic
input, not whether it exists.

## Earlier rounds

Round 1 (plan): `docs/reviews/2026-12-19-PORT-041/round-1-plan-out.md` and `round-1-plan-decisions.md`.

## Accepted for now, do not report (unless this change makes one worse; then say how)

- Upstream's extractors are not ported; `--facts` is the only input (chain plan). The `limsbasic-*` call resolutions come with
  PORT-042 (plan, decided 1). `import-review` is PORT-019.
- Integer-like object keys keep document order (V8 puts them first).
- .NET exception text where Node prints its own for I/O errors other than a missing file, and for invalid JSON.
- Junction and 8.3-name parity of `SourceText.RealPath` (round 1 finding 6, PORT-046).
- Pragmatic mode: realistic-input findings only; contrived inputs (a 32 MiB report, control characters in paths, files
  changing while they are read) are not wanted.

## Scope

Whether the port differs from upstream `check` on a realistic report (a byte difference in the receipt, text output or the
`--out` files, or a different exit code), whether a report or manifest can make the port read a file outside the analysed
root as source evidence, and whether a test claims coverage it does not have. Not wanted: style, naming, praise, features
deferred to later cards. An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that
   test real and does it exercise that path?
2. `ExternalImport.cs` against `lib/external.mjs`: the order in which notices are added, `incomplete`, `binding`, the members
   and order of every digested array (`recordKey`, `identity`, `reviewDigest`, `importSettingsDigest`), and
   undefined-against-null. Name any branch that differs and that no golden reaches.
3. `Sarif.cs` against `import/sarif.mjs`: JS truthiness (`||`, `?.`, `??`) against the port's presence and empty-string
   handling, on reports that pass the schema.
4. `LintReports.cs`: the same question for real ESLint, Ruff and GitHub API output.
5. `SourceText.ReadInside` and `ExternalImport.RepoPath`: can a report path, a file URI, a `pathMappings` entry or a symbolic
   link lead to content outside the root being captured in `findings.json`? Is the port anywhere laxer than upstream?
6. `SchemaValidator.cs`/`SchemaFormats.cs`: does the change alter any validation that existed before (diagram schemas,
   Code Analysis schemas)?
7. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (a byte difference on realistic input, a read outside the root, or a wrong claim a test rests
on) / SHOULD-FIX / ACCEPTED-RISK; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the code that
proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
