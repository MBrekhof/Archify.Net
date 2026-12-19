Review complete. Read-only throughout: `git log/diff --stat` (read-only), all port files, the upstream oracle at `v3.3.5`, and the test suite. No files changed, no processes/builds started, no `appsettings.*.json` opened.

## Q1 — round-1 findings

| # | Verdict | Evidence |
|---|---|---|
| 1 (scope table: source-range / line-ranges / repository-location) | FIXED (as decided) | `SourceRange` ported in `Schemas.cs:47-91`, exercised by `Semantics.cs` and proven by `CodeAnalysisFoundationTests.Upstream_facts_validate_and_keep_their_snapshot_id` (every golden facts file round-trips through `Semantics`, which calls `ValidSourceRange` on every function). `createRangeDigest` is unreachable: `Evaluate.cs:42-46` refuses `duplicates/not-ported` before any rule runs. `RepositoryLocation` exercised by `CodeAnalysisReviewTests.Repository_scope_change_is_detected` (`CodeAnalysisReviewTests.cs:156`). Tests are real. |
| 2 (`--facts` keeps root checks at the right point) | FIXED | `Check.cs:146-147` (`cli/root-invalid` is the first statement of `ExtractFacts`), called at `Check.cs:113` after `--revoke` (:100), `--ir`/`--map` (:102-122) and `--compare` (:106-108) — exactly upstream's order (`check.mjs:73-103` → `analysis.mjs:74-77`). Golden `errors/root-invalid.json` replays through it. |
| 3 (adopt loses `--language` under `--facts`) | FIXED in code, NOT golden-covered | `Check.cs:158-159` allows `--language` equal to the facts' language; `Check.cs:246` passes it to `TaskCommand.Baseline` (`TaskCommand.cs:17-19`), which also emits `--facts`; the replay strips only that flag (`CodeAnalysisReplayTests.cs:83-84`). But the only `--language` fixtures (`run/mixed-language-py*.json`) contain no `adopt` line, so no golden exercises adopt-with-`--language`. Code-verified, test = ASSUMPTION. |
| 4 (V8 `JSON.parse` reason) | FIXED via mask — see Finding 2 for the mask's blind spot | `CodeAnalysisReplayTests.cs:17,78-86` `Reason()` mask, per decision 4. |
| 5 (integer-like keys in `--config` reorder `configDigest`) | ACCEPTED-RISK (unchanged) | Still accepted; contrived input. |

## Q2 — can the replay normalisation hide a real difference? Yes, three ways

`CodeAnalysisReplayTests.cs`: (a) `Reason()` (line 17) rewrites **any** `"reason": "..."` on both sides — including inside *written documents* (`Snapshot` values go through `Actual`, line 74), and baseline files written by `--update-baseline`/`--accept` contain `"reason"` fields, so a real byte difference in a written baseline's reason would be masked; (b) the `--facts` strip (lines 83-84) removes ` --facts <path>` at **any** position, so a misplaced or duplicated `--facts` in `gate.adopt` is invisible; (c) `Snapshot` (lines 93-101) records only created/modified files, so a run that **deletes** a pre-existing file (e.g. an old `--out` document) is never compared. The `<WORK>` replacement itself only equates path-vs-path at the same position and is fine.

## Q3 — `Output.cs` vs `lib/output.mjs`

Line-by-line: claim/reclaim/busy/recovery-required/rollback logic, move order (backup then candidate, findings last), `wx` plan file, warning text — all match. No path loses or mixes the five documents: a failed run removes only the workspace+lock (previous docs untouched, `Output.cs:60-67`); publish failure with clean rollback restores them (:210-227); failed rollback preserves lock+backups+plan via `RECOVERY_REQUIRED` (:53-54 preserve flag). A live owner's lock is never reclaimed: on Windows `OwnerExited` always returns false (`started` null, :139-140), on Linux guarded by scope hash + starttime (:129-141). Proven by `CodeAnalysisPortTests.Lock_of_an_exited_owner_is_reclaimed` / `Lock_of_a_live_owner_is_busy` (Windows). Windows mapping: `MkdirExclusive` (:319-341) maps 183/80→EEXIST, 267→ENOTDIR, 2/3→ENOENT — matching libuv; error 5 maps to "EPERM" where libuv says EACCES, but both codes sit in the same accept-list at the only call site that branches on them (`Claim`, :76-79) and elsewhere surface only in accepted unclassified text. `Rename` (:292-296) never meets an existing destination on realistic paths (fresh random labels, vacated targets), so .NET's no-replace `Move` ≡ Node's `MOVEFILE_REPLACE_EXISTING` there. `ErrorCode` (:343-349) covers 145/183/80/32/33/2-3 for the ENOENT/ENOTEMPTY/EEXIST filters; on Unix the raw errno (39) isn't mapped, so a non-empty lock at cleanup would warn instead of staying silent — Linux-only, contrived race, accepted umbrella. VERIFIED.

## Q4 — `Check.cs` vs `bin/check.mjs`

Order of checks identical: parse-level usage errors in the same sequence → `--revoke` → `--ir`/`--map` (incl. schema via `sourceReferencesOnly`) → `--compare` existence → root checks → config → facts → schema → language-match → otherLanguages → graph → evaluate → `--accept` → `--update-baseline` → finish. Receipt key order matches (`Ca.Receipt` = `{schemaVersion, status, …extra}`, `Core.cs:31-37`), including conditional `duplicates`/`diagram`/`note`/`adopt` positions, `gate.failing` item order, `investigation` lead/signal `task` appending, `coverage` conditional keys, `countExcludedRoles` ordinal sort. Gate logic (`--fail-on`/`never`, `--new-only` with the no-comparison note, `isOpen`, `since === 'new'`) matches. `--accept`/`--revoke`/`--update-baseline` receipts match including kept/added/dropped. One real divergence: **Finding 1 below** (`Resolve`).

