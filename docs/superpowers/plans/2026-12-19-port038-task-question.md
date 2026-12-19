# PORT-038: `code-analysis task`, `task --question`, `verify-change` and C# call data

Card CARD-3602, branch `port-038`. Chain plan: `2026-12-17-port017-code-analysis.md`. Upstream v3.3.5, `modules/code-analysis/`:
`bin/{task,verify-change}.mjs`, `lib/{task,evidence,explain,question-calls,question-incoming,snapshot,verification}.mjs`.

**Goal:** the command the analysis page and the `check` report already print (`archify code-analysis task <dir> --finding <id>`)
works, an agent can check whether a task's cited code is still there, and a question about a C# function starts from its callers,
its calls and its dependencies.

## Files

| File | What |
|---|---|
| `Page/AiTask.cs` (changed) | `Create`: several finding ids, `--command` entries, the snapshot check of a saved run; `Payloads` keeps its path |
| `Page/Evidence.cs` (new) | `lib/evidence.mjs`: `checkLocation`, `digestMatches`, `verifyTask` |
| `Page/Verification.cs` (changed) | `evaluateVerification` (`lib/verification.mjs`) and reading the history for `verify-change` |
| `Question.cs` (new) | `lib/explain.mjs`, `lib/question-calls.mjs`, `lib/question-incoming.mjs` for facts of `csharp` and of declared languages |
| `TaskRun.cs` (new) | `bin/task.mjs` and `bin/verify-change.mjs`: arguments, files, receipts |
| `Core.cs` (changed) | `AssertFactsMatch`: `assertFactsMatch` of `lib/snapshot.mjs`, always with the snapshot id required |
| `Extract/CSharpAdapter.cs`, `Extract/CSharpFunctions.cs` (changed) | `calls`, `methodDeclarations`, `callModel`, `adapterRevision` 2 |
| `Semantics.cs`, `Schemas.cs` (changed) | the call models of the two languages; their line policy is CR, LF, CRLF (`lineBreak`); `MethodDeclarationErrors` admits the C# model, or `check` would refuse its own facts |
| `tools/code-analysis-schema-patch.json` (changed) | the resolutions and reasons below |
| `src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs` (changed) | dispatch of `task` and `verify-change` |
| `skill/archify/references/function-analysis.md` (new) | the workflow a question leads into, after upstream's `docs/FUNCTION-ANALYSIS.md` |

All under `src/Archify.Net.CodeAnalysis/` unless another folder is named.

## Call data

`callModel` is `csharp-source-v1`. One record per method invocation in a file without parse errors, with upstream's
coordinates (UTF-16 columns, end-exclusive). `nameof`, constructors, operators, property accessors and method groups are no records, as in
upstream's Java model.

- **`csharp-source-method`:** the statically bound method (extension, local, generic, partial: the part with the body) has a function
  record; `target` is its name and start, always with `file`.
- **`csharp-bodyless-method`:** it is an interface, abstract, extern or unimplemented partial method. `target` is in
  `methodDeclarations`, which the adapter now fills for every such method. No implementation is guessed.
- **`unresolved`** with a reason: `csharp-not-in-source` (bound, declared outside the tree), `csharp-delegate` (a delegate or function
  pointer), `csharp-unbound` (Roslyn binds nothing, for example on a NuGet type), `csharp-ambiguous` (several declarations fit: overloads
  with an argument of unknown type, or the same type in two projects, which share the one compilation).
- A single overload candidate counts as bound, as for `imports`.
- `directCaller` names the innermost recorded function around the call (`method`, or `local-function`).

No rule of `check` uses calls, but `check` validates every record and the snapshot id covers them.

For a declared language (its producer writes these): `declared-calls-v1`, resolutions `declared-target` and `declared-background-target`
(a file can be one function), reasons `declared-dynamic-target` and `declared-target-not-captured`.

The semantic checks treat both like upstream's other captured-range models: exact function ranges, and a target must be a captured
definition start, or a captured method declaration for `csharp-bodyless-method`.

## `task`

- Create and verify as upstream, byte for byte, for every language `--facts` can carry.
- `--question` accepts `csharp` (`.cs`, also without an analysis directory: then facts are `unverifiable` and the exit code is 1, as
  upstream for JS/TS) and declared languages (a captured file). Saved facts of other languages are refused with `task/entry-invalid`.
- The JSON keeps upstream's shape. The limitation texts are written for the two languages. They must
  say: constructors, operators and accessors are not recorded; a binding is static, so a virtual call names the declared method; an
  interface target lists no implementations; calls on NuGet types can stay unresolved; `csharp-not-in-source` means outside the captured
  files; imports are listed once per type.
- The usage text and the skill reference name the two languages and the missing `--base-root`.
- **Imports are condensed for C#:** the facts hold one record per type and line; the brief lists each type once, at its first line.
- `workflow` is `references/function-analysis.md`, the way receipts already name skill references.

`verify-change` as upstream, without the pull-request branch (PORT-019).

## Decided without asking

1. **`--base-root` is not ported.** It is a second analysis (525 lines) that pairs definitions across two checkouts; `git diff` plus
   `--question` on each side gives an agent the same start. `--base-root` and `--config` are refused with `cli/not-ported` and a card
   in Backlog. `--context` (C/C++) is an invalid option.
2. **Question mode reads the port's two languages only.** Upstream's other call models are a few hundred lines of version tables, and
   who has those facts has upstream.
3. **Interface calls end at the interface.** Listing implementations would be a guess about runtime dispatch; the page of callers of an
   interface method is reached by asking about the interface's file.

## Check

- **Replays:** new group `task` in the capture tool: create (one and several findings, module summary, duplicate ids, `--command`, `--out`,
  JSON and Markdown, review state, external finding), verify (valid, moved, changed, missing, unverifiable, BOM, CRLF), every usage and input
  error, `verify-change` (receipt, template, checks, each error). `checkedAt` is masked.
- **Questions have an oracle too:** the capture's temporary copy of upstream gets a short list of text edits that admit the two
  languages (as `CLIENT_EDITS` does for the page); hand-built facts for a small C# tree and a small tree of a declared language then go through
  upstream's own code. Covered: function and file entry, callers, importers, interface target, changed target, changed origin, more than 40
  records, unknown function, ambiguous name, no facts, git scope.
- **C# calls by hand:** each resolution and reason once, in `CodeAnalysisCSharpTests`; the facts pass the schema and its checks.
- **Cross-check:** callers of some methods of this repository against mcpRoslyn's `find_callers`; time and facts size on the large
  repositories before and after.

## Order

1. Schema, semantics, adapter. 2. `task` create and verify. 3. `verify-change`. 4. Question. 5. Cross-check, docs, skill, review, commit.
