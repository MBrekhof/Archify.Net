REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The staged change in `C:\Projects\Archify.Net` (branch `code-analysis`; `git diff --cached`): PORT-043, a C# language adapter (Roslyn) for
the port of upstream archify's Code Analysis. New: `src/Archify.Net.CodeAnalysis/Extract/CSharpAdapter.cs`, `CSharpFunctions.cs`,
`tests/Archify.Net.Cli.Tests/CodeAnalysisCSharpTests.cs`. Changed: `Check.cs` (`ExtractFacts`), `Rules/InternalLeak.cs`, usage texts, docs.

Plan: `docs/superpowers/plans/2026-12-19-port043-csharp-adapter.md`. Round 1 and how it was settled:
`docs/reviews/2026-12-19-PORT-043/round-1-plan-out.md` and `round-1-plan-decisions.md`. Where the decisions differ from the plan, the decisions
win. Upstream's model is its Java adapter: `C:\projects\archify\archify\modules\code-analysis\extract\java\` and `extract/shared/`.

## Scope

Wrong or missing facts, a crash, or a refusal on an ordinary C# repository (several projects, partial classes, generated code, tests, NuGet
packages, ASP.NET Core, XAF, EF Core migrations), and regressions for the `--facts` route. Not wanted: style, naming, praise, contrived
sources, features of later cards, and the limits the decisions and `docs/deviations.md` already name.

## Questions

1. Round 1's findings: is each settled as `round-1-plan-decisions.md` says?
2. `Dependencies`: which ordinary reference gives a wrong `to`, a false edge, or is lost without being named as a limit? (Primary constructors,
   records, enums, delegates, nested types, generic constraints, `typeof`, `is`/`as`/patterns, static members, `cref`, tuples, collection
   expressions, attributes with and without the suffix, extension methods, partial types across a generated file.)
3. `CSharpFunctions`: which ordinary member is missing, counted twice, or has a wrong name, range, complexity or nesting?
4. Can the line and column arithmetic disagree with `SourceRange.RangeText` (BOM, CRLF, a lone CR, U+2028 in a string)?
5. Files that cannot be read, change during the run, are symbolic links, or lie in a repository without git: is the outcome a clear
   diagnostic or correct facts?
6. `ExtractFacts`: did anything change for a run with `--facts`? Is the message right for a tree without C#, and for `--language ts`?
7. Is anything nondeterministic (parallel loops, hash sets) that could reorder the output between two runs?
8. Do the tests claim something they do not check?

## Finding format

Each finding: severity BLOCKING (wrong main result, crash or refusal on an ordinary repository) / SHOULD-FIX / ACCEPTED-RISK; file and line;
the concrete C# input that goes wrong; a fix; VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
