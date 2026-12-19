REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The uncommitted change on branch `port-048` in `C:\Projects\Archify.Net` against `master` (`332cb6e`): one rule for every language a facts
file declares, instead of a branch per named extra language. Read it with
`git diff master -- src tools upstream tests/Archify.Net.Cli.Tests README.md skill docs/deviations.md upstream/UPSTREAM.md`, and the new files
`src/Archify.Net.CodeAnalysis/Languages.cs`, `tests/fixtures/code-analysis/question/declared.json` and
`tests/fixtures/code-analysis/trees/declared-question/`. The other fixtures are minted by `tools/capture-code-analysis-fixtures.mjs` from
upstream's own code; the older files under `docs/` only got the new terms.

The plan: `docs/superpowers/plans/2026-12-19-port048-declared-languages.md`.

**Do not write the id of the language that the removed lines of the diff name next to `csharp`.** Call it "the old extra language".

## Earlier rounds

`docs/reviews/2026-12-19-PORT-048/round-1-plan-out.md` and `round-1-plan-decisions.md`. There is no assumption register for this repository.

## Accepted, do not report (unless this change makes it worse; then say how)

- Duplicate code (PORT-045), rare input (PORT-046), `task --base-root` (PORT-047), drift (PORT-039), PR review packs (PORT-019).
- Saved facts of upstream's own languages are refused by `task --question` (PORT-038).
- No migration of facts files with the old names: there are none.
- An id that differs from a known one only in spelling (`Java`, `python`) is a declared language; documented.

## Scope

A wrong result for a facts file that a producer of another language would realistically write, or a changed result for C# or for
upstream's seven languages. Not wanted: style, naming, praise, contrived input, features of later cards. An empty findings list is the
right answer when the change is sound; do not pad.

## Questions

1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that test real and
   does it exercise that path?
2. C# and upstream's seven languages: does any replaced list, dictionary or switch now answer differently than on `master`? Compare each
   one: `ModuleGraph.CountsEager`, `Cycle`, `ImportCycle`, `InternalLeak.Enabled`, `Alignment`, `AiTask`, `Semantics`, `Question`, and the
   text edits of `overlay.js` (`CLIENT_EDITS`). Include a missing language (null).
3. `QUESTION_EDITS` and `Question.cs` must say the same. Is there a declared-language input on which upstream's edited code and the port
   differ, which the one case `question/declared` does not show?
4. Are the documents right and sufficient for someone who writes a producer (`docs/deviations.md`, "More languages"; README; the skill's
   `references/function-analysis.md`)? Name a rule that such a person would run into and that is not written down.
5. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (wrong main result on realistic input) / SHOULD-FIX / ACCEPTED-RISK; file and line; the concrete input that
goes wrong; a fix; VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
