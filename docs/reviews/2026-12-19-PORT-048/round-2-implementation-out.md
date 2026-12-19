Review complete. I read the full diff, `Languages.cs`, the new fixtures, the plan, both round-1 documents, and traced every replaced list/dictionary/switch in the working tree against `master`, plus the oracle side (`lib/explain.mjs`, `lib/question-calls.mjs`, `lib/question-incoming.mjs`, `core/source-range.mjs` in `C:\Projects\archify`). I ran nothing; all verdicts are from reading code.

## Q1 — Round-1 findings

| # | Verdict | Evidence |
|---|---|---|
| 1 Page says "Java" for a declared language | **FIXED** | `CLIENT_EDITS` (tools/capture-code-analysis-fixtures.mjs) wraps four texts in `named()`; minted `overlay.js:477, 489, 492, 1476`, helper at `:623`. Real browser test `The_page_names_a_declared_language` (CodeAnalysisPrepareTests.cs:53) asserts "· COBOL source dependency", "· COBOL source dependency · solid", "Analysis scope · COBOL", "1 dependency record could not be resolved", no "Java" in the reader, `Assert.Empty(errors)`. It exercises the crossing-kind and kindText paths; the tooltip (:492) and cycle-caption (:1476) sites are not directly asserted (same helper — see Q5). Wider fix for C#/Rust/C/C++ per decision 1, documented in deviations.md (UPSTREAM-020). |
| 2 Usage texts name the old languages | **FIXED as decided** | `TaskRun.cs:40-43` rewritten. The `check`/`prepare` `--language` enumerations stay per decision "TAKEN-DIFFERENTLY" (the option selects an extractor). |
| 3 `languageScope` has no shape | **NOT FIXED for `task --question`** | Documented in deviations.md and refused by `check`'s schema — but the plan says such a file "is refused", and `RunQuestion` (TaskRun.cs:171-176) reads raw-facts.json with **no** `Schemas.Errors` call; `Question.cs` ignores `languageScope` while the edited oracle reads it (explain.mjs:95, 120-130, 155). See Finding 1. |
| 4 Capture tool cannot apply `set` | **FIXED** | Patch loop now handles `edit.set` and throws on unknown paths (capture tool); proven by the minted `upstream/.../raw-facts.schema.json` carrying the pattern instead of the enum. |
| 5 Reasons not limited to the two new ones | **OBSOLETE** (accepted as decided) | Wording only; upstream's general reasons stay allowed, as for C#. Not made worse. |

## Q2 — C#, the seven, and null: does anything answer differently than on `master`?

| Site | Result |
|---|---|
| `ModuleGraph.CountsEager` (ModuleGraph.cs:20, used at :68 and :489) | Identical: ts/py/go → eager, java/rust/c/cpp/csharp → not, **null → eager on both** (`Contains(null)` false on master; `null is not ("c" or "cpp")` + `StructuralName(null)` null on new). Build/Validate agreement is by construction (one function). |
| `Cycle` (Cycle.cs:71) | Identical branch and display strings for java/rust/csharp; ts/py/go/null → non-structural as on master; c/cpp keep their own branch in `Run`. |
| `ImportCycle` (ImportCycle.cs:80) | Identical; message display values unchanged for known ids; c/cpp branch untouched. |
| `InternalLeak.Enabled` (InternalLeak.cs:25-26) | Identical truth table, including **null → enabled on both**. |
| `Alignment` (Alignment.cs:234-237) | rust/csharp arms unchanged; default ("Java") unchanged for ts/py/java/go/c/cpp/null. |
| `AiTask` (AiTask.cs:50-63) | Dictionary keeps rust/java/csharp with byte-identical texts; seven/null → null on both. |
| `Semantics` (Semantics.cs:52-79, 406, 558-559) | Known ids untouched; `Model.Of` is only called with `ResolutionModels` languages (:559); line-break choice identical for known languages (the renamed field was only nonzero for the old extra language); `exactRanges` unchanged for known. |
| `Question` (Question.cs:65, 171, 185) | Entry check, coverage, limitations identical for csharp/seven/null. |
| `Check.cs:403` | Fallback `GetValueOrDefault(language, language)` unchanged; only the removed language's entry left the map. |
| `overlay.js` `CLIENT_EDITS` | java: identical ("Java" via `LANGS`). ts/py/go: identical fallback branches. null: identical (both guards falsy). Unresolved-count wording: identical for all eight + null (rust stays "import" on both). **Changed, intended:** the four structural texts now name csharp, rust, c and cpp instead of "Java" — round-1 decision 1 (UPSTREAM-020), documented in deviations.md. |

No unintended changed result for C#, the seven, or a missing language.

## Q3 — `QUESTION_EDITS` vs `Question.cs`

