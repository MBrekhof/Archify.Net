REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-064 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit 942e0e9. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings workflows with layout.mode auto to upstream v3.5.0: the placement of
cards in columns, the folded grids, the search with its trial budget, and the chooser of showcase documents. The branch is red by design.

Read the changed code with
  git diff 942e0e9 -- src tests/Archify.Net.Core.Tests docs/deviations.md
and read the new, untracked files in src/Archify.Net.Core/Workflow in full: SemanticPlacement.cs, LaneGrids.cs, WorkflowChoice.cs.
The plan: docs/superpowers/plans/2027-01-01-port064-workflow-auto-350.md
tests/fixtures, tests/goldens and tools/v350-seeds may be written by tools during this review: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/workflow.

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-064/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 1,011 workflows with layout.mode auto rendered by Node and by the port: the 211 of the upstream tests and fixtures, and 800 random ones
  (main paths, forks, returns, phases, exception lanes, change marks, brands, edits of upstream documents). All are equal: the SVG with the
  scores of every candidate, the complete diagnostics, and the warnings.
- 250 more with reference mistakes. 212 are equal; 37 show the deviation UPSTREAM-025 (docs/deviations.md), one has another reason text.
- The documents without layout.mode of PORT-063 once more: equal, except for the exceptions named there.
- Every condition on a line changed since 0a1a467 (PORT-063 and this card) was recorded; the outcomes never reached are in
  docs/reviews/2027-01-01-PORT-064/conditions-unreached.txt (T and F are the outcome, B a branch body).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW. archify-layout/v2: PORT-065. The explainer: PORT-066.
- The deviations in docs/deviations.md.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style, naming,
praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. The unreached outcomes of SemanticPlacement, LaneGrids, WorkflowChoice and WorkflowCompiler in conditions-unreached.txt: name those that
   differ in meaning from the upstream line (operator, bound, order, falsy value). Leave out guards that valid input cannot trigger.
3. WorkflowCompiler.TryCardGrid, FoldWideRun, CompileRanked and CompileWithRouteOrderFeedback against workflow-compiler.mjs: the same attempts
   in the same order, the same budget after each, and the same result kept?
4. WorkflowChoice against workflow-choice.mjs and workflow-order.mjs: scores, rounding, ties, and the values written to the page and receipt.
5. The unknown lane check (WorkflowCompilation.UnknownAutomaticLane): can it refuse a document that upstream draws?
6. Is there an ordinary automatic workflow that you expect to differ from upstream? Give up to three as JSON.
7. Time: does the port do work per candidate that upstream does once, large enough to notice on a diagram of 15 nodes?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
