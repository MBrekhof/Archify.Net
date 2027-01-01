# PORT-068 (C19): the Code Analysis engine, importers and questions at v3.5.0

Card: PORT-068 (CARD-3811). Chain plan: `2026-12-31-port049-upstream-350.md`, decisions 1 to 9. Branch `repin-350`, after PORT-067.

**Goal:** `code-analysis check`, `task` and `verify-change` give what upstream v3.5.0 gives for the same facts file, and Kotlin is a known language.
The page, the live server and zh-TW are PORT-069.

## What changes

Upstream paths are below `archify/modules/code-analysis/`, port paths below `src/Archify.Net.CodeAnalysis/`.

| # | Upstream | Port | What |
|---|---|---|---|
| 1 | `evaluate/index.mjs` | `Evaluate.cs` | globs that end in `*.kt` stay out of the config digest unless the facts are Kotlin; `tsCompiledOutputs` in the context |
| 2 | `graphs/module.mjs`, `lib/analysis.mjs`, `rules/coupling/*` | `Languages.cs`, `ModuleGraph.cs`, `Rules/InternalLeak.cs`, `Rules/ImportCycle.cs` | Kotlin: no eager count, grouping by build module or by package below `src/<set>/kotlin`, structural cycles under its own name, no `internal-leak`; one changed sentence for deferred cycles |
| 3 | `schemas/semantics.mjs` | `Semantics.cs` | call model `kotlin-static-lexical` v1 and v2, resolution `kotlin-scope-function`, four definition kinds |
| 4 | `extract/index.mjs` | `SourceInventory.cs` | `.kt` files are counted, after Java |
| 5 | `import/sarif.mjs` | `External/Sarif.cs` | `ruleOutcomes`: per rule failed, suppressed, notApplicable or passed; declared rules without a result are only counted; text of a fix may be a rule's message id |
| 6 | `import/github-review.mjs` | `External/LintReports.cs` | replies are gathered first, from every author; a reply without a body is no error; the pointer of a bad comment names `/comments`; `start_line` only when it is a line at or before `line` |
| 7 | `lib/external.mjs` | `External/ExternalImport.cs` | settings `relatedLocations` and `categories`; text hashes also match the text with its BOM; two different text hashes for one file leave it unverified; control characters in a path |
| 8 | `lib/evidence.mjs`, `core/source-decoding.mjs` | `External/SourceText.cs`, `Page/Evidence.cs` | `.kt` text drops the BOM when it is valid UTF-8; `bomText`; text hash check in `task --verify` |
| 9 | `lib/review.mjs` | `Review.cs` | `typescript-compiled-outputs-changed` |
| 10 | `lib/verification-context.mjs` | `Page/Verification.cs` | the capture digest leaves the category mapping out |
| 11 | `overlay/inject.mjs`, `findingFiles` and `indicators` only | `Alignment.cs`, `Page/AiTask.cs` | a finding with `relatedLocations: reference` belongs to its primary locations; this reaches `overview.json` of `check`. Item "Architecture boundary" for imported boundary findings: only on the page, but the same function; a unit test covers it here |
| 12 | `bin/check.mjs`, `bin/task.mjs` | `Check.cs`, `TaskRun.cs` | `kotlin` in the usages (`task`: among the languages without questions) and the name in the text report |
| 13 | `schemas/*.json`, `config/defaults.json` | `tools/code-analysis-schema-patch.json` | copied; the patch's text names Kotlin |

Not ported, because the code it changes is not in the port: the Kotlin, TypeScript and other extractors, `lib/change-question.mjs` (PORT-047),
`lib/architecture-drift.mjs` and `bin/drift.mjs`, the walk in `extract/shared/files.mjs`, `runCheckCli` and `runTaskCli` (wrappers for the unported
`changes` command), `lib/task-command.mjs` (the base64 launcher was never ported; the printed command is the same). Sorting ties (`a < b ? -1 : a > b ? 1 : 0`)
change no result: the compared names are unique.

Left for PORT-069: `capturedSourceWriter` and `readCapturedSource` (`lib/output.mjs`), the rest of `overlay/`, `analyze-run.mjs`, `analysis-session.mjs`, `serve.mjs`, `zh-TW`.

## Points to get right

