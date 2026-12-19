# PORT-038 review (round 2, staged change)

Review only: no files changed, no state-changing git commands, no processes or builds started. I read the staged files in the working tree (tree matches index), upstream v3.3.5 at `C:\projects\archify` (commit `9045d283`), the plan, both round-1 documents, the seeds, the skill docs and the test diffs. `tests/fixtures` skipped as instructed; `appsettings.Development.json`/`appsettings.Local.json` never opened.

## Q1 — Round-1 settlement

All twelve decisions are settled as `round-1-plan-decisions.md` states, VERIFIED in code: the `MethodDeclarationErrors` gate now admits C# (`Semantics.cs:308`, `&& model.CSharp == 0`); the plan states check validates and hashes `calls`; the files table is corrected; `lineBreak` uses PyBreak (CR/LF/CRLF) for both languages (`Semantics.cs:404`); `csharp-ambiguous` exists in `CSharpCalls.Bind` with the two-project test `Calls_on_a_type_declared_twice_are_not_guessed`; delegate/accessor limits are in `CSharpCallLimits`; the limitation texts in `Question.cs` and `QUESTION_EDITS` are verbatim identical (compared line by line); the language gates are re-keyed in both (entry gate, `capturedRangeModel`, `bindingCoverage`, navigator `csharp-bodyless-method`, incoming text); `Variants` + `MaxDigestCandidates = 64` are in `Evidence.cs` with case `task/verify-crlf-bom`; `verify-ranges`, `external-verified`, `external-sarif`, `older-capture` exist; refusal texts name the languages and `--base-root`. One caveat — finding 3 below.

## Q2 — TaskRun/AiTask/Evidence/Verification vs upstream

Line-by-line I found **no ordinary-input divergence** in create/verify: argument parsing, error codes, exit codes, receipt shapes, `checkLocation`/`digestMatches` (variants, cap, strict occurrences, moved twins), the per-finding status chain, report binding, `Evaluate`'s matching and checks validation, and `Contexts` laziness all match. `Js.Sort` is a stable V8 TimSort port and `Truthy`/`Str` are JS-faithful, so tie orders and typeof-checks match. The divergences I did find are findings 1, 2 and 4. Excluded as contrived per scope: `raw-facts.json` as a directory in question mode (port silently treats it as no facts, upstream fails `task/input-invalid`); duplicate diagnostic ids (the port's analyzer dedupes with `#n` suffixes, `Evaluate.cs:183`); `digest.lines` arrays of length ≠ 2.

## Q3 — CSharpCalls.cs

**`ToDictionary` cannot throw on an ordinary repository** — VERIFIED by construction: `declarations` is keyed by (file, line, column) and two declarations cannot share a position in one file; `units` is keyed by path with one unit per captured file; `bodies` goes through `DistinctBy` first. No ordinary call gets a wrong target or caller beyond the plan-named limits (single candidate counts as bound; static binding names the declared method; `csharp-ambiguous`/`-unbound`/`-delegate`/`-not-in-source` are all disclosed in `CSharpCallLimits` and `function-analysis.md`). Directly invoked lambdas bind to the delegate's `Invoke` (`MethodKind.DelegateInvoke` → `csharp-delegate`), as decision 7 records; `nameof` is filtered only when Roslyn binds nothing, so a user method named `nameof` is still recorded. Unnamed minor cases → finding 6.

## Q4 — Question.cs truthfulness

No false statement found. Unavailable `calls`/`callers`/`importers` carry `total: null, included: 0, omitted: null` exactly as upstream, and the limitation texts state that empty lists are not a known zero — "not known" is never shown as a real zero. Freshness is exact captured-text equality, consistent within the port because capture and question-read share `SourceText.Decode`; `targetNavigation` verifies captured text and coordinates, not rebinding, and says so. Bodyless interface methods are not in `functions`, so `--function` on one fails honestly with `task/function-unresolved` ("found 0") — same class as upstream's Java model.

## Q5 — `--out`

Finding 5: question mode protects only the entry and `raw-facts.json` (as upstream); create/verify `--out` is unguarded in both port and upstream and can overwrite `findings.json`, the facts or a source file by mistake. Not a port regression, but unnamed in `docs/deviations.md`.

## Q6 — Skill docs

Every command in `function-analysis.md` and the SKILL.md Code Analysis section works as written, and every field name is right (`entry.factsStatus`, `entry.parseErrors`, `calls`/`callers`/`importers`/`imports`, `total`/`included`/`omitted`, `factIndex`, `coverage`, `csharp-*` reasons; `--base-root` named as unavailable). Two uncounted nits: "the `status` beside it" is imprecise (it lives at `targetNavigation.status`/`navigation.status`), and the docs do not mention that `--function` on a bodyless interface method fails with `function-unresolved` — the error text itself recovers.

## Q7 — Tests