## Q5 — csharp/declared-language (decision 8)

Consistent everywhere the decision requires: `ModuleGraph.cs:20` `NoEagerLanguages` (java/rust/c/cpp + csharp/declared-language) is used identically by `BuildModuleGraph` and `ValidateFacts` (:470); `ImportCycle.cs:26` and `Cycle.cs:25` `Structural` maps give them Java's structural branch under their own display name with Java's tail sentence; `InternalLeak.cs:25` excludes exactly java/c/cpp — same as upstream `internal-leak.mjs:39`, so csharp/declared-language stay enabled there too; `Check.cs:368-369` labels C#/declared-language. No branch treats them unlike Java. VERIFIED.

## Q6 — `Review.SaveBaseline`/`LoadBaseline`

`Review.cs:588-606`: validate → resolve target → `CreateNew` temp → `File.Move(overwrite:true)` → `finally` delete temp. A failed write (disk full, locked target) leaves the old baseline byte-intact; rename replaces atomically; no truncation path exists. `CodeAnalysisReviewTests.Baseline_matches_golden` asserts the written file equals the golden **and** that no `*.next-*` temp remains. VERIFIED.

## Q7 — assumptions and their tests

| Assumption | Test |
|---|---|
| `ParseNode`/`Js.Stringify` ≡ `JSON.parse`/`stringify(v,null,2)+"\n"` | `CodeAnalysisFoundationTests.Upstream_facts_validate_and_keep_their_snapshot_id` asserts `text == Ca.StableJson(facts)` for every golden facts file; Graph/Rules/Overview golden compares. Real. |
| `mergeConfig` keeps base key position | `CodeAnalysisPortTests.Merge_keeps_the_base_key_position` (:68). Real. |
| `uniqueItems` ajv indices/messages | `CodeAnalysisFoundationTests.UniqueItems_reports_ajvs_indices` (:34). Real. |
| snapshotId overwrite is an identity on Node-minted files | same FoundationTests assertion. Real. |
| `fail()` default subject/evidence serialize as `{}` | the `errors/*` goldens replayed with `--json` byte-compare diagnostics (the `subject ?? []` target-types to `JsonObject`). Real. |
| lock reclaim/busy | `CodeAnalysisPortTests.cs:79,93` — Windows only; Linux branch untested (accepted). |
| `RepositoryLocation` ≡ `parseRepositoryRemote` | `CodeAnalysisReviewTests.cs:156`. Real. |
| Windows host for `cmdQuote`/`process.platform` in command strings | none — environmental; goldens were captured on Windows. ASSUMPTION (accepted umbrella). |
| `path.resolve` trailing separator | **none — Finding 1**. |
| adopt + `--language` under `--facts` | no golden — see Q1 #3. ASSUMPTION. |

## Findings

**Finding 1 — BLOCKING.** `Check.cs:71` — `Resolve` applies `Path.TrimEndingDirectorySeparator`, but Node's `path.resolve` *keeps* a trailing separator (`path.resolve('./')` → `cwd + '/'`, `path.resolve('repo/')` → `'…/repo/'`; `Path.GetFullPath` also keeps it, so the trim is the only deviation). Concrete input: `archify code-analysis check ./ --out out` (or any trailing-slash `--baseline`/`--compare`/`--out`). Output differs byte-wise from upstream: receipt `root`/`out`/`baseline` in `--json`, and in **text** output the `gate.adopt` line and the drill-down/task commands embed the untrimmed root/out. Fix: `static string Resolve(string cwd, string path) => Path.GetFullPath(path, cwd);`. VERIFIED (Node resolve semantics + port code; no golden uses a trailing slash, so the replay cannot see it).

**Finding 2 — SHOULD-FIX (test-claim, Q2).** `CodeAnalysisReplayTests.cs:17,78-86,93-101` — the `Reason()` mask rewrites every `"reason": "..."` including inside written baseline documents; the `--facts` strip removes the flag at any position; the snapshot diff ignores deletions. A real difference in a written baseline's reason, a misplaced `--facts` in `gate.adopt`, or a deleted pre-existing output file would pass the suite. Fix: restrict the reason mask to error-receipt stderr/stdout, assert the adopt command's shape before stripping `--facts`, compare the full before∪after file set. VERIFIED.

**Finding 3 — ACCEPTED-RISK.** `Output.cs:319-341` — Windows `MkdirExclusive` labels error 5 "EPERM" where libuv reports "EACCES"; behaviorally identical at every call site (both in `Claim`'s accept-list; elsewhere only inside accepted unclassified text). VERIFIED.

**Finding 4 — ACCEPTED-RISK.** `Js.cs:299` — `LocaleCompare` pins invariant/root collation; upstream `cycle.mjs:63` calls `localeCompare` with the process default locale, so on a non-en ICU host the C/C++ cycle-findings order can differ from upstream. Matches under `en` (the capture aborts otherwise). VERIFIED.

**Finding 5 — ACCEPTED-RISK.** `ModuleGraph.cs:388` — `ToLowerInvariant` vs JS `toLowerCase`, which is context-sensitive for final sigma: a module path ending in `Σ` (e.g. a Greek-named directory) slugs to `…σ-…` upstream but `…ς-…` in the port, changing module ids and every digest/id derived from them. VERIFIED.

BLOCKING: 1, SHOULD-FIX: 1, ACCEPTED-RISK: 3
exit code 0, 14 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-2-implementation-out-20261218-001615
