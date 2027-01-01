REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-063 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit 0a1a467. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings the workflow renderer without layout.mode to upstream v3.5.0:
measured cards, rescue rail, side channels, nested returns, entry lanes, the new route candidates and the ladder of attempts. The branch is
red by design.

Read the changed code with
  git diff 0a1a467 -- src tests/Archify.Net.Core.Tests
and read the new, untracked files in src/Archify.Net.Core/Workflow in full: LaneChannels.cs, WorkflowCards.cs, WorkflowCompilation.Candidates.cs,
WorkflowFeedback.cs, WorkflowModel.Layout.cs, WorkflowRescue.cs, WorkflowReturnFan.cs.
The plan: docs/superpowers/plans/2027-01-01-port063-workflow-350.md
tests/fixtures, tests/goldens and tools/v350-seeds may be written by tools during this review: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/workflow. The upstream change:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/workflow

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-063/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 4,442 workflow diagrams rendered by Node and by the port: 2,142 from the upstream tests and 2,300 random ones (plain, dense, groups and
  phases, vertical stacks, returns, wide, pinned sides, route presets, change marks, brands, edits of upstream documents). All are equal, the
  SVG or the complete diagnostics, warnings included for 424 of them. Not equal: four whose remote brand capture the port leaves out on
  purpose, and one that shows the deviation UPSTREAM-024 (docs/deviations.md).
- The layouts that only a retry asks for, of 1,393 documents (WorkflowPlanTests holds a few): equal except for self-loops and invalid input.
- Every condition on a changed line was recorded; the outcomes never reached are in
  docs/reviews/2027-01-01-PORT-063/conditions-unreached.txt (T and F are the outcome, B a branch body).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- layout.mode auto: PORT-064. Parts that only it reaches are marked with a ponytail comment or are incomplete.
- No code behind ARCHIFY_AUTOMATIC_REFLOW. archify-layout/v2: PORT-065. The explainer: PORT-066.

# Scope

Output that differs from upstream for realistic input without layout.mode, defects in the C# code, and tests that pass without testing. Not
wanted: style, naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound;
do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. The unreached outcomes in conditions-unreached.txt outside WorkflowModel.Layout and WorkflowCards: name those that differ in meaning from
   the upstream line (operator, bound, order, falsy value). Leave out guards that valid input cannot trigger and what only layout.mode auto reaches.
3. WorkflowCompiler against workflow-compiler.mjs: is each attempt compiled with the same feedback, in the same order, under the same
   conditions, and is the same result kept (the first failure, the best drawing, the recorded diagnostics)?
4. Shared/RouteQuality.cs and Shared/SpatialGrid.cs were rewritten for speed and serve every diagram type. Can the array based search or the
   stamped queries give another answer than at 0a1a467: order of results, ties between equal routes, nested queries on one grid, threads?
5. Are the tables keyed by object identity (widths, captions, points) safe where a node, an edge or a point list is copied?
6. Is there an ordinary workflow diagram that you expect to differ from upstream? Give up to three as JSON.
7. Time: does the port do work per candidate that upstream does once, large enough to notice on a diagram of 15 nodes?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
