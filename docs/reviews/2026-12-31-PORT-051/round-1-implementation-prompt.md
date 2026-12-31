REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-051 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card ports the shared drawing modules of upstream v3.5.0. The renderers themselves are
still at v3.3.5 and follow on later cards, so most of the new code has no caller in src yet. The branch is red by design.

Read the code with
  git diff HEAD -- src tests/Archify.Net.Core.Tests tools docs/deviations.md
and open the new, untracked files directly:
- src/Archify.Net.Core/Shared/ConnectorStyle.cs, ElementDetails.cs, NodeCard.cs, WrappedLines.cs
- tests/Archify.Net.Core.Tests/SharedDrawingTests.cs, tools/drawing-rows.mjs
- the plan: docs/superpowers/plans/2026-12-31-port051-shared-drawing-350.md
tests/fixtures/js/*.json are minted by the tools: open single rows when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), folder archify/renderers/shared. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/shared/<file>

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-051/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- Every row of tests/fixtures/js/drawing.json is equal, and so are all 8,782 node cards and 6,585 texts of the example and fixture diagrams
  (tools/drawing-rows.mjs --all), 1,030 of them with a script that needs ICU's dictionaries.
- The suite without the Browser category against the state before the card.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- Public functions without a caller in src: the renderer cards PORT-052 and later call them.
- A word that only Node's newer ICU dictionary knows breaks differently on Windows; off Windows a dictionary script splits per character
  (docs/deviations.md).
- Code behind ARCHIFY_AUTOMATIC_REFLOW is not ported.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. Geometry.cs: compare every changed function with geometry.mjs at v3.5.0, above all MeasureLabelObstacleFix (repairFits, tight slots, the
   relative form), SegmentRectClearanceWithin, the early exits of SegmentIntersectsRect, and AutomaticPortSpread with compareTies. Name an
   ordinary input that gives another result.
3. The same for Arrowhead.cs, ConnectorStyle.cs, Legend.cs, TextFit.cs, NodeCard.cs, WrappedLines.cs, ChangeMarks.cs, SvgTags.cs, SvgAttrs.cs
   and Utils.cs. Which branch has no row in drawing.json, label-fix.json or arrowhead.json, and is it right?
4. The word breaks: Js.WordBreaks and Icu.WordBreaks (JsText.cs, JsTime.cs). Is the native call safe (pinning, lifetime, threads, status
   codes, the closed iterator on every path)? Does cutting the text into dictionary runs give other words than ICU gives on the whole text?
5. Effects on output that is still at v3.3.5: which existing page, report or diagnostic changes through this card, and is each change what
   v3.5.0 does? Look at Archify.cs (WithElementDetails), SchemaValidator.cs, StandardArrowhead and the word breaks.
6. SharedDrawingTests.cs and drawing-rows.mjs: can a test pass although the port is wrong (a row that both sides compute from the same wrong
   input, a loop over nothing, a comparison that hides a difference)?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
