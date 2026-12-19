# PORT-037: `archify start` and `code-analysis serve`

Card CARD-3601, branch `port-037`. Chain plan: `2026-12-17-port017-code-analysis.md`. Upstream v3.3.5: `bin/archify.mjs:201-215`,
`modules/code-analysis/bin/{serve,analyze-run}.mjs`, `overlay/page.mjs`, `bin/finalize.mjs:974-991, 1413-1425`.

**Goal:** `archify start <repo-root>` opens the analysis as a live page on 127.0.0.1: analyze, re-analyze after an edit, get a task checked
against the working tree, accept or revoke a finding. The command that every analysis page already prints (`archify start …`) works, and a
passing `finalize architecture` offers it again.

## Files

| File | What |
|---|---|
| `Page/Serve.cs` (new) | `startAnalysisView`: session, HTTP routes `/`, `/analyze`, `/task`, `/review`; returns url, token, delivered, baseline, out |
| `Page/Prepare.cs` (changed) | split into session (`prepareAnalysisSession`) and run (`runSessionAnalysis`); `prepare` calls both, unchanged |
| `Page/Snapshot.cs` (new) | `assertViewContextMatches`, `renderAnalysisSnapshot`, `writeAnalysisView` of `overlay/page.mjs` |
| `TaskCommand.cs` (changed) | the resume command carries `--facts <path>` after the root when it was given, like the adopt command |
| `src/Archify.Net.Cli/Commands/StartCommand.cs` (new), `CodeAnalysisCommand.cs`, `Cli.cs` (changed) | `start`, `code-analysis serve`, usage lines |
| `src/Archify.Net.Cli/Finalize/Finalize.cs`, `Commands/FinalizeCommand.cs` (changed) | `codeAnalysisOffer` in receipt and summary, and its text line |
| `upstream/modules/code-analysis/overlay/{serve-client,translator}.js` (new) | `client` and `createTranslator`, extracted verbatim by the capture tool |
| `skill/archify/SKILL.md`, README, `docs/` | the command, the offer, what stays different |

The first three are under `src/Archify.Net.CodeAnalysis/`.

## Server

- **`HttpListener` on `http://127.0.0.1:<free port>/`**, no ASP.NET Core: the global tool would then need the ASP.NET runtime on every
  machine. Tried without admin rights on Windows 11: it starts, and the port is refused on the network address. The free port comes from a
  `TcpListener` on port 0; when another program takes it in between, the next try gets a new one (5 tries).
- **Guards as upstream:** the `Host` header must be the own address, else 403; a POST needs `Origin` equal to the own address and the
  `X-Analysis-Token` of this start (48 hex digits from a secure generator), else 403; 16 KB body limit, counted in bytes; no path ever comes
  from a request; every response has `no-store` and `nosniff`.
- **Analysis on a thread, not in a child process.** Upstream needs the process because Node has one event loop. The lock on the output
  directory, the fresh stage directory and the publish are the ones `prepare` already uses. Requests that arrive during a run share it. A
  failed run leaves the last good page, in memory and on disk.
- **State:** `pending`, `result` and `reviewing` under one lock; a task or review during a run is refused with 409.
- **Facts:** a C# tree is read again on each analysis. With `--facts` the file is read again, so re-analysis shows what the facts file says
  then; `/task` compares with the working tree in both cases.
- **`--pr`, `--base`, `--head`:** refused as in `prepare` (PORT-019, PORT-039).
- **The process runs until Ctrl+C**, like upstream. No browser is opened.

`start` without `--out` writes to a new temporary directory `archify-<hash>-…`, as upstream.

## Offer after finalize

A passing `finalize architecture` with `--repo-root` carries `codeAnalysisOffer` when a bounded scan (8,192 entries, the default `exclude`)
finds a `.cs` file. Upstream scans for its own languages; the port cannot analyze those without facts, so it does not offer them.
`start.argv` is `["archify", "start", <root>, "--ir", <candidate>, "--quality", <quality>]`, `dependencies` is always `installed`. The skill's
delivery contract already describes the offer; `SKILL.md` drops the sentence that tells agents to ignore it.

## Decided without asking

1. **`HttpListener` instead of ASP.NET Core**, for the reason above.
2. **No child process.** A run that dies from lack of memory takes the server with it; the saved analysis stays.
3. **The offer is back**, for C# repositories only. It was left out only because `start` did not exist (PORT-029 decision 2).

## Check

- **Replays, group `serve`:** the capture tool starts upstream's `startAnalysisView` and records a list of requests: status, content type,
  body, written files; token and address are masked. Cases after upstream's own tests: without a diagram (page, analyze, cached result, task,
  accept, revoke, edit and re-analyze), with a diagram (page, missing config then fixed, changed and removed IR), every refusal (403, 404, 409,
  413, 400, 422), stale `expected`, damaged `view-context.json`, zh-CN page, argument errors.
- **By hand:** concurrent analyze requests give one run; `start` through `Cli.Run` prints the address and creates the temporary directory; the
  finalize offer with and without `.cs` files.
- **Browser:** the live page in Chromium, dark and light: analyze, open a finding, copy its task, accept it, re-analyze after an edit.
  Screenshots inspected.
- **Real run:** `start` on this repository and on XafHeadless.

## Order

1. Split `Prepare`, snapshot. 2. Server. 3. Commands, usage. 4. Capture and replays. 5. Offer. 6. Browser, docs, skill, review, commit.
