REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-053 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings the timeline and tree renderers to upstream v3.5.0 (the waterfall renderer
did not change). The other renderers follow on later cards; the branch is red by design.

Read the code with
  git diff HEAD -- src tests/Archify.Net.Core.Tests tools docs/deviations.md
The plan: docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md
tests/fixtures and tests/goldens are written by the capture tools: open single files when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag). What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/timeline archify/renderers/tree

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-053/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- All tests of the three renderers: green, 2,003 with the text and time helpers.
- 194 timeline and tree documents that upstream's own tests compile, and 1,536 random edits of them (longer, CJK and path labels, added
  leaves, moved events, calendar dates, both quality profiles), rendered by Node and by the port: 1,730 equal, 1,173 of them drawn, the others
  refused by both with the same messages.
- 32 new branches disabled one at a time. Those that no test noticed got a seed in tools/v350-seeds/C4.json, except the ones where no document
  gave another result: the checker, composition and clear-branch conditions in BalancedLeafStacks, the height condition of the compact
  timeline, the skip of stacked parents in RenderJunctions, the mixed paint and the shared ancestors of a junction.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No Chrome inside a render (a row in docs/deviations.md). Code behind ARCHIFY_AUTOMATIC_REFLOW is not ported. archify-layout/v2: PORT-065.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. TimelineRenderer.cs against render-timeline.mjs: the stem search with its two end gaps, the row heights raised for a wrapped card (in what
   order, seen by which later card), the compact placement, the calendar dates in every place that prints a time. Name an ordinary input that
   gives another result.
3. TreeRenderer.cs against render-tree.mjs: lineLimit, balanced, wrapText and balanceLines, the split leaf run, the shared stem, the
   junctions. The same question.
4. The candidate of BalancedLeafStacks: does it leave a diagnostic, a repair or changed state behind when it is rejected? Is anything swallowed
   that upstream throws, or the other way round?
5. The conditions listed above for which no document gave another result: is each of them right by reading, and is there an ordinary document
   that reaches one?
6. JsText.cs and JsTime.cs: SpacedWords, SplitAfterSeparators, HasCjk, the calendar date in DateParse. DateParse has other callers: does one of
   them now accept a date that it refused before?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
