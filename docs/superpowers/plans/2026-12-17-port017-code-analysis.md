# PORT-017: port upstream Code Analysis (`check`, `prepare`) with a C# adapter and a facts input (chain plan)

**Goal:** `archify code-analysis check` and `archify code-analysis prepare` in the port, byte-identical to upstream archify
**v3.3.5** (`9045d283`) wherever upstream has the same input. Two additions that upstream does not have: a **C# language
adapter** (Roslyn) and a **facts input** through which another tool hands in a ready `raw-facts.json`.
Card PORT-017 (CARD-3566) holds Martin's decisions of 2026-12-17, restated below.

**This is not one card.** The in-scope upstream code is about 7,500 lines of Node logic, plus 5,600 lines of page
JavaScript and CSS and `three.min.js` (603 KB) embedded verbatim. This document plans the chain; every chain card writes
its own plan and gets its own review when it starts (pragmatic mode, since 2026-12-16: one Vibe plan round where a plan
makes claims about existing code, one implementation round, realistic-input findings only).

**Tech stack:** .NET 10, xUnit; Roslyn (`Microsoft.CodeAnalysis.CSharp`, new, C4 only); Node 24 for capture, upstream
`C:\projects\archify` at tag `v3.3.5`; git.

**Spec:** `docs/superpowers/specs/2026-10-13-archify-csharp-port-design.md`, "## Testing" (R12: Node is the oracle).

## Decisions (Martin, 2026-12-17)

1. Port the module to C# (not call upstream's Node module).
2. C# adapter: captured `.cs` sources plus one in-process `CSharpCompilation` with framework reference assemblies. No
   restore, no `MSBuildWorkspace` (upstream never runs project build logic). NuGet types stay unresolved evidence.
   mcpRoslyn (`C:\Projects\mcpRoslyn`) is a code donor and a cross-check oracle, not a runtime dependency.
3. Another language's adapter lives with its own project and writes `raw-facts.json`; the port reads it (facts input). Archify.Net
   never references that project's code. Producer's side: a card on the producer's own board.
4. Another analyzer's findings travel as SARIF through upstream's SARIF import.
5. Order: C# first, then the facts of another language.
6. First cut = `check` and `prepare` only. Split out: `start` server PORT-037 (CARD-3601), `task`/`--question` PORT-038
   (CARD-3602), drift review PORT-039 (CARD-3603), Code Analysis PR impact onto PORT-019 (CARD-3568).
7. None of upstream's seven language adapters is ported now; each gets its own card when someone needs it.
8. The port extends `raw-facts.schema.json`: `csharp` and declared languages, call resolutions `csharp-*` and
   `declared-*`. A stated deviation; ARCH-001 writes to the extended schema.
9. The duplicate-code rule (`redundancy/duplicate-block`, external `jscpd`) is left out: `duplicates.enabled: true` is
   refused with a clear diagnostic, and the rule gets its own card (minted in C1).

## Decided without asking (Claude, open to veto)

- **Chain of five cards** (table below), on one branch `code-analysis` cut from `master`, merged at C5.
- **A new project `src/Archify.Net.CodeAnalysis`** (references Core; Cli references it). Roslyn is referenced there only
  (C4), so a Core consumer does not pull it in.
- **`prepare` runs in-process.** Upstream spawns `bin/analyze-run.mjs` as a worker and, with `--ir`, a second process for
  `archify deliver architecture`; the port calls its own analysis code and its own `Deliver` directly. Outputs and
  receipts are unchanged; the receipt's `resume` command still names `start` as text (PORT-037).
