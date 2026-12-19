REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The plan `docs/superpowers/plans/2026-12-19-port048-declared-languages.md` in `C:\Projects\Archify.Net`, branch `port-048` (cut from
`master` `332cb6e`): one rule for every language a facts file declares, instead of a branch per named extra language. Code for it may
appear in the working tree while you read; review the plan, not that code.

**Do not write the id of the extra language that the tree has today next to `csharp`.** Call it "the old extra language".

Read, as far as the plan's claims need it:
- the port: `src/Archify.Net.CodeAnalysis/` (`Semantics.cs`, `Question.cs`, `Alignment.cs`, `Check.cs`, `ModuleGraph.cs`,
  `TaskRun.cs`, `TaskCommand.cs`, `SourceInventory.cs`, `Schemas.cs`, `Evaluate.cs`, `Review.cs`, `Page/*.cs`, `Rules/*.cs`),
  `upstream/modules/code-analysis/schemas/raw-facts.schema.json`, `upstream/modules/code-analysis/overlay/client/overlay.js`;
- the capture tooling: `tools/code-analysis-schema-patch.json`, `tools/capture-code-analysis-fixtures.mjs`,
  `tools/code-analysis-question-seeds.mjs`.

No earlier rounds on this card; there is no assumption register for this repository.

## Accepted, do not report (unless this change makes it worse; then say how)

- Duplicate code (PORT-045), rare input (PORT-046), `task --base-root` (PORT-047), drift (PORT-039), PR review packs (PORT-019).
- Saved facts of upstream's own languages are refused by `task --question` (PORT-038).
- The old names in facts files that other tools already wrote: there are none, so nothing is migrated.

## Scope

Whether the plan, built as written, gives a wrong result for a facts file that a producer of another language would realistically write,
or changes the result for C# or for upstream's seven languages. Not wanted: style, naming, praise, contrived input, features of later
cards. An empty findings list is the right answer when the plan is sound; do not pad.

## Questions

1. Is the list of places complete? Name every other read of the language id in the port or the page script that treats an unknown id
   wrongly (a lookup without a fallback, a switch whose default is wrong, a place that prints it without escaping).
2. Does the widened schema let something through that a later step cannot handle, for upstream's languages too? (Semantic checks that
   relied on the enum, `--language`, the suggested command lines, `otherLanguages`, baseline and comparison.)
3. Are the two resolutions, the two reasons and the checks enough for a producer to write useful call data, and does the brief's
   limitation text say enough for an agent not to over-trust it?
4. Is `id = display name` wrong somewhere, for instance a comparison that ignores case or a file name built from the id?
5. Every ASSUMPTION the plan depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (wrong main result on realistic input, or the plan cannot be built as written) / SHOULD-FIX /
ACCEPTED-RISK; the plan section; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it) or
ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
