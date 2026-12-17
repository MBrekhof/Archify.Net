REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out (it is detached at
tag v3.3.5; read-only git such as `git show v3.2.0:<path>` is fine). Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-033 (C15, the close of the re-pin to upstream archify v3.3.5) on branch `repin-335` of
C:\Projects\Archify.Net: `docs/superpowers/plans/2026-12-17-port033-close-335.md`. Its section "For Martin" lists
decisions not yet taken; do not decide them, but say if an option is wrong on the facts.

Check the plan against the live tree:
- `tests/Archify.Net.Mcp.Tests/SkillPackageTests.cs`, `skill/archify/**`, `upstream/references`, `upstream/schemas`,
  `upstream/examples`, `upstream/UPSTREAM.md` (its "Not copied" list), upstream `C:\projects\archify\archify\SKILL.md`;
- `tests/Archify.Net.Cli.Tests/ValidateCommandTests.cs:98-110`, `src/Archify.Net.Core/DiagramLoader.cs` (or wherever
  `ParseNode` lives), `docs/deviations.md:14`;
- `showcase/explainer/*`, `tools/explainer-seeds/showcase.json`, `tools/explainer-seeds/run.mjs`, the tests
  `Showcase_pages_are_the_ports_render_of_their_drafts` and `ExplainerParityTests.Matches_node`;
  upstream `C:\projects\archify\docs\cases\explainer\*.archify.md`;
- `docs/deviations.md` section "Re-pin to v3.3.5 (PORT-014)" and the rows its last stated-deviation bullet names.

Earlier rounds of this card: none.

Accepted for now, do not report (unless this plan makes one worse; then say how):
- TZ-001 and WB-001 (the two C3 SVG rows): the plan's "For Martin" item 1;
- `Js.Sort` NaN order: PORT-035; `export-svg`: PORT-036; story, PR, code analysis: PORT-018, PORT-019, PORT-017;
- every "Not ported" line already listed on the card (hostile or rare input).

# Be pragmatic

Report only what would leave a red row red, make a test pass while the shipped skill package or page is wrong, or
make the docs claim something the tree contradicts. Not wanted: hostile input, style, naming, praise, features deferred
to later cards. An empty findings list is the right answer when the plan is sound; do not pad.

Questions:
1. Earlier rounds: none, skip.
2. After Task 1 steps 1-3, do `SkillReferences_MatchUpstreamWithMechanicalSubstitutions` and
   `SkillSchemas_AndExamplesJson_MatchUpstreamByteForByte` pass as written? Does any copied reference or SKILL.md
   sentence send an agent to a command, file or tool the port lacks (beyond the five the plan names)?
3. Does upstream v3.3.5 SKILL.md contain a string the extended `ForbiddenStrings` would hit in a sentence the plan
   keeps (a false failure), or an example/reference path the kept text names that `skill/archify` will not hold?
4. Task 2: does the CLI's input parsing keep an escaped lone surrogate (`"\ud800"`) so that the ERD render reaches
   `internal/unclassified`? Cite the code.
5. Task 3: is anything besides the four drafts, the `showcase` seed group and its goldens, the four pages and
   `index.html` tied to the showcase drafts' content (another test, a contact sheet, README links)?
6. Task 4: is the list of deviation rows to remove complete and correct, i.e. does each named row exist and is each
   one parity at v3.3.5 by a test that compares with Node?
7. Every ASSUMPTION the plan depends on: name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong claim the plan rests on), SHOULD-FIX or ACCEPTED-RISK;
- the plan section against the file:line;
- the concrete input or test that goes wrong;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