- **Facts input semantics** (one option, `--facts <raw-facts.json>`, on `check` and `prepare`):
  - `<repo-root>` stays required (the page reads sources and runs `git diff` there; the external import resolves paths
    against it); `--facts` and `--language` are mutually exclusive.
  - The port overwrites `repository.snapshotId` with its own `factsSnapshotId` after reading, as upstream does after every
    extract (`lib/analysis.mjs:81`), then validates the schema. A writer never has to reproduce `JSON.stringify` byte for
    byte; any 64-hex value passes.
  - `otherLanguages` is computed from disk as upstream does (`extract/index.mjs:73-78`), excluding the facts' own
    language: every adapter's `countSources` is an extension filter over `listFiles`, so C1 ports `listFiles` and the
    seven counters (no extractor). Review round 1, finding 1.
  - Upstream has no such option: a stated deviation, and the parity oracle (next point).
- **The oracle is the facts input.** Upstream ships no goldens for this module (its tests assert parsed structures). A new
  `tools/capture-code-analysis-fixtures.mjs` runs upstream's own `check --out --json` and `prepare --out` on upstream's
  fixtures (`test/fixtures/py-basic`, `java-basic`, `ts-basic`, `py-tasks`, `mixed`) and on seeds, and stores the fixture
  tree, every output file and stdout/exit. The C# test runs `check`/`prepare` on the same tree with `--facts` pointing at
  the Node `raw-facts.json`, and compares every output byte for byte. Node's extractors never run in a C# test.
- **C# and declared languages take Java's structural branches.** Upstream switches on the language in the graph and the rules:
  `graphs/module.mjs:19` (`countEager` off for java/rust/c/cpp) together with the same list in `validateFacts`
  (`lib/analysis.mjs:172`; the two must agree or every run fails `input/facts-incompatible`, round 1 finding 2),
  `evaluate/rules/coupling/import-cycle.mjs:58-69` and
  `cycle.mjs:65` (structural cycle, no partial-initialization claim), `internal-leak.mjs:39`. For `csharp` and
  declared languages the port takes the Java branch in each, with the language's own name in the message text ("C# files form
  a structural dependency cycle"). Java's package grouping (`module.mjs:27`) does not apply; they group by directory
  depth. A stated deviation (only reachable with the new languages).
- **Atlas naming of anonymous JS/TS function expressions** (`overlay/atlas.mjs:38`, upstream's bundled TypeScript
  compiler) is not ported: TS facts arriving through `--facts` leave those functions unnamed. A stated deviation; the
  `ts-basic` golden rows that reach it are exempted by name, the Python and Java rows are not affected.
- **No MCP tool** for `check` or `prepare` (not asked for).
- **The finalize receipt's `codeAnalysisOffer` stays a deviation** (`Finalize.cs:852`, `docs/deviations.md`, PORT-029
  decision 2) until PORT-037: the offer points at `archify start`.

## What the surveys measured (2026-12-17)

- **Call graph from `bin/check.mjs`:** `core/` (7 files, 233 lines), `graphs/module.mjs` 296, `evaluate/` (index 206,
  rules ~1,240 without duplicates/jscpd), `extract/index.mjs` 78 + `extract/shared/files.mjs` 184 and `git.mjs` 27,
  `lib/analysis.mjs` 223, `review.mjs` 420, `snapshot.mjs` 33, `output.mjs` 273, `diagram-mapping.mjs` 84,
  `module-summary.mjs` 52, `architecture-brief.mjs` 81, `task-command.mjs` 50 (command strings only), `overlay/overview.mjs`
  232 and the `alignDiagram`/`findingModules` part of `overlay/inject.mjs`, `schemas/semantics.mjs` 479 and the five JSON
  schemas. With `--ir` also the main validator (`renderers/shared/validator.mjs`), which the port already has.
- **`prepare` adds:** the non-PR part of `bin/serve.mjs` (514), `overlay/page.mjs` 123, `inject.mjs` 439, `atlas.mjs`
  324, `standalone.mjs` 77, `i18n.mjs` 1,018 (en and zh-CN tables), `source-changes.mjs` 141 (`git diff` in a temp
  scratch dir), `architecture-handoff.mjs` 26, `client-assets.mjs` 17, and from `lib/` the page payload's `task.mjs` 608,
  `task-id.mjs`, `verification.mjs` 71, `verification-context.mjs` 55, `verification-history.mjs` 118
  (`retainVerificationBaselines`, `verificationContexts`; reads `analysis.previous/`). `page.mjs` imports drift and PR
  code, but it runs only under `--pr`/`--base`/`--head`, which the port refuses (PORT-019, PORT-039).
