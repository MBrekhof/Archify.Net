REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-062 in C:/Projects/Archify.Net, branch repin-350: commit 497af91 (the placement and track modules) plus the uncommitted working tree
(the wiring). Archify.Net is a C# port of the Node tool archify; the goal is byte-identical output. This card brings the dataflow renderer to
upstream v3.5.0: automatic rows, fans, lanes, bypasses, caption gutters, retries with wider stages, verified label moves. The branch is red by
design.

Read the changed code with
  git diff a1799fe -- src tests/Archify.Net.Core.Tests/DataflowModelTests.cs
The plan: docs/superpowers/plans/2027-01-01-port062-dataflow-350.md
tests/fixtures and tests/goldens may be written by the capture tools during this review: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/dataflow. The upstream change:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/dataflow

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-062/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 1,340 dataflow diagrams rendered by Node and by the port: 491 from the upstream tests, 99 fixtures and examples, 750 random ones (no rows,
  dense, authored and mixed rows, read/write exchanges, fans, pinned sides, labels, channels and sizes, self-loops, unknown stages and
  endpoints). All are equal, the SVG or the complete diagnostics, except four whose remote brand capture the port leaves out on purpose.
- The recorded row searches and bypass decisions of 52 documents (DataflowModelTests): equal.
- Every condition on a changed line was recorded; the outcomes never reached are in
  docs/reviews/2027-01-01-PORT-062/conditions-unreached.txt (T and F are the outcome, B a branch body).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (compileStageCandidate, the composition choice, reflow labels). archify-layout/v2: PORT-065.
  The explainer: PORT-066.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. The unreached outcomes in conditions-unreached.txt: name those that differ in meaning from the upstream line (operator, bound, order, falsy
   value). Leave out guards that valid input cannot trigger.
3. DataflowCompiler against dataflow-compiler.mjs: is each candidate compiled with the same options (discoverFixes, verifier, compareRows, rows,
   initial port plan, channels, outside, fans, wide splits), is the baseline that later steps compare with the right one, and do the closures
   (FinishRouting, Straighten, ClearTracks, Refit) see the same variables after they change?
4. The static column spacing (DataflowCompilation.Columns): is it restored on every path, exceptions included, and is it safe when two renders
   run in parallel threads?
5. Does any changed line give another diagram type a different result than a1799fe does?
6. Is there an ordinary dataflow diagram that you expect to differ from upstream? Give up to three as JSON.
7. Time: does the port do work per candidate that upstream does once, large enough to notice on a diagram of 15 nodes?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
