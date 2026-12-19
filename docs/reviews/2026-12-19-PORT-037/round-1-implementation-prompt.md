REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The staged diff (`git diff --cached`) in `C:\Projects\Archify.Net`, branch `port-037`: upstream archify's live Code Analysis page ported to .NET.
Plan: `docs/superpowers/plans/2026-12-19-port037-start-server.md`; settled findings of the plan round: `docs/reviews/2026-12-19-PORT-037/round-1-plan-decisions.md`.
Upstream (v3.3.5) in `C:\projects\archify\archify`: `modules/code-analysis/bin/{serve,analyze-run}.mjs`, `modules/code-analysis/overlay/page.mjs`,
`bin/archify.mjs:201-215`, `bin/finalize.mjs:974-991, 1413-1425`.

Read first: `src/Archify.Net.CodeAnalysis/Page/{Serve,Snapshot,Prepare}.cs`, `src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs`,
`src/Archify.Net.Cli/Finalize/Finalize.cs` (the offer), `Extract/CSharpAdapter.cs` (`HasDefaultSources`), `skill/archify/SKILL.md`.
The JSON under `tests/fixtures/` was recorded from upstream's own server and is large: skip it. These 100 requests, the browser test and
all other tests pass.

## Scope

What gives a wrong result, a crash, a hang, lost data or a security hole when a developer or a coding agent uses `archify start` on a C#
repository on Windows. Any page open in the developer's browser can send requests to this server. Not wanted: style, naming, praise,
contrived cases, accepted risks of round 1, features of other cards.

## Questions

1. `Serve.cs`: is there an order of concurrent requests (analyze, refresh, task, review, a closed browser tab) that hangs, loses a baseline
   entry, returns a page of another state, or leaves `pending` or `reviewing` set?
2. Security: does any request get further than in upstream? Does anything written to the page or a response allow script injection?
3. `Prepare.cs` was split: does `prepare` still behave as before on every path (lock release, errors, published files)?
4. The offer: can it change the result, exit code or speed of a passing finalize, or offer a command that fails?
5. Are the texts in `SKILL.md`, `README.md` and `docs/deviations.md` true, and can an agent follow them?
6. Which realistic behaviour do the tests not cover?

## Finding format

Each finding: severity BLOCKING / SHOULD-FIX / ACCEPTED-RISK; file and line; the concrete input or order of events that goes wrong; a fix;
VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
