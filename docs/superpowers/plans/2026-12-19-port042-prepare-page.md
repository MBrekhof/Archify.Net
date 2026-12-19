# PORT-042 (Code Analysis C3): `prepare` and the analysis page

Card CARD-3607, branch `code-analysis`. Chain plan: `2026-12-17-port017-code-analysis.md` (C3 row and cross-cutting rules).
Upstream: `C:\projects\archify\archify\modules\code-analysis` at `v3.3.5`, "M" below.

**Goal:** `archify code-analysis prepare <repo-root> --facts <raw-facts.json> --out <dir> [--ir <architecture.json>] [--locale en|zh-CN]
[--language …] [--config file] [--map file] [--baseline file] [--quality standard|showcase]` writes upstream's
`<out>/analysis/` (raw-facts, module-graph, findings, review, overview, view-context, verification-owner,
verification-history, `repo.analysis.html`), keeps the run before in `<out>/analysis.previous/`, with `--ir` also
`<out>/architecture.html`, and prints upstream's receipt.

## What exists already (reused, not rebuilt)

`Alignment` (inject.mjs `alignDiagram`, without `indicators` and `reviewTarget`), `Overview`, `Review`, `Evaluate`,
`ModuleGraph`, `Output` (lock, `PublishAnalysisMoves`, `OutputEntry`), `Config`, `Schemas` (with `ai-task`), `SourceText`,
`TaskCommand`, Core's `GitRunner`, Cli's `DeliverCommand`.

## Files

| File | Ports |
|---|---|
| `Page/Prepare.cs` | `bin/prepare.mjs`, `bin/serve.mjs` `parseArgs`, `prepareAnalysisSession`, `createAnalysisSession`, `runSessionAnalysis` (non-PR part), `overlay/page.mjs` `analyzeRepository`, `overlayHtml` |
| `Page/Overlay.cs` | `overlay/inject.mjs` `buildOverlay`, `collectSnippets`, `scriptSafeJson`; `overlay/client-assets.mjs` |
| `Alignment.cs` (changed) | `indicators` and `reviewTarget`, now that the page needs them; `check` serialises neither, so its outputs stay |
| `Page/Atlas.cs` | `overlay/atlas.mjs` |
| `Page/AiTask.cs` | `lib/task.mjs` `buildTaskPayloads`, `renderTaskMarkdown`; `lib/task-id.mjs`; `lib/module-summary.mjs` |
| `Page/Verification.cs` | `lib/verification-context.mjs`, `lib/verification-history.mjs` (without `matchingPreviousPullRequest`) |
| `Page/SourceChanges.cs` | `overlay/source-changes.mjs` |
| `Page/Shell.cs` | `overlay/standalone.mjs`, `overlay/architecture-handoff.mjs`, `overlay/i18n.mjs` functions |
| `Cli/Commands/CodeAnalysisCommand.cs` (changed) | `prepare` dispatch, its help line, the error receipt (`analysis/prepare-failed`, exit 2) |

`lib/evidence.mjs` `verifyTask`, `lib/explain.mjs`, `lib/question-*`, `renderAnalysisSnapshot` and `lib/verification.mjs` on the
host side are not needed: they serve `/task`, `/review`, `task` and `verify-change` (PORT-037, PORT-038).

## Upstream copy (`tools/capture-code-analysis-fixtures.mjs`)

- Verbatim: `overlay/client/{atlas,atlas3d,overlay,entry}.css`, `{atlas,atlas3d,overlay,verification}.js`,
  `overlay/vendor/three.min.js`, `THREE-LICENSE.txt`. `drift.*` is not copied (PORT-039).
- Extracted: `overlay/messages.zh-CN.json` (`messagesFor('zh-CN')`), and `overlay/prelude.js`, the three assignments inject.mjs
  builds with `Function.prototype.toString` (translator, task id, verification evaluator).
- Recorded text edits to `overlay.js`, for the port's own languages: the name `C#` and the language's own id in `LANGS`, and the two
  `=== 'java'` wordings (source dependency, dependency record) also for `csharp` and declared languages. Each edit asserts that its
  anchor occurs once.
- three.js is MIT: its licence goes into the port's notices (PORT-034 mechanism).

## Decisions

1. **In process** (chain plan): no worker and no second `archify` process. `deliver` runs through `DeliverCommand.Run` with its own
   writers; a refused diagram gives upstream's message with `archify validate …` in place of `node <cli> validate …`.
2. **`resume.command`** is `archify start …` with upstream's options (chain plan), although `start` comes with PORT-037. Without
   `--facts` in it, because `start` has no such option yet; PORT-037 settles that.
3. **`--pr`, `--repository`, `--scope`, `--base`, `--head`:** upstream's argument checks run first, then a refusal
   `cli/not-ported` naming PORT-019 (PR) or PORT-039 (pinned commits).
4. **`--facts`** is the only source of facts, as in `check` (same function, same diagnostics).
5. **Anonymous function expressions in TS facts** stay unnamed in Atlas (chain plan): the last field of such a function row is
   `false`.
6. **`verification-owner.json`**: the identity hashes the real path and the creation time. Upstream adds device and inode; they guard
   the same thing (another repository placed at the same path). Both keep upstream's rule that a directory younger than one
   second gets no identity.
7. **`repo.analysis.html` and its JSON siblings are written straight into the staging directory.** Upstream's temporary file and
   rename protect the server's in-place update (PORT-037).
8. **C# and declared languages take Java's branches** in the task texts and in the structural-cycle indicator, with their own name.
9. **`declared-*` call resolutions move to PORT-038.** PORT-041 had moved them here, but nothing in `prepare` reads `calls`;
   the first reader is the `task --question` mode.

## Oracle

`prepare` cases in the capture tool, replayed by `CodeAnalysisReplayTests` through `Cli.Run`:

- Trees: `py-basic`, `py-tasks`, `java-basic`, `ts-basic`, `py-rules`, `ext` (with an imported report).
- Cases: standalone; `--locale zh-CN`; a second run after an edit (`analysis.previous`, history, comparison); a third run; baseline
  with an accepted finding; `--ir` with and without `--map`; `--ir --locale zh-CN`; a git tree with added, modified, deleted and
  untracked files (source markers); usage errors; a refused diagram; `--ir` file missing; busy output.
- **Pages are stored without their constant parts.** The capture replaces the delivered page around the injection, and each client
  asset, by a token; the C# test does the same with the port's own copies. `architecture.html` is compared by SHA-256 of the text.
- Masked: `.analysis-input-<hex>.json`, the owner identity (compared as "64 hex digits or null"), the delivery receipt's random id and
  times as the existing deliver goldens mask them.
- The C# test sets the tree's creation time back; the capture waits 1.1 s, so both sides get an identity.
- Existing goldens must not change when the tool runs again.

A Playwright check opens a standalone and an `--ir` page in light and dark, and looks at screenshots: no console errors, the workbench
opens, Atlas draws.

## Order

1. Capture tool: copies, extraction, `prepare` cases. 2. `Shell`, `SourceChanges`, `Verification`. 3. `AiTask`. 4. `Atlas`.
5. `Alignment` additions, `Overlay`. 6. `Prepare`, the command. 7. Replay green, browser check, docs (README, `docs/deviations.md`,
`upstream/UPSTREAM.md`, notices, showcase pages rendered again), review round 2, commit.
