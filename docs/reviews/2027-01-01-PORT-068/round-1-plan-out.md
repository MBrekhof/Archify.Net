## Findings

### 1. Decision 2 misstates upstream `lib/task.mjs` for Kotlin, omits `AiTask.cs` and `Alignment.cs` (`Indicators`), and leaves `CLIENT_EDITS` printing lowercase `"kotlin"`

- **Severity:** BLOCKING
- **File and line:** [2027-01-01-port068-code-analysis-engine-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L11-L24), [L54-L55](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L54-L55); port at `8689523`: [Page/AiTask.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Page/AiTask.cs#L49-L61), [Alignment.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Alignment.cs#L234-L238), [tools/capture-code-analysis-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-code-analysis-fixtures.mjs#L53-L59); upstream v3.5.0: [lib/task.mjs](file:///C:/projects/archify/archify/modules/code-analysis/lib/task.mjs#L216-L232), [overlay/inject.mjs](file:///C:/projects/archify/archify/modules/code-analysis/overlay/inject.mjs#L258-L266), [overlay/client/overlay.js](file:///C:/projects/archify/archify/modules/code-analysis/overlay/client/overlay.js#L477-L491), [L643](file:///C:/projects/archify/archify/modules/code-analysis/overlay/client/overlay.js#L643).
- **Concrete input that goes wrong:**
  1. `code-analysis task <out> --finding <kotlin-import-cycle-id>` on the planned `kotlin-cycle` tree: upstream [lib/task.mjs](file:///C:/projects/archify/archify/modules/code-analysis/lib/task.mjs#L216-L232) checks `facts.repository?.language === 'java'` (not `evidence.kind === 'structural'`), so for `kotlin` it does **not** say `"Java"` — it falls through to the generic import-time `IMPACT`/`PRESERVE` texts (*"These files cannot be read, tested or loaded independently of each other; load order may matter at import time (not proven)."*). In the port, `Page/AiTask.cs` is missing from the change table; once row 2 removes `"kotlin"` from `Languages.IsDeclared`, `AiTask.StructuralCycleOf("kotlin")` returns `null` and silently violates Decision 2. Conversely, adding `"kotlin"` to `AiTask.StructuralCycle` makes any Kotlin `task` replay fixture diverge from upstream's golden.
  2. `Alignment.Indicators` on a Kotlin file cycle with `--ir`: row 11 only updates `findingFiles` and `imported-boundary`, leaving [Alignment.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Alignment.cs#L234-L238) falling through to `_ => ("Java", "class initialization not assessed")` once `Languages.IsDeclared("kotlin")` becomes `false`.
  3. Any Kotlin page rendered with the copied `overlay.js`: upstream [overlay.js](file:///C:/projects/archify/archify/modules/code-analysis/overlay/client/overlay.js#L643) has no `kotlin: 'Kotlin'` in `LANGS`, so `CLIENT_EDITS`'s `named()` falls back to `data.repository.language` and renders lowercase `"kotlin source dependency"` / `"Structural kotlin source dependencies."` / `"kotlin · N files analyzed"`.
- **Fix:**
  - Correct Decision 2 to reflect what upstream actually emits (generic import-time text in `lib/task.mjs`, `"module-scope import"` in `overlay.js:477`, `"Java"` in `overlay/inject.mjs:266` and `overlay.js:489,491,1582`, and missing `kotlin` in `overlay.js:643` `LANGS`).
  - Add `Page/AiTask.cs` (lines 49–61) and `Alignment.cs` (lines 234–238) to the change table if keeping Decision 2's fix, and add a dedicated deviation test (not raw upstream replay equality) for a Kotlin import-cycle `task` (and for `prepare --ir` in PORT-069).
  - In `CLIENT_EDITS` ([tools/capture-code-analysis-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-code-analysis-fixtures.mjs#L54)), add `kotlin: 'Kotlin'` alongside `csharp: 'C#'` in `LANGS`.
- **Status:** VERIFIED

### 2. Decision 3 (`QUESTION_EDITS`) misses two broken `lib/explain.mjs` anchors, the `suffix` gate for declared languages, and `kotlin` in `DECLARED`

- **Severity:** BLOCKING
- **File and line:** [2027-01-01-port068-code-analysis-engine-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L56-L57); port at `8689523`: [tools/code-analysis-question-seeds.mjs](file:///C:/Projects/Archify.Net/tools/code-analysis-question-seeds.mjs#L26-L39); upstream v3.5.0: [lib/explain.mjs](file:///C:/projects/archify/archify/modules/code-analysis/lib/explain.mjs#L77-L85).
- **Concrete input that goes wrong:** Running `node tools/capture-code-analysis-fixtures.mjs` in Step 2 fails immediately with `question edit anchor does not occur once in lib/explain.mjs` on two anchors that changed in v3.5.0:
  1. `"&& ((language === 'py' &&"` was replaced by `&& matchesQuestionProducer(facts.repository)` + `(cpp || (suffix && entry.endsWith(suffix) && ...))`.
  2. `"'pass a captured JS/TS, Python, Java, Go, Rust, C or C++ source file and its matching analysis directory'"` now includes `Kotlin`.
  Even after replacing those anchors, editing only `question-calls.mjs` (as Decision 3 describes) leaves `suffix` `undefined` for declared languages (`StepScript`), so `savedEntry` in `lib/explain.mjs:80-82` evaluates to `false` and `question/declared` fails with `task/entry-invalid`. In addition, `DECLARED` at [tools/code-analysis-question-seeds.mjs](file:///C:/Projects/Archify.Net/tools/code-analysis-question-seeds.mjs#L26) still omits `'kotlin'`, so it would admit `"language": "kotlin"` as a declared language in the oracle.
- **Fix:** Update Decision 3 and Step 2 to also rewrite the two `lib/explain.mjs` edits in `QUESTION_EDITS` (admitting `DECLARED(language)` directly in `savedEntry`, rejecting upstream's 8 languages, and matching the updated `supportedFixes` anchor with `Kotlin`), and add `'kotlin'` to `DECLARED` in [tools/code-analysis-question-seeds.mjs](file:///C:/Projects/Archify.Net/tools/code-analysis-question-seeds.mjs#L26).
- **Status:** VERIFIED

### 3. `TaskRun.cs` usage text omits `kotlin` from the refused-languages list

- **Severity:** SHOULD-FIX
- **File and line:** [2027-01-01-port068-code-analysis-engine-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L23), [L52-L53](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L52-L53); port at `8689523`: [TaskRun.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/TaskRun.cs#L41); upstream v3.5.0: [bin/task.mjs](file:///C:/projects/archify/archify/modules/code-analysis/bin/task.mjs#L42-L46).
- **Concrete input that goes wrong:** `archify code-analysis task --help` prints *"facts of ts, py, java, go, rust, c and cpp do not"*, omitting `kotlin` even though Decision 1 closes `task --question` for `kotlin`. `CodeAnalysisReplayTests` masks `<TASK-USAGE>`, so replay tests will not catch the stale help line.
- **Fix:** Add `TaskRun.cs` (`Usage`) to row 12 and include `kotlin` in the refused list (`ts, py, java, kotlin, go, rust, c and cpp`).
- **Status:** VERIFIED

### 4. Row 11 misstates that `check --ir` writes `indicators` to `overview.json`, leaving `imported-boundary` untested by `check` seeds

- **Severity:** SHOULD-FIX
- **File and line:** [2027-01-01-port068-code-analysis-engine-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L22), [L68](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L68); upstream v3.5.0: [bin/check.mjs](file:///C:/projects/archify/archify/modules/code-analysis/bin/check.mjs#L142-L185), [overlay/inject.mjs](file:///C:/projects/archify/archify/modules/code-analysis/overlay/inject.mjs#L74-L118); port at `8689523`: [Check.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Check.cs#L202-L246).
- **Concrete input that goes wrong:** Running the planned `sarif-categories` seed with `check --ir` writes `overview.json` and the `check` receipt, neither of which includes `component.indicators` (only `Overlay.Build` embeds `alignment.components` into `repo.analysis.html`, which is PORT-069). Conversely, `findingFiles` affects `check` even **without** `--ir` via `FindingModules` -> `overview.json` (`moduleIds`, `impact`, `priorities`, `leads`).
- **Fix:** Note accurately in row 11 that `findingFiles` feeds `check` (with and without `--ir`) while `indicators` only reaches the HTML payload in PORT-069; verify the `imported-boundary` indicator with a unit test on `Alignment.AlignDiagram` here (or defer `indicators` to PORT-069 with a `prepare --ir` fixture).
- **Status:** VERIFIED

### 5. Control characters in `pathMappings[].to` / `pathBase` bypass `RepoPath`, and raw rejected paths remain in `nativeLocations` / `notices` (park)

- **Severity:** ACCEPTED-RISK (`park`)
- **File and line:** [2027-01-01-port068-code-analysis-engine-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md#L45-L47); upstream v3.5.0: [lib/external.mjs](file:///C:/projects/archify/archify/modules/code-analysis/lib/external.mjs#L310-L328); port at `8689523`: [External/ExternalImport.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/External/ExternalImport.cs#L111-L136), [External/LintReports.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/External/LintReports.cs#L89), [L121](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/External/LintReports.cs#L121), [External/Sarif.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/External/Sarif.cs#L100).
- **Concrete input that goes wrong:**
  - Config with `pathMappings: [{ "from": "/ci", "to": "src\u001b[31m" }]` or `pathBase: "sub\t"` and clean report path `/ci/a.ts`: `RepoPath` runs both control-character checks before applying `pathMappings` and `pathBase`, so the normalized `locations[].file` retains the control character and flows unescaped into `task` Markdown stdout (`AiTask.RenderMarkdown`, which does not run `Check.FormatTerminalText`).
  - Report with control characters in ESLint `filePath` (with `fatal: true` or `ruleId: null`), Ruff `filename` (`invalid-syntax`), or SARIF `uriBaseId` (unresolved): `RepoPath` rejects the path for `locations[].file`, but the raw string still lands in `analysis.external[].notices[].message` and in `external.origin.nativeLocations` (where `AiTask.RenderMarkdown` prints DEL/C1 `\u007f-\u009f` unescaped in JSON fences).
- **Fix:** For `pathMappings[].to` / `pathBase`, adding a final `relative.Any(char.IsControl)` check at the end of `RepoPath` closes the normalized-path hole with zero impact on valid upstream fixtures. Retaining raw `nativeLocations`/`notices` matches upstream's exact schema/parity contract; `check` terminal output already escapes all `Cc` characters.
- **Status:** VERIFIED

---

## Answers to Questions

1. **Missed or misassigned upstream `v3.3.5..v3.5.0` changes reaching `check`, `task`, or `verify-change`:**
   - **Missed in the plan:**
     - `bin/task.mjs` `USAGE` adds `Kotlin` -> port's [TaskRun.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/TaskRun.cs#L41) needs `kotlin` in its refused-languages list (Finding 3).
     - `lib/explain.mjs` (`QUESTION_EDITS` anchors + `savedEntry` check) -> needed by Step 2 capture (Finding 2).
     - `Page/AiTask.cs:49-61` and `Alignment.cs:234-238` (needed for Decision 2, plus `kotlin: 'Kotlin'` in `CLIENT_EDITS`, Finding 1).
   - **Already handled / no-op in C#:** `import/eslint.mjs` (`Object.hasOwn(rules, message.ruleId)`) is already safe on C# `JsonObject`; `lib/analysis.mjs` (`validateFacts` no-eager for Kotlin) and `evaluate/rules/coupling/cycle.mjs` are already wired through `Languages.StructuralName`; `lib/task-command.mjs` base64 placeholder change doesn't affect `TaskCommand.cs` (no base64 launcher); `schemas/semantics.mjs:391` (`callTargetErrors`) omits `model.kotlin` upstream while `Semantics.cs:569` uses `c.Model.Any` (adding `Kotlin != 0` to `Model.Any` only differs on invalid Kotlin facts whose target has the right line and wrong column).
   - **Misassigned / overstated:** `overlay/inject.mjs` `indicators` (row 11) is only used by the HTML overlay (PORT-069), not `check`/`overview.json` (Finding 4). `lib/output.mjs` (`capturedSourceWriter`/`readCapturedSource`) and the rest of `overlay/` are rightly deferred to PORT-069.

2. **Config digest and other places comparing/printing `include` and `exclude`:**
   - After row 1 strips strings ending in `*.kt` from `settings.include` and `settings.exclude` whenever `lang != "kotlin"`, the `configDigest` of a default run is **unchanged for every language except `kotlin`**, including `csharp` and declared languages (even a declared `"Kotlin"`).
   - Other places reading `include` / `exclude` / `Config.Defaults()`:
     - [SourceInventory.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/SourceInventory.cs#L42-L47) (`CppIncludeFor`) compares `config["include"]` to `Config.Defaults()["include"]`: on a default run both gain `**/*.kt`, so equality still holds and C/C++ widening works (matching upstream [extract/cpp/index.mjs](file:///C:/projects/archify/archify/modules/code-analysis/extract/cpp/index.mjs#L18-L29)).
     - [Extract/CSharpAdapter.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Extract/CSharpAdapter.cs#L36-L43) (`IsDefault` in `Files` and `HasDefaultSources`): default `include` matches `Config.Defaults()["include"]` and widens to `**/*.cs`; `**/target/**/*.kt` in `exclude` does not affect `.cs` files.
     - [Check.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Check.cs#L196) -> [Overview.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Overview.cs#L204) prints `config["exclude"]` verbatim as `coverage.files.excludePatterns` in `overview.json` (now includes `**/target/**/*.kt`, matching upstream and noted in Step 5).
     - [External/ExternalImport.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/External/ExternalImport.cs#L181) uses `config["exclude"]` for `excluded(file)` (now excludes `**/target/**/*.kt` supplemental reads, matching upstream).

3. **Language switches not in the plan, and what changes for an existing `"language": "kotlin"` facts file:**
   - **Switches not in the plan:** [Page/AiTask.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Page/AiTask.cs#L49-L61) (`StructuralCycle`), [Alignment.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Alignment.cs#L234-L238) (`Indicators`), [TaskRun.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/TaskRun.cs#L41) (`Usage`), [tools/code-analysis-question-seeds.mjs](file:///C:/Projects/Archify.Net/tools/code-analysis-question-seeds.mjs#L26) (`DECLARED`), [tools/capture-code-analysis-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-code-analysis-fixtures.mjs#L54) (`CLIENT_EDITS` `LANGS`), and [Page/Prepare.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Page/Prepare.cs#L12-L18) (`Usage`/`ServeUsage`, deferred to PORT-069; `Cli.cs` already lists `kotlin`). (`AiTask.cs:387-395` fences stay empty for Kotlin to match upstream `lib/task.mjs:531-533`.)
   - **Existing `"language": "kotlin"` facts file (previously read as a declared language):**
     - `Languages.IsDeclared("kotlin")` flips from `true` to `false`.
     - `Semantics.cs` stops accepting `callModel: "declared-calls-v1"` and `declared-*` resolutions/reasons, and starts accepting `kotlin-static-lexical-v1/v2`, `kotlin-scope-function`, `Kt*` definition kinds, and `languageScope` (`language: "kotlin"`).
     - `Question.cs` (`task --question`) stops accepting it and fails with `task/entry-invalid`.
     - `ModuleGraph.cs` switches from depth-2 directory grouping to Gradle/Maven `build-modules` / `src/<set>/kotlin` `packages` (adding `grouping.kotlin` and changing module/cycle ids).
     - `Cycle.cs`, `ImportCycle.cs`, and `Check.FormatText` print `"Kotlin"` instead of lowercase `"kotlin"`.
     - `Evaluate.cs` stops stripping `*.kt` globs from `configDigest` for `language == "kotlin"`.
     - `SourceInventory.cs` stops counting `.kt` as an "other language" when `selectedId == "kotlin"`.

4. **SARIF `ruleOutcomes` (`ruleOutcomesOf` and `statedRuleId`) pitfalls in C#:**
   - **Index `-1`:** SARIF defaults `rule.index`, `ruleIndex`, and `rule.toolComponent.index` to `-1`. In JS, `result.rule?.index ?? result.ruleIndex` yields `-1` when `rule.index` is `-1` (does **not** fall back to `ruleIndex`), then `index >= 0` is false so it falls through to `rule.guid`. Similarly, `reference?.index !== undefined` with `index: -1` evaluates `extensions[-1]` (`undefined`) and does **not** fall back to `reference.guid` or `driver`. Using `Sarif.cs`'s `Offset()` helper for `??` would wrongly fall back from `-1` to `ruleIndex`.
   - **GUID without index (or out-of-bounds index with GUID):** JS uses `||`, so an absent, negative, or out-of-bounds index—or an indexed rule with empty `id: ""`—falls through to `component?.rules?.find(r => r.guid === result.rule.guid)?.id`. Also note `reference.guid` searches `[driver, ...extensions]`, whereas `reference.index` indexes `extensions` only.
   - **Empty rule id (`""`):** JS truthiness skips `""` in `result.ruleId || result.rule?.id`, in `if (!ruleId) return`, and in `.filter(Boolean)` on `declared`. In C#, use `NonEmpty(...)` rather than `??` / `!= null`.
   - **Sort order and cap:** `reported` sorts by UTF-16 code units (`StringComparer.Ordinal` / `Ca.CompareText`), not `Js.LocaleCompare`; `unreported` checks hierarchical `RULE/sub` coverage against the **full** `reported` list *before* slicing to 200; `counts` keeps exact key order (`failed`, `suppressed`, `notApplicable`, `passed`), and `ruleOutcomes` sits after `categories` (which sits after `reportFile`) in `analysis.external[]`.

5. **External import changes for a report *without* `relatedLocations` / `categories`:**
   - `relatedLocations`, `categories`, and the `ownership-split` counter change **no** id, `reviewDigest`, baseline, or comparison when those settings are absent.
   - **What *can* change without those settings:**
     - **BOM text hashes (`bomText` / `distinctTextHashes`):** For a `.py` (or `.kt`) file with a UTF-8 BOM whose report embedded BOM-bearing text (`sourceTextHashes`), `binding` changes from `changed` to `verified` (making previously un-acceptable findings acceptable in baselines and clearing `external-binding-changed` in comparisons). If two distinct text hashes both match (one with BOM, one without), `binding` changes from `changed` to `unverified`.
     - **SARIF `ruleOutcomes`:** Adds `analysis.external[].ruleOutcomes`, leaving finding ids, `reviewDigest`, baselines, and `comparability` unchanged, while changing `findingsSha256` and `taskAnalysisDigest`.
     - **SARIF fix `description.id`:** Resolving fix descriptions via `rule.messageStrings` / `globalMessageStrings` changes `suggestions` and thus `reviewDigest` (triggering `accepted-changed` / `evidence-changed`) for findings that used message IDs on fixes.
     - **GitHub review `start_line`:** An invalid `start_line` (`> line`, `<= 0`, or non-integer) on a current comment now falls back to `comment.line` instead of failing `NormalizedLocation`, changing `locations`, `binding`, and `fallbackFingerprint` (not `id`, since GitHub comments use `github-comment/v1:<id>`).

6. **Control characters in paths — entry points and sinks:**
   - **Blocked by `RepoPath`:** raw relative paths (ESLint `filePath`, Ruff `filename`, GitHub review `comment.path`, manifest `files` keys and `scope.files`), percent-encoded relative SARIF URIs (decoded in `Sarif.cs:122` before `RepoPath`'s first check), and percent-encoded `file:` URIs including those resolved via `uriBaseId` (caught by `RepoPath`'s second check after `DecodeUriComponent`). Note: ESLint `result.source` is source text (not a path) and is only hashed.
   - **Still gets through:**
     - `pathMappings[].to` and `pathBase` (applied *after* `RepoPath`'s checks -> enters normalized `locations[].file` and `subject.file`).
     - Literal `\t`/`\n`/`\r` inside a SARIF `uri` resolved through `uriBaseId` are silently stripped by WHATWG `URL` / `FileUrl.Parse` (producing a clean path, not a control char).
     - Rejected report paths remain in `external.origin.nativeLocations`, and raw ESLint `filePath` (`fatal`/`ruleId: null`), Ruff `filename` (`invalid-syntax`), and unresolved SARIF `uriBaseId` land in `analysis.external[].notices[].message`.
   - **Where they end up:** `check` terminal text and `--json` escape all `Cc` (`[\u0000-\u001f\u007f-\u009f]`); `task` Markdown stdout prints `locations[].file` with no control-character escaping and prints `origin` JSON with C0 escaped but DEL/C1 (`\u007f-\u009f`) raw; `repo.analysis.html` embeds JSON with C0 + `<`/LS/PS escaped and DEL/C1 raw.

7. **`findingFiles` and `indicators` split from `overlay/inject.mjs`:**
   - Nothing else in `overlay/inject.mjs` reaches `check`: `bin/check.mjs` imports only `alignDiagram` and `findingModules`. `collectSnippets` / `buildOverlay` / `renderAtlasView` are only used by `prepare` / `serve` (PORT-069).
   - In fact, `indicators` itself is **not** needed for `check` (only `findingFiles` feeds `overview.json` and the `check` receipt, both with and without `--ir`); `indicators` only feeds the HTML overlay in PORT-069 (Finding 4).

8. **Decision 1 & Decision 2 — what they break and simpler choices:**
   - **Decision 1 (no `task --question` for Kotlin):** Breaks any existing producer writing `"language": "kotlin"` with `declared-calls-v1` (those must switch to another declared id like `"Kotlin"` and also lose depth-2 grouping). It is still the simplest choice because it keeps all 8 upstream languages under one rule ("closed to `--question`; only C# and declared languages open"), provided `TaskRun.cs:41`, `DECLARED` in `code-analysis-question-seeds.mjs`, and `docs/deviations.md` are updated.
   - **Decision 2 ("Kotlin" where upstream says "Java"):** Breaks on `lib/task.mjs` because upstream does **not** say `"Java"` there—it emits the generic import-time cycle text—and changing `AiTask.cs` will break raw upstream replay parity on any Kotlin `task` fixture while `Alignment.cs:234-238` and `CLIENT_EDITS` (`LANGS`) are currently missed (Finding 1). Simpler/cleaner split: keep `CLIENT_EDITS` (`LANGS` + `named()`) and `Alignment.cs:234-238` fixing the page/indicator `"Java"` bug (extending `UPSTREAM-020`), and explicitly decide for `AiTask.cs` whether to match upstream's import-time fallback (zero `task` deviation) or fix upstream's omission with a listed `Page/AiTask.cs` edit, a deviation row, and a dedicated test.

BLOCKING: 2, SHOULD-FIX: 2, ACCEPTED-RISK: 1
