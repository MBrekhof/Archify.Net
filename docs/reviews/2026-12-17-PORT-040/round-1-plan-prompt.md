REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The card plan `docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md` in `C:\Projects\Archify.Net` (branch
`code-analysis`), card PORT-040: the first card of a chain that ports upstream archify's Code Analysis `check` command to C#.
The plan makes claims about two code bases the build depends on:

- upstream (the oracle): `C:\projects\archify\archify\modules\code-analysis` at tag `v3.3.5` (`bin/check.mjs`,
  `lib/analysis.mjs`, `lib/output.mjs`, `lib/review.mjs`, `lib/snapshot.mjs`, `lib/task-command.mjs`, `lib/diagram-mapping.mjs`,
  `lib/architecture-brief.mjs`, `graphs/module.mjs`, `evaluate/index.mjs`, `evaluate/rules/**`, `overlay/overview.mjs`,
  `overlay/inject.mjs:1-215`, `schemas/*`, `extract/index.mjs`, `extract/shared/files.mjs`, `core/*`), plus
  `C:\projects\archify\archify\bin\archify.mjs:216-229` and `renderers/shared/validator.mjs:38-50`;
- the port: `src/Archify.Net.Core/Shared/SchemaValidator.cs`, `src/Archify.Net.Core/Js/Js.cs`,
  `src/Archify.Net.Core/Shared/DiagramLoader.cs`, `src/Archify.Net.Cli/Cli.cs`, `tools/capture-cli-fixtures.mjs`,
  `tests/Archify.Net.Cli.Tests/CliTestHost.cs`.

## Design context

The chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` holds Martin's decisions and the chain rules; the
card plan applies them. Where the two differ, the card plan's "Decided without asking" overrides the chain plan's text for this
card. The correctness bar is byte identity with upstream's outputs on the same input (Node is the oracle; goldens are minted
by running upstream).

## Earlier rounds

None for this card. The chain plan's own review is context, already settled: `docs/reviews/2026-12-17-PORT-017/round-1-plan-out.md`
and `round-1-plan-decisions.md`. Do not re-raise its findings unless this card plan contradicts how they were settled.

## Accepted for now, do not report (unless this plan makes one worse; then say how)

- Upstream's extractors are not ported; the facts input (`--facts`) is the oracle seam and the only input in C1 (chain plan).
- `external` sources and SARIF (PORT-041), `prepare`/page/Atlas (PORT-042), the C# adapter (PORT-043), docs (PORT-044),
  duplicates (its own card, minted by this card), `start`/`task`/drift (PORT-037/038/039).
- The Linux branch of the output lock is ported but tested only on Windows (umbrella card line).
- Pragmatic mode: realistic-input findings only; contrived inputs (control characters in Windows paths, races on the
  output lock between two processes) are not wanted.

## Scope

Whether the plan, built as written, reaches byte identity with upstream `check` on the seeds it lists, and whether a claim it
makes about upstream or port code is wrong. Not wanted: style, naming, praise, features deferred to later cards. An empty
findings list is the right answer when the plan is sound; do not pad.

## Questions

1. (No earlier rounds for this card.) Does the card plan contradict any settled decision of the chain plan's round 1?
2. The facts seam: the capture writes facts with upstream's `extractFacts` and the C# run reads them through `--facts`. Is
   there any output of `check` (receipt, text, the five `--out` files) that depends on extraction state the facts file does
   not carry (for example `otherLanguages`, `repository` fields, `config` mutations made inside an adapter's `extract`),
   so the port would differ from Node on a seed even with correct code?
3. Is the "Scope" table complete: does `check` (any option) reach an upstream function the table leaves out and that
   changes an output? Name the function and the output.
4. "Port gotchas": is any listed gotcha wrong, or is a determinism hazard missing (ordering, number formatting, hashing
   input, key order of `JsonObject` after `mergeConfig`, `Object.entries` on integer-like keys, `Set` iteration order)?
5. `SchemaValidator.cs`: is opening it to named schemas plus `uniqueItems` and `sourceReferencesOnly` enough for the five
   code-analysis schemas under Ajv2020 `{ allErrors: true, strict: true, strictRequired: false }`? Name any keyword or
   `$ref` form the five schemas use that the evaluator does not handle, and whether ajv's error messages/params for them
   match.
6. Decided-without-asking items 1-8: is any of them a product choice that should be Martin's, or wrong on the facts?
7. The seed table: name a seed that cannot produce the claimed state (e.g. a rule that the chosen tree cannot fire, an
   `accepted-changed` state that needs a source edit the facts seam does not cover), and the fix.
8. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (a wrong claim the design rests on, or a byte difference the plan would ship) / SHOULD-FIX /
ACCEPTED-RISK; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it) or
ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