The texts match exactly (DeclaredCallLimits ≡ DECLARED_LIMITS including the two shared trailing lines; entry-invalid fix text; `declared-by-the-facts-file`; the brief's imports line; the JS `DECLARED` predicate ≡ `IsDeclared` for every string id). Entry check, coverage/`unavailable` reason chain, and the navigator are equivalent; the line-break policy matches (`core/source-range.mjs` CRLF_BREAK ≡ `Schemas.cs` CrlfBreak). One divergence the `question/declared` case does not show — Finding 1 below. Pre-existing and not made worse (not reported as findings): the U+2028/2029 split difference in the "outside the captured file" check (explain.mjs:137 vs `SourceText.SplitLines`), and the oracle's still-active java/go/rust/c/cpp `savedEntry` disjuncts vs the port's refusal (PORT-038, accepted).

## Q4 — Documents

Right and sufficient for the documented contract (id charset, known-ids spelling, structural reading, call model/resolutions/reasons, sourceRange digest, target-at-function-start, `"calls": []`, languageScope/methodDeclarations exclusion — all in deviations.md "More languages"; README and the skill reference agree). One rule a producer would run into that is not written down: that **`task --question` does not refuse** a declared-language facts file carrying `languageScope`/`methodDeclarations` — the plan says such a file "is refused", but only `check` refuses it. That is Finding 1's documentation side.

## Q5 — Assumptions and their tests

- Schema pattern accept/reject → `Raw_facts_schema_takes_any_printable_language_id` (CodeAnalysisFoundationTests.cs:36) — real; runs `Schemas.Errors` on the embedded patched schema. (The first facts file is java whose 7 calls are all unresolved without targets, so no model-gated check fires; the declared-id cases pass by the same path as master's csharp case.)
- Structural reading, own name, internal-leak off → `Cycles_are_structural_under_the_languages_own_name` (CodeAnalysisRulesTests.cs:42) — real, calls the rules directly with COBOL.
- End-to-end pipeline on declared facts (eager agreement, Alignment, AiTask texts) → `A_structural_cycle_reads_like_javas_under_the_languages_own_name` (CodeAnalysisPrepareTests.cs:27) — real, runs the prepare CLI.
- Page texts → `The_page_names_a_declared_language` — real browser test. **No test reaches** the tooltip (`overlay.js:492`) or cycle-caption (`overlay.js:1476`) `named()` sites; those rest on the shared helper — verified by reading (hoisting safe: single IIFE, `LANGS` assigned at :622 before any render call; ids cannot contain `$`, so `replace` is safe), not by a test.
- Semantics refusals → `Declared_targets_need_a_declared_language_and_its_call_model`, `A_call_target_must_be_a_captured_declaration` (CodeAnalysisCSharpTests.cs:255-268) — real, via `Schemas.Errors`.
- Question parity → `question/declared.json` (minted from the edited oracle; covers both resolutions, both reasons, callers, CRLF). **ASSUMPTION**: I could not execute the replay suite (review-only); parity rests on the fixture's presence, not on a run I observed.
- CLI report label fallback (`Check.cs:403`) → **no test reads the report line for a declared id**; proven only by reading. (Round-1's decision cited the browser test for "the receipt's label" — that test reads the page's coverage line, not the CLI report.)
- Case-variant ids are declared (decision 3) → no test names one; proven by reading `Languages.cs` (ordinal exclusion); behaves identically to the tested COBOL.
- Escaping safety → charset pinned by the schema test; error-free render by the browser test.
- QUESTION_EDITS anchors still match upstream → no in-repo test (capture is a manual run; drift accepted PORT-039); proven at mint time by the minted fixtures' existence.

## Findings

**1. SHOULD-FIX — `task --question` silently accepts declared-language facts carrying `languageScope` and diverges from the edited oracle.**
- **Where:** `src/Archify.Net.CodeAnalysis/TaskRun.cs:171-176` (`RunQuestion` reads raw-facts.json straight into `Question.Build`, no `Schemas.Errors`); `src/Archify.Net.CodeAnalysis/Question.cs:37-38` (`Reader.Captured` built from `files` only) and `Scope()` (no `languageScope` key); oracle side: `lib/explain.mjs:95` (metadata files join `captured`), `:120-130` (`languageInputs`, `factsStatus = 'resolution-input-changed'`), `:155` (`scope.languageScope`/`languageInputs` in output) — none touched by `QUESTION_EDITS`.
- **Input:** raw-facts.json with `"language": "COBOL"`, otherwise valid declared facts, plus a `languageScope` object (e.g. with `metadata`, as upstream's own py/go producers write). `check` refuses it (schema oneOf); `task <dir> --question … --entry <captured file>` accepts it silently. The oracle's brief adds `scope.languageScope`, treats metadata files as captured (real `targetNavigation` evidence instead of `target-not-captured`) and can flip calls coverage to unavailable with reason `entry-resolution-input-changed`; the port's brief omits all of that. `question/declared.json` has no `languageScope`, so no fixture shows it.
- **Why now:** on `master` this was unreachable — only the port's own producers wrote the extra languages' facts and they never write `languageScope`. PORT-048 makes third-party producers realistic, and the producers they model on write `languageScope`. The plan's stated mechanism ("a facts file … with either of them is refused") holds only for `check`.
- **Fix:** either port the `languageScope` reading into `Question.cs` (Captured, factsStatus, Scope) to match the oracle, or refuse facts carrying `languageScope`/`methodDeclarations` in `RunQuestion` with a clear error; add a fixture either way, and correct the plan/deviations wording. (Contrived instances of the same root gap — no validation in `RunQuestion` — exist, e.g. `"language": ""`, which `IsDeclared` accepts but the JS predicate rejects; not reported separately.)
- **VERIFIED** (read both sides; not executed).

BLOCKING: 0, SHOULD-FIX: 1, ACCEPTED-RISK: 0
exit code 0, 7 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-2-implementation-out-20261219-202904
