# PORT-040 (C1): Code Analysis engine and `archify code-analysis check`

Card PORT-040 (CARD-3605), chain card C1 of PORT-017. Chain plan:
`docs/superpowers/plans/2026-12-17-port017-code-analysis.md` (Martin's nine decisions, the chain's "decided without asking"
list and its cross-cutting rules hold here and are not repeated). Branch `code-analysis`. Upstream: archify `v3.3.5`
(`9045d283`), module root `C:\projects\archify\archify\modules\code-analysis` (cited below as `CA/`).

**Goal:** `archify code-analysis check <repo-root> --facts <raw-facts.json> …` gives the same exit code, stdout, stderr and
`--out` files as upstream's `node bin/archify.mjs code-analysis check <repo-root> …` on the same tree, where the facts file
is what upstream's extractor produced for that tree. Every `check` option is ported. Without `--facts` the port has no
extractor yet (C4 adds C#): it refuses with a clear diagnostic.

## Scope

In: `CA/bin/check.mjs` and what it calls, minus extraction and duplicates:

| Upstream | Lines | Port |
|---|---|---|
| `core/diagnostics.mjs`, `core/glob.mjs`, `core/source-range.mjs` | 104 | `fail`/`receipt`, `globToRegExp`/`matcher`, `rangeText`/`validSourceRange` (semantics) |
| `renderers/shared/repository-location.mjs` `parseRepositoryRemote` | — | Core's `RepositoryLocation` (internal: add it to `InternalsVisibleTo`), for `repositoryScopeChanged` |
| `lib/snapshot.mjs` | 32 | `stableJson`, `documentDigest`, `factsSnapshotId` (not `assertFactsMatch`: task/prepare only) |
| `lib/analysis.mjs` | 223 | `loadConfig`, `mergeConfig`, `reviewSummary`, `readJsonInput`, `buildGraph`, `evaluateGraph` (no `external`: C2), `validateFacts`, `loadBaseline`, `saveBaseline`, `loadPrevious`; `extractFacts` replaced by the facts input |
| `extract/index.mjs` `otherLanguageFiles`, `extract/shared/files.mjs` `listFiles`/`collectFiles`/`validatePath`/`toPosix`, the seven `countSources` | ~120 | the facts input's `otherLanguages` (chain plan, round 1 finding 1) |
| `schemas/validate.mjs`, `schemas/semantics.mjs`, five `schemas/*.schema.json` | 504 | named-schema validation in Core's `SchemaValidator`, semantics in the new project |
| `graphs/module.mjs` | 296 | module graph |
| `evaluate/index.mjs`, `evaluate/rules/**` except `redundancy/*` | ~1,170 | rule engine, ids, evidence digests, `analysisContext` |
| `evaluate/rules/redundancy/jscpd.mjs` `duplicateOptions` validation only | ~25 | `duplicates.enabled: true` refused (decision 9a) |
| `lib/review.mjs` | 420 | baseline, comparison, accept/revoke (external branches ported as code, exercised in C2) |
| `overlay/overview.mjs`, `lib/architecture-brief.mjs`, `layerCounts` (boundary rule) | ~320 | overview |
| `lib/diagram-mapping.mjs`, `overlay/inject.mjs` `alignDiagram` (:45-122), `findingModules`, `findingFiles`, `boundaryFiles`, `touches`, `indexFiles`, `aggregate` | ~250 | `--ir`/`--map` alignment |
| `lib/task-command.mjs` `taskCommand`, `baselineCommand`, `nodeCommand` quoting | ~45 | receipt commands (see "Command strings") |
| `lib/output.mjs` | 273 | output lock and atomic publish |
| `renderers/shared/validator.mjs:38-50` `sourceReferencesOnly` | ~10 | Core's validator gains the option |
| `bin/archify.mjs:216-229` `code-analysis` dispatch, `bin/cli/runtime.mjs:17-29` usage line | — | Cli sub-dispatch |

Out (each to its chain card): `external` sources and SARIF (C2; `config.external` set → refused, see Facts input); `prepare`,
page, `indicators`, `reviewTargetDigest` in `listed`, Atlas (C3; none of them reaches a `check` output); extractors (C4 C#,
declared languages through `--facts`); duplicates (new card, below); `task`, `serve`, `start`, drift (split cards).

## Decided without asking (Claude, open to veto)

1. **Facts input** as the chain plan states. Additions:
   - Without `--facts` (and without C4) the port refuses: `extract/adapter-unavailable`, "Archify.Net has no source extractor
     for this repository yet; pass --facts <raw-facts.json> written by a language tool.", exit 2. C4 replaces the refusal
     with the C# adapter for `--language csharp`.
   - The root checks of `extractFacts` (`lib/analysis.mjs:74-77`, `cli/root-missing`/`cli/root-invalid`) stay, at the
     point where upstream extracts: after `--revoke`, `--ir`/`--map` and `--compare` (round 1, finding 2).
   - `--language` with `--facts` must equal `facts.repository.language`, else `cli/usage` ("--language must match the
     language of the --facts file (got X, facts are Y)."); when given it reaches the adopt command as upstream (round 1,
     finding 3). This replaces the chain plan's "mutually exclusive".
   - The adopt command (`gate.adopt`) carries `--facts <path>` after `<repo-root>`, so the printed command runs in the
     port; goldens are compared after removing that one argument.
   - Missing or non-JSON facts file: upstream's `readJsonInput` codes with `what` = `check --facts`.
   - Schema or semantic errors in the facts file: `input/facts-invalid`, "The --facts file violates raw-facts.schema.json.",
     evidence `{ errors: errors.slice(0, 20) }`, fix "regenerate the raw facts with the tool that wrote them". Upstream's
     `extract/schema-invalid` calls it an analyzer bug, which a hand-in is not.
   - `config.external` set → `external/not-ported`, "External diagnostic imports arrive with PORT-041." (removed by C2).
2. **Language branches for `csharp` and declared languages:** the Java branch everywhere the chain plan lists, with the message
   naming the language (`C#`, or the language's own id) and Java's tail sentence; `formatText`'s language label map gains `csharp: 'C#'`,
   an entry for the declared language. `internal-leak` stays enabled for them (its exclusion list is Java/C/C++ only; C# `internal`
   and a declared language have no package-private convention the rule would misread). The raw-facts schema patch adds the two
   language values only; call-resolution values are added by the card that first produces them (C4 for `csharp-*`;
   `declared-*` with C2, named on ARCH-001), each through the same patch.
3. **Duplicates:** `duplicateOptions`' validation is ported as is (so `{"enabled": false}` and bad shapes behave as
   upstream); `enabled: true` after validation → `duplicates/not-ported`, "Duplicate detection (jscpd) is not available in
   Archify.Net; set duplicates.enabled to false." The rule's card is PORT-045 (CARD-3617), minted 2026-12-17 (decision 9).
4. **Command strings** (`gate.adopt`, `investigation.leads[].task`, `structuralSignals[].task`, `drillDown`): upstream's
   `nodeCommand([CLI, …])` becomes `archify …` with the same per-argument quoting (`cmdQuote` on Windows, `posixQuote`
   elsewhere). Upstream's base64 `node -e` launcher for arguments with `% ! " CR LF` on Windows has no `archify`
   equivalent: such arguments are quoted like the rest (cmd may expand `%var%` in them). Goldens are compared after
   replacing `node <SKILL>\bin\archify.mjs` (raw and JSON-escaped) with `archify`. `investigation.shell` follows the host
   (`cmd.exe` on Windows). A stated deviation for C5.
5. **Sub-dispatch:** `archify code-analysis check …` runs the port; `prepare` until C3 and `serve`, `task`,
   `verify-change`, `drift`, `verify-drift`, `import-review` → stderr "archify code-analysis <name> is not available in
   Archify.Net (<card>).", exit 1; an unknown name prints upstream's text (`bin/archify.mjs:222`), exit 1.
   `CommandUsage` (`Cli.cs:10`) gains the upstream `code-analysis check …` line with `[--facts raw-facts.json]` after
   `<repo-root>`; check's own `USAGE` gains the same option. Help goldens are compared after inserting that text.
6. **Output lock** (`lib/output.mjs`) is ported whole, including the Linux `processIdentity` branch (`/proc` boot id,
   namespaces, start time), so a port run and a Node run on the same `--out` see each other's locks. Only the non-Linux
   path is tested here; the Linux branch is a line on the umbrella card. `process.emitWarning` on cleanup failure →
   one stderr line `Warning: Could not remove …` (Node's format without the `(node:pid)` prefix; a stated deviation).
7. **Unclassified errors:** a non-diagnostic exception inside `check` maps to `internal/unclassified` with the .NET
   message, as upstream does with the JS message (text differs; not reachable on realistic input).
8. **Placement:** `src/Archify.Net.CodeAnalysis` holds everything above except argv parsing and printing, which live in
   `src/Archify.Net.Cli/Commands/CodeAnalysisCheck.cs`. `Js`, `Js.Round`, `Js.LocaleCompare`, `Js.Stringify` and
   `DiagramLoader.ParseNode` are public already; Core gets `InternalsVisibleTo("Archify.Net.CodeAnalysis")` for
   `SchemaValidator.Errors`/`SchemaError` and `RepositoryLocation` only. Core never references the new project.

## Port gotchas the implementation must keep

- Every id and digest is a sha256 over `Js.Stringify` output: `stableJson` = indent 2 + `"\n"`; `configDigest`,
  `reviewTargetDigest`-free C1 paths, `idFor`, evidence parts and the sort key in `evaluate` (`JSON.stringify(subject)`)
  use the compact form. `mergeConfig` must keep JS key order: an existing key keeps its position, a new key appends
  (`JsonObject` indexer set keeps position; verify with a test).
- `Object.entries(e.kinds).sort()` (`module.mjs:129`) sorts the `"key,value"` strings, not the keys.
- `round()` is `Math.round(x * 1000) / 1000` (JS rounding, half toward +∞): `Js.Round` (`Js.cs:47`).
- The three `localeCompare` sites use `Js.LocaleCompare`; everything else ordinal UTF-16 (`string.CompareOrdinal`).
- `lineCount`, `split(/\r?\n/)` for function spans, and semantics' per-language line breaks (`semantics.mjs:293`) differ
  on purpose; port each literally.
- `uniqueItems` in Core's validator: ajv's error is `must NOT have duplicate items (items ## j and i are identical)` with
  params `{ i, j }`, from ajv's loop (scan from the end; `j` is the later index); deep equality for non-scalar items.
- Text output: `formatTerminalText` escapes C0/C1 (`\u0000-\u001f\u007f-\u009f`) and adds its notice line;
  `formatTerminalJson` escapes DEL and C1 after `JSON.stringify(…, null, 2)`; non-JSON errors go to stderr as
  `[code] message` with the usage suffix kept raw.
- `check` with no arguments or `--help`/`-h` first prints `USAGE` and exits 0 (`check.mjs:382`).

## Tasks

Each task ends with its focused tests green and one commit; the card's implementation review (Vibe) runs on the whole
diff after Task 7.

1. **Project, upstream copy, capture tool skeleton, Core opening.**
   - `src/Archify.Net.CodeAnalysis` (net10.0, references Core), Cli references it; solution and test project
     `tests/Archify.Net.CodeAnalysis.Tests` (xUnit, as the others).
   - `upstream/modules/code-analysis/`: `config/defaults.json`, the five `schemas/*.schema.json`, `package.json`, verbatim,
     embedded as resources; `upstream/UPSTREAM.md` lists them (its "not copied" row narrowed by C5).
   - `tools/capture-code-analysis-fixtures.mjs` copies those files and applies `tools/code-analysis-schema-patch.json`
     (JSON-pointer `add` operations; first entry: `csharp` and the declared language appended to
     `/properties/repository/properties/language/enum`); a test asserts the copy equals upstream plus the patch.
   - Core: `SchemaValidator` loads a schema by name from any registered resource (not only `DiagramType`), adds
     `uniqueItems`, and `Validate` gains `sourceReferencesOnly` (`validator.mjs:46` filter). Existing tests unchanged.
2. **Documents and inputs:** `fail`/`receipt`, glob, `stableJson`/`documentDigest`/`factsSnapshotId`, `loadConfig`/
   `mergeConfig`, `readJsonInput`, `schemaErrors` + the whole of `semantics.mjs`, `listFiles` + counters +
   `otherLanguageFiles`, the facts input (decided 1). Check: for every Node golden's `raw-facts.json`, the port's
   `factsSnapshotId` equals the recorded `snapshotId` and `schemaErrors` is empty.
3. **Module graph and `validateFacts`**, with the language branches (decided 2). Check: `module-graph.json` of every golden.
4. **Rules and evaluation:** the seven rules, `evaluate` (sort, `assignIds`, `attachEvidenceDigests`,
   `analysisContext`), duplicates validation and refusal. Check: `findings.json` of every golden; unit tests for the
   `csharp`/declared-language messages on hand-built facts.
5. **Review, overview, alignment:** `review.mjs`, `overview.mjs` + `architectureBrief` + `layerCounts`, `resolveMapping`
   + `alignDiagram` (minus `indicators` and `reviewTarget`) + `findingModules`. Check: `review.json`, `overview.json`.
6. **`check` command:** argv (`parseCheckArgs` plus `--facts`), `runCheck`/`finishCheck`, receipts, `formatText`,
   command strings (decided 4), output lock and `writeCheckOutputs`, `saveBaseline`, the Cli sub-dispatch and usage
   (decided 5). Check: every golden's exit/stdout/stderr and `--out` files.
7. **Goldens:** the capture tool's seed cases (below) minted from Node, the replay theory in
   `tests/Archify.Net.CodeAnalysis.Tests` (or Cli.Tests if its fixture replay helper fits; reuse, do not copy it), the
   port-only cases as plain tests. Mint the duplicate-rule card; close notes for C5 (deviation rows listed below).

## Capture and seeds

The tool runs each case in a fresh temp workdir, as `capture-cli-fixtures.mjs` does (same env scrub, `<WORK>`/`<SKILL>`
tokens, untokenised-temp-path guard), plus:

- It writes the case's facts with upstream's own `extractFacts(root, { language, config })` (imported from the copied
  skill) as `stableJson` to `<case>.raw-facts.json` beside the fixture, before any setup step, and again after a setup
  step that changes sources (then the case names which facts file each run uses). The C# replay passes
  `--facts <that file>` to every `check` run.
- Setup steps that run `check` (to create a baseline or a previous `findings.json`) are not replayed in C#: the fixture
  records the files they left (`baseline.json`, the `--out` directory) and the C# test seeds them.
- It records every file in `--out` after the run (byte-exact, tokenised) and the baseline file when one is written.
- V8's `JSON.parse` reason (`evidence.reason` of `cli/config-invalid` and `cli/input-not-json`) is masked on both sides the
  way `DeliverCommandTests.Parse_failures_match_node_but_for_the_v8_text` does (round 1, finding 4).
- It aborts unless `new Intl.Collator().resolvedOptions().locale` starts with `en` (chain plan) and the workdir is not
  inside a git repository (so `repository.url`/`baseRevision` are null on both sides).

Seed cases (one Node run each; trees are upstream's `test/fixtures/*` or small Python trees under
`tools/code-analysis-seeds/`):

| Group | Cases |
|---|---|
| run | `py-basic` `--json`; `py-basic` `--out --json`; `py-basic` text; `py-tasks` with its config `--out --json` and text; `java-basic` `--out --json`; `ts-basic` `--out --json`; `mixed --language py` (otherLanguages); `--fail-on never/error/info`; `ignore` a rule; `duplicates: {enabled: false}` |
| rules | one Python seed per rule not hit above (hub, concentration, internal-leak, module cycle, deferred import cycle), thresholds lowered by config where needed |
| review | `--update-baseline` (new, then with an existing baseline: kept/added/dropped); `--baseline` with accepted, accepted-changed and stale entries; `--accept id --reason`; `--revoke id`; `--compare` explicit; implicit previous in `--out`; `--new-only` with and without a previous run; comparison not comparable (config changed); `check/comparison-source-mismatch` (a `set` step rewrites the previous findings' `repository.root`) |
| diagram | `py-tasks --ir` (mapped, unmapped, undeclared edge); `--ir --map` with an ambiguous module |
| errors | `cli/usage` (no root, unknown option, `--map` without `--ir`, `--update-baseline` without `--baseline`, two baseline actions, `--accept` without reason, bad `--fail-on`), `--compare` missing and not a findings document, `--ir` not architecture, `--map` not an object, config missing/invalid JSON/not an object, baseline invalid, `baseline/finding-unknown`, `cli/root-invalid`; each with and without `--json` where the output differs |
| output | `analysis/output-busy` (an empty `.archify-analysis.lock` directory), `analysis/output-path-conflict` (`findings.json` is a directory) |
| help | `code-analysis check` (no args), `code-analysis check --help`, `code-analysis nope` |

Port-only tests (no oracle): the refusals of decided 1, 3 and 5; `--facts` + a mismatched `--language`; lock reclaim of an abandoned
owner (a label with a dead pid) and `analysis/output-recovery-required` (a `move-plan.json` in it); `uniqueItems` and
`sourceReferencesOnly` unit tests; the `csharp`/declared-language branches.

## Deviations for C5 to record

Facts input (chain plan); `--facts` refusals and codes (decided 1); C#/declared-language branches and schema patch (decided 2);
duplicates refusal (decided 3); `archify` command strings and the missing launcher (decided 4); sub-command refusals and
usage text (decided 5); cleanup warning format (decided 6); `internal/unclassified` text (decided 7).

## Self-review

- Every `check.mjs` option has a seed: `--language` (via `mixed`), `--config`, `--ir`, `--map`, `--baseline`,
  `--compare`, `--out`, `--fail-on` (four values), `--new-only`, `--update-baseline`, `--accept`, `--revoke`, `--reason`,
  `--json`; `--facts` is every seed.
- Every output document has a byte comparison: the five `--out` files, the baseline file, stdout/stderr.
- Every rule has a golden that fires it (table "rules"); the Java branch has `java-basic`; C#/declared-language unit tests.
- Every `fail(...)` in the scoped files is either a seed, a port-only test, or unreachable through `check` (C2/C3 paths:
  `external/*`, `review/analysis-mismatch`, `baseline/evidence-unverifiable` on external findings).
- Open for the implementation round: whether the Cli fixture replay helper can host the new group without copying it.

## Outcome (2026-12-18)

- Commits on `code-analysis`:
  - foundation: `253ebde`, `9348eaf`;
  - four stages, each built in its own worktree by a background agent: `2ec784e` module graph, `7cb8d70` rules,
    `3f7a7b6` review and baseline, `74c87f2` overview and alignment (merged by `7cab304`, `4f34785`, `2b8ec44`,
    `34ac774`);
  - check, output lock and replay suite: `55097d8`;
  - review round 2 test fixes: `3d0d7e7`;
  - then the docs commit.
- All 53 cases replay byte for byte (77 command runs, 72 written files). Test totals: Core 7272, Cli 1323 (167 of them
  code-analysis), Mcp 17, 0 failed.
- Beyond the plan:
  - The tests live in `Archify.Net.Cli.Tests`, not a new `Archify.Net.CodeAnalysis.Tests` project, so the replay could
    reuse the CLI fixture helpers.
  - The top-level usage kept upstream's `code-analysis check` line in place. `UsageEdit` drops the other nine.
  - The deviations of "Deviations for C5 to record" are already in `docs/deviations.md`, "Code Analysis (PORT-040)".
- Found for later cards:
  - C# facts with `functions[].definition` are refused by `ValidDefinitionExtent` (upstream's definition kinds only). This
    is noted on PORT-043.
  - Leftovers below the realistic-input bar are on PORT-046.