- **External import:** `import/` (sarif 180, eslint 41, ruff 38, github-review 43, common 27, fingerprints 38),
  `lib/external.mjs` 355, `lib/evidence.mjs` (`readInside`); SARIF is validated against draft-04
  `import/vendor/sarif-schema-2.1.0.json` with ajv-formats.
- **Schema validation:** the module's five schemas are draft 2020-12 and use `type`, `properties`, `required`,
  `additionalProperties`, `items`, `$ref` to `#/$defs/…` (70), `enum`, `const`, `pattern`, `minimum`/`maximum`,
  `minLength`, `minItems`/`maxItems`, `minProperties`/`maxProperties`, `if`/`then`/`else`, `oneOf`, `anyOf`, `allOf`,
  `not` and `uniqueItems` (15). The port's `Core/Shared/SchemaValidator.cs` handles all of them except `uniqueItems`,
  and is keyed by `DiagramType` (`TypeSchemaIds`, :18, :28; `Validate(DiagramType, …)` :53, `Errors` :75): C1 opens
  it to a named schema and adds `uniqueItems`. Errors reach output only in failure evidence (`errors.slice(0, 20)`).
- **Determinism:** no clock or random value reaches an artifact (random only in temp names and lock labels). Ordering is
  UTF-16 code-unit comparison except three `localeCompare` calls: `lib/analysis.mjs:115` and `overlay/inject.mjs:57`
  with `'en'`, `evaluate/rules/coupling/cycle.mjs:63` with none (`Js.LocaleCompare` covers both). Every id is a sha256
  over `stableJson` (`JSON.stringify(v, null, 2) + "\n"`), so key order and `Js.Stringify` must match exactly;
  `configDigest` hashes the merged config in key order. Columns are UTF-16, as C# strings.
- **Platform text:** `check`'s receipt and human text name the CLI path and the shell (`cmd.exe` / `POSIX sh`) in
  ready-to-run `task` and baseline commands (`lib/task-command.mjs`). The port names `archify`, as it does elsewhere;
  goldens mask the CLI path as `<SKILL>` and the work directory (absolute `root`/`out` in receipts) as `<WORK>`, like
  the other CLI fixtures.

## The chain

