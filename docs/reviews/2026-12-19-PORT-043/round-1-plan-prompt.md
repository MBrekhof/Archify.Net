REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The plan `docs/superpowers/plans/2026-12-19-port043-csharp-adapter.md` in `C:\Projects\Archify.Net`, branch `code-analysis`: a C#
language adapter (Roslyn) for the port of upstream archify's Code Analysis. No code exists yet. The working tree holds another
card's staged change (PORT-042, the analysis page); read it as existing code, do not review it.

Read, as far as the plan's claims need it:
- the chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md`;
- the port: `src/Archify.Net.CodeAnalysis/` (`Check.cs` `ExtractFacts`, `SourceInventory.cs`, `ModuleGraph.cs`, `Semantics.cs`,
  `Schemas.cs`, `Evaluate.cs`, `Rules/`, `Page/Atlas.cs`, `Page/AiTask.cs`);
- the schema `upstream/modules/code-analysis/schemas/raw-facts.schema.json`;
- upstream's model, `C:\projects\archify\archify\modules\code-analysis\extract\java\{index,parse,imports,functions}.mjs` and
  `extract/shared/{files,git}.mjs` at tag `v3.3.5`.

## Scope

Whether the plan, built as written, gives facts that are wrong or misleading for an ordinary C# repository (several projects, partial
classes, generated code, tests, NuGet packages, ASP.NET or XAF), is refused by the port's own schema or semantic checks, or breaks an
existing caller. Not wanted: style, naming, praise, contrived sources, features of later cards (`task`, `start`, drift).

## Questions

1. Which claims about existing code are wrong? (`ExtractFacts` is the only door; `ModuleGraph`, the rules, `Alignment` and the page
   need no change; `calls` is read by nothing in `check` and `prepare`; `configDigest` is unaffected.)
2. Will the semantic checks in `Semantics.cs` accept these records: functions without `definition`, local functions, accessors,
   top-level statements, two functions on one line, imports with `resolved: false`, files in `parse_errors`?
3. Which Roslyn behaviour does the plan rely on that is not as stated? (`GetSymbolInfo` on names in `new T()`, attributes, aliases,
   `nameof`, generic names, extension methods with unresolved receiver or argument types, duplicate type declarations, global usings of
   one project applying to all.)
4. Multi-project repositories in one compilation: which ordinary case gives a false edge, a false cycle or a lost dependency?
5. Is there a role, include or exclude case that makes the result misleading by default (tests counted as source, generated files
   dominating concentration, a solution in a `build` or `dist` folder)?
6. Is there something a C# team would expect from the first version and that the plan neither does nor names as left out?

## Finding format

Each finding: severity BLOCKING (the facts would be refused, or the main result would be wrong on an ordinary repository) /
SHOULD-FIX / ACCEPTED-RISK; the plan section; the concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it)
or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
