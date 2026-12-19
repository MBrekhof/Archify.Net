REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The plan `docs/superpowers/plans/2026-12-19-port038-task-question.md` in `C:\Projects\Archify.Net`, branch `port-038`: the port of
upstream archify's `code-analysis task`, `task --question` and `verify-change`, plus call data from the port's own C# adapter. Code
for it may appear in the working tree while you read; review the plan, not that code.

Read, as far as the plan's claims need it:
- the port: `src/Archify.Net.CodeAnalysis/` (`Page/AiTask.cs`, `Page/Verification.cs`, `External/SourceText.cs`, `Semantics.cs`,
  `Schemas.cs`, `Extract/CSharpAdapter.cs`, `Extract/CSharpFunctions.cs`) and `upstream/modules/code-analysis/schemas/raw-facts.schema.json`;
- upstream at tag `v3.3.5`, `C:\projects\archify\archify\modules\code-analysis\`: `bin/{task,verify-change}.mjs`,
  `lib/{task,evidence,explain,question-calls,question-incoming,snapshot,verification,verification-history}.mjs`.

## Scope

Whether the plan, built as written, gives an agent wrong or misleading information for an ordinary C# repository, breaks an existing
caller, or leaves out something `task` needs. Not wanted: style, naming, praise, contrived input, features of later cards.

## Questions

1. Which claims about existing code are wrong? (Nothing in `check` or `prepare` reads `calls`; the schema patch can express the new
   resolutions; the semantic checks need only the changes named.)
2. C# calls: which ordinary invocation is bound to a wrong target, or counted as unresolved with a misleading reason? (Interface and
   virtual calls, extension methods, partial methods, generics, local functions, `base.M()`, conditional access, delegates, `dynamic`,
   calls with arguments of unresolved NuGet types, the same type in two projects.)
3. Condensed imports and calls that end at the interface: does the brief say enough for the agent to notice what is left out?
4. Evidence check and `verify-change`: which upstream behaviour on realistic input (CRLF, BOM, moved code, deleted file, duplicate
   findings, external findings) is easy to lose in a port of these files, and is it covered by the cases listed?
5. Is leaving out `--base-root` and the other languages' questions stated where a user meets it?

## Finding format

Each finding: severity BLOCKING (wrong main result on an ordinary repository, or the plan cannot be built as written) / SHOULD-FIX /
ACCEPTED-RISK; the plan section; the concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