| Card | Scope | Oracle |
|---|---|---|
| C1 PORT-040 (CARD-3605) | Project, upstream copy, config load/merge, schema validation opened to named schemas, `stableJson`/`factsSnapshotId`, `--facts`, module graph, every rule except duplicates (refused, card minted), baseline/compare/`--new-only`/accept/revoke, `overview`, `check` with all options, text and `--json`, the five outputs and the output lock, the language-branch rule for `csharp`/declared-language | Node `check` on upstream fixtures and seeds |
| C2 PORT-041 (CARD-3606) | `external` config, SARIF/ESLint/Ruff/GitHub-review import, SARIF draft-04 validation, external evidence in findings | Node `check` with `external` sources (SARIF seeds include a small language's own analyzer report) |
| C3 PORT-042 (CARD-3607) | `prepare` in-process, standalone page and `--ir` page through the port's `Deliver`, overlay, Atlas, 3D, i18n, source changes, task/verification payloads, `analysis.previous/`, client assets verbatim | Node `prepare` HTML and JSON outputs, byte for byte |
| C4 PORT-043 (CARD-3608) | Roslyn C# adapter, extended schema values, include and test-role globs for `.cs` | no Node oracle: hand-checked fixtures plus mcpRoslyn cross-check on a sample repo; the facts must pass the extended schema |
| C5 PORT-044 (CARD-3609) | Docs: `docs/deviations.md` (the module's "Not ported" row at :426 narrowed; new stated deviations), `upstream/UPSTREAM.md:31`, `skill/archify/SKILL.md:133`, `docs/status.md:149`, the `Cli.cs:8` usage comment, README; merge | full suite green |

Dependencies on the board: C1 → C2 → C3 → C5, C1 → C4 → C5. PORT-037/038/039 depend on C3; the producer's card
depends on C2.

## Cross-cutting rules for every chain card

- **Upstream copy:** `upstream/modules/code-analysis/` gets the files the port reads at run time, copied verbatim and
  listed in `upstream/UPSTREAM.md`: `config/defaults.json`, the five `schemas/*.schema.json`,
  `import/vendor/sarif-schema-2.1.0.json` (C2), `overlay/client/*.{js,css}` except drift, `overlay/vendor/three.min.js`
  and `THREE-LICENSE.txt` (C3), `package.json` (name and version reach `findings.analysis.analyzer`). The i18n tables
  live in a `.mjs` file: C3 extracts them to JSON with a capture script, as `tools/capture-gate-scripts.mjs` does for
  the gate scripts. The extended raw-facts schema is the copied file plus a recorded patch, applied by the same tool, so
  a re-pin re-applies it.
- **Notices:** three.js is MIT; C3 adds its licence to the port's notices block (PORT-034 mechanism).
- **Messages and receipts** are Node's text, with upstream file:line citations in comments, as in the rest of the CLI.
- **No `localeCompare` stand-in:** the three call sites use `Js.LocaleCompare`; every other comparison is ordinal.
- **Capture environment** (round 1, findings 3-5): the new capture tool reuses `tools/capture-cli-fixtures.mjs:44-45`'s
  env (`ARCHIFY_UPDATE_CHECK_DISABLED=1`, no other `ARCHIFY_*`), so `prepare --ir` never captures an update notice;
  masks `.analysis-input-<hex>.json`, the `--ir` temp name that reaches the delivery provenance sidecar in `--out`
  (`serve.mjs:132`); and aborts unless `new Intl.Collator().resolvedOptions().locale` starts with `en`, because
  `cycle.mjs:63` sorts with the default locale.
- **Tests run in the foreground**; the capture tool needs Node 24 and `C:\projects\archify` at `v3.3.5`.

## Starting state

`master` at `12be031`. The port renders the Code Analysis toolbar button and its offline dialog
(`TemplateWriter.cs`, `ARCHIFY:DIAGNOSIS_START/END`); nothing behind it exists. `upstream/UPSTREAM.md:31` and
`docs/deviations.md:426` list `modules/code-analysis/**` as not copied.

## Self-review

- Every decision of the card is in a chain card's scope or a split-out card: 1 (whole chain), 2 (C4), 3 (C1 `--facts`,
  ARCH-001), 4 (C2), 5 (C4 before ARCH-001), 6 (C1, C3; PORT-037/038/039/019), 7 (no adapter card), 8 (C1 schema patch,
  C4), 9 (C1 refusal and card).
- Byte-identity claims rest on a Node oracle in C1–C3; C4 has none and says so.
- The facts input is both a user feature (another language) and the test seam; overwriting `snapshotId` keeps the two from
  diverging (a Node-minted `raw-facts.json` already carries the value the port computes; C1 asserts that equality on
  every golden as a check of `Js.Stringify`).
- Open for each card's own plan: the exact capture seeds, the output-lock port (`lib/output.mjs`), the SARIF draft-04
  keyword set.

## Outcome (2026-12-19)

C1 to C5 are built: PORT-040, PORT-041, PORT-042, PORT-043 and PORT-044. `check` and `prepare` run on C# repositories directly and on
other languages through `--facts`. Changed on the way: `internal-leak` is off for `csharp` and declared languages (decision 8 had it on), and the
`declared-*` and `csharp-*` call resolutions moved to PORT-038, their first reader. Open: PORT-037, PORT-038, PORT-039, PORT-045, PORT-046.