- **The digest.** The defaults gain `**/*.kt` and `**/target/**/*.kt`. They must not reach the digest of a run in any other language, C# and
  declared languages included, or every baseline comparison says that the configuration changed. Test: the digest of a default C# run is the one from before this card.
- **Rule outcomes.** A result that is no finding names its rule without validation (`statedRuleId`); an unresolvable reference loses only the
  rule. `RULE/sub` covers the declared `RULE`. At most 200 rules are listed, the counts stay exact. No rules and no results: no field.
- **Ids stay put.** `categories` and `relatedLocations` change neither ids nor review digests. A result that is kept only because of `reference` takes its
  number from a counter of its own.
- **Control characters:** every character of Unicode category Cc, in the raw path and again after the percent-decoding of a `file:` URI. `char.IsControl` is
  exactly that category. The decoded path of a relative SARIF URI goes through the first check.
- **`bomText`** exists only when the decoder dropped a BOM and changed nothing else (Python, Kotlin).
- **`.kt` decoding:** valid UTF-8 loses one BOM; invalid UTF-8 keeps it and gets replacement characters.

## Decisions

1. **Kotlin is a known language, like Java:** the schema, grouping, rules, inventory and messages. `task --question` stays closed for it, as for upstream's
   other languages (PORT-038 decision 2). A producer that wants questions declares a language of its own, such as `Kotlin` with a capital.
2. **Upstream says "Java" for Kotlin** in the indicator of the diagram and on the page (the same defect as UPSTREAM-020), and its task text for a Kotlin file
   cycle is the one for import-time languages ("load order may matter at import time"). The port names Kotlin and gives it the structural text, as it does for
   C#: `Alignment.Indicators`, `AiTask.StructuralCycle`, `LANGS` in `CLIENT_EDITS`. Row in `docs/deviations.md`, test in `CodeAnalysisPrepareTests`.
3. **`QUESTION_EDITS`** are written again for the new `question-calls.mjs`: C# as a row in `PRODUCERS`, declared languages in the two functions that read
   it, and in the two places of `lib/explain.mjs` that changed (`savedEntry`, which asks for a known suffix, and the text of the fix). `kotlin` joins the
   languages that are not declared ones. What the edits admit stays the same.
4. **Re-copying also brings the new client files of the page.** The page rows of `CodeAnalysisReplayTests` and the serve row are then red until PORT-069,
   as the chain plan says. No other group may stay red.

## Seeds

Small, next to the existing ones:

- trees `kotlin-cycle` (one Gradle build, packages below `src/main/kotlin`, a file cycle, a unique same-scope call) and `kotlin-builds` (two build modules);
  `check --out` and the text report; `check` on `py-basic` with a `.kt` file beside it (inventory);
- `sarif-outcomes`: pass, notApplicable, suppressed and failed by id, index and GUID, in the driver and in an extension, a silent rule, a rule with a sub id, and 205 rules;
- `sarif-categories`: one mapped and one unmapped rule, with a diagram; the same report with and without the mapping against one baseline;
- `sarif-related`: `owner` and `reference` with a diagram, a result without a primary location and one whose primary location does not resolve;
- `github-review`: replies before their root and without a body, a `start_line` after `line`;
- `text-bom`: a Python file with a BOM, its text in the report with and without the BOM, and both;
- `control-characters`: a tab in a relative path, `%0A` in a `file:` URI and in a relative SARIF URI;
- bad settings for `relatedLocations` and `categories`;
- `units.json`: `.kt` decoding (BOM, invalid bytes).

## Steps

- [x] 1. Plan round (Gemini).
- [x] 2. Capture tool at v3.5.0: `CLIENT_EDITS`, `QUESTION_EDITS`, schema patch, seeds; `--copy`.
- [x] 3. Engine: rows 1 to 4, 9, 12.
- [x] 4. Importers: rows 5 to 8, 10, 11; the control-character test fails first.
- [x] 5. Capture twice, identical; compare the old fixtures: only version fields, the Kotlin globs and named changes may differ.
- [x] 6. Full suite against `f2`: 13 known red rows, plus page rows for PORT-069.
- [x] 7. Implementation round (Gemini), docs (`deviations.md`, README), handoff, commit, push.
