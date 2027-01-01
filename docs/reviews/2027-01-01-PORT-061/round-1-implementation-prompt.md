REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-061 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings the class renderer to upstream v3.5.0: placement of types without cells, a
compact grid, wider member columns, crossing resolution on a grid, separated branches, quotes in members, verified label moves. The branch is
red by design.

Read the changed code with
  git diff HEAD -- src tools/capture-fixtures.mjs tests/Archify.Net.Core.Tests
and the new file src/Archify.Net.Core/Class/BranchCorridors.cs, which that diff does not show.
The plan: docs/superpowers/plans/2027-01-01-port061-class-350.md
tests/fixtures and tests/goldens are being written by the capture tools: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/class. The upstream change:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/class

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-061/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 9,237 class diagrams rendered by Node and by the port: 188 from the upstream tests, 44 fixtures, the five of the plan round and 9,000 random
  ones (hierarchies, hubs, long members, two-column stacks, authored grids with crossings, pos, pinned and moved labels, quotes and commas in
  members, 13 to 32 types, change marks, repeated and unknown ids, fixed gaps). All are equal: the SVG, or the complete diagnostics. Node ran
  with the three defects repaired that docs/deviations.md records for class (two marker definitions, UPSTREAM-022).
- 3,150 layout reports, 727 of them with a failure: equal.
- Every condition on a changed line was recorded; the outcomes never reached are in
  docs/reviews/2027-01-01-PORT-061/conditions-unreached.txt (T and F are the outcome, B a branch body).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW or ARCHIFY_CLASS_REPLAY. archify-layout/v2: PORT-065. The explainer: PORT-066.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. The unreached outcomes in conditions-unreached.txt: name those that differ in meaning from the upstream line (operator, bound, order, falsy
   value). Leave out guards that valid input cannot trigger.
3. Scene.Compile, Build, WiderMemberPlan and VerifyShorterGrid against compileClass: is each candidate compiled with the same options
   (discoverFixes, compactGap, cells, the changed layout), and is the scene that is returned usable afterwards by the validation, the
   repair probes and the layout report?
4. SeparateBranches and its rollback, and BranchCorridors: order of candidates, the probe limit, the comparison of boxes by reference.
5. Does any changed line give another diagram type a different result than HEAD does?
6. Is there an ordinary class diagram that you expect to differ from upstream? Give up to three as JSON.
7. Time: does the port do work per candidate that upstream does once, large enough to notice on a diagram of 20 types?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
