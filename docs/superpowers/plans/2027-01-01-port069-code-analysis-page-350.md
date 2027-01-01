# PORT-069 (C20): the Code Analysis page, the live server and zh-TW at v3.5.0

Card: PORT-069 (CARD-3812). Chain plan: `2026-12-31-port049-upstream-350.md`, decisions 1 to 9 and "Security items". Branch `repin-350`, after PORT-068.

**Goal:** `prepare`, `serve` and `start` give what upstream v3.5.0 gives for the same facts file. After this card no Code Analysis test is red.

## What changes

Upstream paths are below `archify/modules/code-analysis/`, port paths below `src/Archify.Net.CodeAnalysis/`. The client files of the page came with PORT-068.

| # | Upstream | Port | What |
|---|---|---|---|
| 1 | `overlay/i18n.mjs`, `i18n-zh-tw.mjs` | `Page/Shell.cs` `Translator`, capture tool | `zh-TW`: a second table, `messages.zh-TW.json`, extracted like the first. A diagram's locale may be `zh-TW`, `zh-Hant`, `zh-HK`, `zh-MO` or `zh-Hant-TW/HK/MO`, in any case; `zh-cn` in any case too |
| 2 | `bin/analysis-session.mjs`, `bin/prepare.mjs` | `Page/Prepare.cs` | usage texts (`zh-TW`, `kotlin`, `--scope` inside both forms), the two changed refusals (`--locale`, `--scope`) |
| 3 | `overlay/inject.mjs` `collectSnippets`, `lib/output.mjs`, `overlay/page.mjs` | `Page/Overlay.cs`, `Output.cs`, `Page/Snapshot.cs`, `Page/Prepare.cs` | the live server only: when the captured sources need more than 8 MiB in the page, every source goes to `analysis/source-snippets/<sha256>.json` and the page carries its id |
| 4 | `bin/serve.mjs` | `Page/Serve.cs` | `POST /source/<id>` returns such a source, from this run or the one before, with the page's token |
| 5 | `bin/serve.mjs` `injectAnalysisClient` | `Page/Serve.cs` | the start script goes before the **last** `</body>` (security item); a page without one gets it at the end |
| 6 | `bin/cli/dispatch.mjs` `start` | `Commands/CodeAnalysisCommand.cs` | a `start` that fails removes the temporary folder it made (security item) |
| 7 | `bin/analyze-run.mjs`, `runWorker` | `Page/Prepare.cs` | `internal/unclassified` says in `evidence.stage` where the run stopped: `prepare`, `extract`, `facts`, `graph`, `evaluate`, `overlay` or `write` |

Not ported, because the code it changes is not in the port: everything about pull requests and pinned commits, `driftResolutionInputs`, `client/drift.js`, the
worker process (`analysis/worker-exited`, `analysis/worker-heap-limit`) and the JavaScript string limit (`analysis/string-limit`). `atlas-view.mjs`, `atlas-2d.mjs` and
`client-assets.mjs` only moved code. The 400 for a URL that Node cannot parse: such a request crashed upstream's server; the port compares text and answers 404.

## Points to get right

- **The budget** is the length of the sources as they stand in the page: `ScriptSafeJson` of the whole `snippets` object, at most 8 × 1024 × 1024 UTF-16 units.
  Upstream counts it by hand to save a copy; the port adds up the serialized text per file and stops once the limit is passed. Once it is passed, the sources already collected move out as well. `changes` is part of a source.
- **The id** is the SHA-256 of `JSON.stringify(snippet)`, without the page's extra escapes, and the file holds exactly those bytes. Before a read the folder and the file are
  checked with `OutputEntry` (a link is refused), and the bytes must have the id as their hash.
- **Who may read:** the same checks as for the other requests, in the same order: host, method and path, origin and token. The id is 64 hex digits, so no other path can be named.
- **The lock:** a read takes the output lock, like a task. While an analysis runs it answers 409 and the page tries again.
- **A review** (`Snapshot.Render`) writes its sources into the folder of the current run.
- **`prepare` never defers:** its page works from disk, without a server.
- On Linux and macOS the folder has mode 0700 and a file 0600.
- **The temporary folder** goes only when the server did not start, and only when `start` made it. If it cannot be removed, one line says so; the exit code stays.

## Decisions

1. **No fixture for a large page.** The recorded files would hold megabytes of source several times. A C# test does what upstream's own test does (`interactive.test.mjs`),
   and a one-time comparison with Node checks the limit: one unit below, at and above 8 MiB.
2. `named()` in `CLIENT_EDITS` also works for the zh-TW texts: every one of them keeps the word Java. A test of the capture tool's output is not needed: the two
   structural texts are checked in the browser test of PORT-048 by language, and the replacement is the same.

## Seeds

- `prepare/zh-tw` (standalone, `--locale zh-TW`), `prepare/ir-zh-hant` (the locale in the diagram);
- `serve/zh-tw`: the start page, an analysis, an accepted finding;
- `serve/guards`: `/source/` with a wrong id, a wrong method, no token, and a right id that does not exist.

## Tests that fail first

- a page whose text has an earlier `</body>`: the script is before the last one;
- `start` with a refused option leaves no `archify-<hash>-*` folder in the temporary directory;
- a large C# repository on the live server: the page is small, the source comes with the token, 403 without it, 404 for another id, 409 while the output is in use, the
  old text stays readable after an edit and a new run, a failed run changes nothing;
- the same page in Chromium: opening a finding shows its source.

## Steps

- [x] 1. Plan round (Gemini).
- [x] 2. Capture tool: `messages.zh-TW.json`, asset token, seeds.
- [x] 3. Rows 1, 2, 7; rows 3 to 6 with their tests.
- [x] 4. Compare with Node at the limit of the budget.
- [x] 5. Capture twice, identical.
- [x] 6. Full suite against `g1`: 3 known red rows (MCP, PORT-070). Browser tests of the live page and the analysis page.
- [x] 7. Implementation round (Gemini), docs (`deviations.md`, README), handoff, commit, push.
