REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The card plan `docs/superpowers/plans/2026-12-19-port041-code-analysis-c2.md` in `C:\Projects\Archify.Net` (branch
`code-analysis`), card PORT-041: the import of external diagnostics (SARIF 2.1.0, ESLint, Ruff, GitHub review) into the C#
port of upstream archify's `code-analysis check`. The plan makes claims about two code bases the build depends on:

- upstream (the oracle): `C:\projects\archify\archify\modules\code-analysis` at tag `v3.3.5`: `lib/external.mjs`,
  `import/*.mjs`, `import/vendor/sarif-schema-2.1.0.json`, `lib/evidence.mjs` (`readInside`, `decodeSource`),
  `core/source-decoding.mjs`, `core/typescript-text.mjs`, `lib/analysis.mjs:104-131`, `bin/check.mjs`, and in
  `vendor/deps.cjs` the ajv-draft-04 vocabulary and the ajv-formats definitions;
- the port: `src/Archify.Net.CodeAnalysis/` (`Evaluate.cs`, `Check.cs`, `Review.cs`, `Core.cs`, `Config.cs`),
  `src/Archify.Net.Core/Shared/SchemaValidator.cs`, `src/Archify.Net.Core/Js/*.cs`,
  `src/Archify.Net.Cli/Paths/NativeFs.cs`, `tools/capture-code-analysis-fixtures.mjs`,
  `tests/Archify.Net.Cli.Tests/CodeAnalysisReplayTests.cs` and `CodeAnalysisGoldens.cs`.

## Design context

The chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` holds Martin's decisions and the chain rules; the
C1 plan `docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md` holds the facts input and the check command. Where
they differ, this card plan's "Decided without asking" overrides. The correctness bar is byte identity with upstream's
outputs on the same input (Node is the oracle; goldens are minted by running upstream).

## Earlier rounds

None for this card. The C1 rounds are context, already settled: `docs/reviews/2026-12-17-PORT-040/round-1-plan-out.md`,
`round-1-plan-decisions.md`, `round-2-implementation-out.md`, `round-2-implementation-decisions.md`. Do not re-raise their
findings unless this plan contradicts how they were settled.

## Accepted for now, do not report (unless this plan makes one worse; then say how)

- Upstream's extractors are not ported; `--facts` is the only input (chain plan).
- `prepare`/page/Atlas (PORT-042), the C# adapter (PORT-043), duplicates (PORT-045), `task` (PORT-038),
  `import-review` (PORT-019).
- Integer-like object keys keep document order (V8 puts them first).
- Pragmatic mode: realistic-input findings only; contrived inputs (a 32 MiB report, control characters in paths, files
  changing while they are read) are not wanted.

## Scope

Whether the plan, built as written, reaches byte identity with upstream `check` on the seeds it lists and on realistic
reports, and whether a claim it makes about upstream or port code is wrong. Not wanted: style, naming, praise, features
deferred to later cards. An empty findings list is the right answer when the plan is sound; do not pad.

## Questions

1. (No earlier rounds for this card.) Does the card plan contradict a settled decision of the chain plan or of C1? In
   particular decision 1 (no `limsbasic-*` call resolutions here): does anything `check` reads need them?
2. Is the scope table complete: does the `external` path of `check` reach an upstream function the table leaves out and that
   changes an output? Name the function and the output.
3. Gotchas: is any listed one wrong, or is an undefined-against-null, key-order or ordering hazard in `lib/external.mjs` or
   `import/*.mjs` missing that would change a digest or an id?
4. `SchemaValidator.cs` for the draft-04 SARIF schema: is `id` plus `format` enough under AjvDraft04
   `{ allErrors: true, strict: false }`? Name any keyword or `$ref` form that schema uses that the evaluator handles
   differently from ajv (error order, the first 20 errors' `path` and `message`).
5. `FileUrl` (decision 3): which realistic SARIF `uri`/`uriBaseId` spelling (CodeQL, Roslyn's `/errorlog`, ESLint's and
   Semgrep's SARIF output, on Windows and Linux) would come out different from Node's `new URL`?
6. Are the external branches C1 already ported (`Review.cs`, `Check.cs`, `Overview.cs`, `Alignment.cs`) right against
   `lib/review.mjs`, `bin/check.mjs`, `overlay/overview.mjs`? They have had no golden so far.
7. The seed table: name a seed that cannot produce the state it claims, or a realistic path of `lib/external.mjs` or
   `import/sarif.mjs` that no seed reaches.
8. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (a wrong claim the design rests on, or a byte difference the plan would ship) / SHOULD-FIX /
ACCEPTED-RISK; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it) or
ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
