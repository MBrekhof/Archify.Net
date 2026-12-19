REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes and run no builds. Never open `appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` in the repo `C:\Projects\Archify.Net` (branch `code-analysis`, cut from `master` `12be031`; the plan file is not committed yet, read it from the working tree). It plans porting upstream archify v3.3.5's Code Analysis module (`archify code-analysis check` and `prepare`) to C#, plus a C# language adapter and a facts input. Upstream is checked out read-only at `C:\projects\archify` (tag `v3.3.5`); the module is `C:\projects\archify\archify\modules\code-analysis`.

Key files to check the plan's claims against:
- Port: `src/Archify.Net.Core/Shared/SchemaValidator.cs`, `src/Archify.Net.Core/Js/Js.cs` (`Stringify`, `LocaleCompare`), `src/Archify.Net.Cli/Cli.cs`, `src/Archify.Net.Cli/Finalize/Finalize.cs` (~852), `src/Archify.Net.Core/Shared/TemplateWriter.cs`, `docs/deviations.md`, `upstream/UPSTREAM.md`, `tools/capture-cli-fixtures.mjs`, `tools/capture-gate-scripts.mjs`.
- Upstream module: `bin/check.mjs`, `bin/prepare.mjs`, `bin/serve.mjs`, `lib/analysis.mjs`, `lib/snapshot.mjs`, `lib/output.mjs`, `graphs/module.mjs`, `evaluate/index.mjs`, `evaluate/rules/**`, `overlay/page.mjs`, `overlay/inject.mjs`, `overlay/atlas.mjs`, `schemas/*.json`, `schemas/semantics.mjs`, `import/*.mjs`, `config/defaults.json`.

## Design

The plan is the design. Its "Decisions (Martin, 2026-12-17)" section is fixed and not under review; "Decided without asking" and everything after it is.

## Earlier rounds

None; this is round 1.

## Assumption register

None for this repo.

## Accepted for now, do not report (unless this plan makes one worse; then say how)

- The finalize receipt's `codeAnalysisOffer` is not emitted (PORT-029 decision 2; until PORT-037, CARD-3601).
- `start`, `task`/`--question`, drift review and PR impact are out of this chain (PORT-037, PORT-038, PORT-039, PORT-019).
- Upstream's seven language adapters are not ported (decision 7).
- The duplicate-code rule is left out (decision 9).

## Scope

Whether the chain, as planned, can deliver byte-identical `check` and `prepare` outputs for inputs upstream also handles, and whether its claims about existing port and upstream code are true. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list is the right answer when the plan is sound; do not pad.

## Questions

1. (No earlier rounds; answer "n/a".)
2. Is the oracle sound? The plan feeds Node-minted `raw-facts.json` to the C# side through a port-only `--facts` option and compares every output. Does anything downstream of extraction in `check` or `prepare` read state that `raw-facts.json` does not carry (adapter-only objects, `otherLanguages`, the adapter id, `config` mutated by an adapter, files read from disk by path, git state), so that a C# run with `--facts` cannot match Node's outputs even with a correct port? Name the file and line.
3. The plan overwrites `repository.snapshotId` on facts input and claims a Node-minted `raw-facts.json` already carries the value the port computes. Check `lib/snapshot.mjs` and `lib/analysis.mjs:73-87`: is the stored `snapshotId` computed over exactly the object that is written to `raw-facts.json`, or is anything added or changed after hashing?
4. `SchemaValidator.cs`: does it handle every keyword the five module schemas use (the plan says all except `uniqueItems`)? Check `$ref` to `#/$defs/…` within a document that is not a diagram schema, `if`/`then`/`else`, `minProperties`, and any keyword the plan missed. Are ajv error paths/messages reachable in any `check` output for a valid run?
5. The plan routes `csharp` and declared languages through Java's branches in `graphs/module.mjs`, `import-cycle.mjs`, `cycle.mjs` and `internal-leak.mjs`. Is that list of language switches complete for the files in scope (graph, rules, overview, review, check text, inject, atlas)? Name any switch it misses.
6. `prepare` in-process: does upstream's `serve.mjs` / `analyze-run.mjs` path produce anything observable in the outputs or receipt (environment hardening, cwd, worker stdout parsing, error wrapping) that an in-process port would change?
7. `prepare --ir`: upstream spawns `archify deliver architecture` on a temp copy of the IR. Is the port's `Deliver` command (`src/Archify.Net.Cli/Commands/Deliver.cs` and what it calls) a byte-identical stand-in for that call, including the temp file name if it reaches the page or receipt?
8. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

## Finding format

For each finding: a severity (BLOCKING: a wrong claim the design rests on, or an output that cannot match; SHOULD-FIX; ACCEPTED-RISK), the file and line, the concrete input that goes wrong, a fix, and VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line of your answer, exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