No test claims something it does not check. `Question_facts_are_valid`'s "schema and its semantic checks" is accurate (`Schemas.Errors` runs `SchemaValidator` then `Semantics.Errors`, `Schemas.cs:21-24`); `A_call_target_must_be_a_captured_declaration` really exercises Semantics; `Calls_name_the_declaration_they_bind_to` asserts the full record list; the replay masks (`checkedAt`, `task/input-invalid` parser text, `<TASK-USAGE>`) are named in `deviations.md` and the capture-tool comments. Caveat → finding 3.

## Findings

1. **SHOULD-FIX — `Question.cs:147` (`FillGit`): no timeout on the git queries.** Upstream's `questionScope` runs git with `timeout: 2000` and `GIT_OPTIONAL_LOCKS=0`; the port's `GitRunner.Run` has no timeout (its own doc comment says "no timeout") and no `GIT_OPTIONAL_LOCKS=0`. Input: a repository whose git hangs (fsmonitor hook, network drive) — `task --question` hangs indefinitely instead of returning a brief with `git.status` unknown and a reason, as upstream does. Fix: add a timeout to the call (or `GitRunner`) and the env var. VERIFIED (both codebases read). Not covered by any seed.

2. **SHOULD-FIX — `Evidence.cs:26` (`CheckLocation`): NullReferenceException on a schema-valid location without `endLine`.** `(int)loc["endLine"]!.D()` throws when `startLine` is present but `endLine` is absent; the ai-task schema requires only `findingId, file, kind, sha256, excerpt`, so `task --verify` accepts such a task. Input: an exported task with one location's `endLine` removed — port crashes (`internal/unclassified`, exit 2); upstream computes a NaN length and reports the location `changed` (exit 0, or 1 with `--require-valid`). The port's own create never emits this, so it takes a hand-edited or foreign task file. Fix: treat a missing `endLine` as unverifiable or default it to `startLine`. VERIFIED. Not covered by seeds (`verify-outside` nulls `sha256`, not `endLine`).

3. **SHOULD-FIX (minor) — Q1 item 11 / `tools/code-analysis-question-seeds.mjs` `CHANGE_CASES.errors`:** the decisions doc claims `change/errors` covers "duplicate ids", but the steps contain a duplicate `--task` *option* and no duplicate finding id inside `task.findings`, so `Evaluate`'s repeated-id path (`ids.Add` → `wrong-task-findings`) is never replayed. Fix: add a step that duplicates a finding id, or reword the decisions doc. VERIFIED (seeds read); ASSUMPTION about which "duplicate ids" was meant.

4. **ACCEPTED-RISK — `TaskRun.cs:174-175` (`RunQuestion`): entry normalization diverges from upstream and the oracle.** The port rewrites `\` to `/` and strips a leading `./`; upstream and the `QUESTION_EDITS` copy do not. Input: a Windows shell-completed `--entry app\Store.cs` — the port produces the full brief, exit 0; upstream reads the file but matches no captured facts → `factsStatus` unverifiable, exit 1 (or `task/function-unresolved` with `--function`). The port is more correct, but the divergence is unnamed in `docs/deviations.md` and uncovered by seeds. Fix: name it and add a backslash-entry seed. VERIFIED.

5. **ACCEPTED-RISK — `TaskRun.cs:202` (`Write`) and the question-mode guard:** create/verify `--out` is unguarded and can overwrite `findings.json`, `raw-facts.json`, `verification-history.json` or any source file; question mode guards only the entry and `raw-facts.json`. Identical to upstream (`bin/task.mjs` has no guard either), so not a regression, but unnamed in `deviations.md`. Fix: name it, or extend the guard to the analysis directory. VERIFIED.

6. **ACCEPTED-RISK — `CSharpCalls.cs:62` (`Caller`): unnamed caller attributions.** A call inside an attribute argument (`[Attr(Compute())] void M()`) gets `directCaller` = M, though attribute arguments run at reflection time, not when M is called; accessor and lambda-containing field-initializer callers are labeled `kind: "method"`. Rare patterns, absent from the limitation texts. Fix: name them or skip attribute arguments. VERIFIED (code path read); the attribute case not executed.

7. **ACCEPTED-RISK — `CSharpAdapter.cs:107`: call binding runs under `AsParallel` over one shared `CSharpCompilation`** (`GetSemanticModel`/`GetSymbolInfo` concurrently), extending the pre-existing PORT-043 pattern in `Dependencies`. Roslyn does not document these as thread-safe, so a race could in principle yield wrong bindings or exceptions on large repositories. Fix: bind calls sequentially, or record the accepted risk. ASSUMPTION (not executed; no failure observed; pattern pre-existing and previously reviewed).

BLOCKING: 0, SHOULD-FIX: 3, ACCEPTED-RISK: 4
exit code 0, 13 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-2-implementation-out-20261219-172832
