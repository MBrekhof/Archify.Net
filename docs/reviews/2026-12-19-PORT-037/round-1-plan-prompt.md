REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The plan `docs/superpowers/plans/2026-12-19-port037-start-server.md` in `C:\Projects\Archify.Net` (branch `port-037`): a port to .NET of
upstream archify's local Code Analysis server. No code is written yet. Upstream (v3.3.5) is in `C:\projects\archify\archify`:
`modules/code-analysis/bin/{serve,analyze-run}.mjs`, `modules/code-analysis/overlay/page.mjs`, `bin/archify.mjs:201-215`, `bin/finalize.mjs:974-991`
and `:1413-1425`. Upstream's tests of it: `modules/code-analysis/test/{interactive,standalone,external-serve-review}.test.mjs`.

The port's code it builds on: `src/Archify.Net.CodeAnalysis/Page/{Prepare,Verification,Evidence,AiTask,Overlay,Shell}.cs`, `Output.cs`, `Review.cs`,
`TaskRun.cs`, `TaskCommand.cs`; `src/Archify.Net.Cli/{Cli,CliIo}.cs`, `Commands/CodeAnalysisCommand.cs`, `Finalize/Finalize.cs`. Known differences
from upstream: `docs/deviations.md`, "Code Analysis (PORT-040)".

## Scope

What would give a wrong result, a crash, a hang, lost data or a security hole when a developer or a coding agent uses `archify start` on a
C# repository on Windows (and, less important, Linux or macOS). This server is reachable by any page open in the developer's browser, so look
hard at that side. Not wanted: style, naming, praise, contrived cases, features of other cards.

## Questions

1. Does the plan state anything wrong about upstream or about the port's existing code?
2. `HttpListener`: what behaves differently from Node's `http` here and matters (Host header, aborted requests, body limit, exceptions in a
   handler, Ctrl+C, firewall or URL reservations on managed machines, the non-Windows implementation)?
3. Security: which request from a foreign web page, another local user or a DNS-rebinding page gets further than in upstream?
4. Running the analysis on a thread in the server process instead of a child process: which static or shared state in the port
   (`Output.cs`, caches, working directory, the output lock that names this process as its owner) makes a second run, or a run during a
   request, go wrong?
5. The offer after finalize: is the wording of `skill/archify/references/delivery-contract.md` true for the port, and can the offer break a
   passing finalize, slow it down, or mislead in a repository that is only partly C#?
6. Which important case is missing under "Check"?

## Finding format

Each finding: severity BLOCKING (the plan as written gives a wrong main result or an exploitable hole) / SHOULD-FIX / ACCEPTED-RISK; the plan
section; the concrete situation that goes wrong; a fix; VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
