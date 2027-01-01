REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-060 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings the ERD renderer to upstream v3.5.0: placement of entities without cells, domain
and fan layouts, crossing resolution on a grid, nested branch lanes. The branch is red by design.

Read the changed code with
  git diff HEAD -- src tools/capture-fixtures.mjs tests/Archify.Net.Core.Tests docs/deviations.md
and the new files, which that diff does not show: src/Archify.Net.Core/Architecture/GridCrossings.cs and, in src/Archify.Net.Core/Erd,
BranchLanes.cs, DomainPlacement.cs, FanGrid.cs, GridPlacement.cs.
The plan: docs/superpowers/plans/2027-01-01-port060-erd-350.md
tests/fixtures and tests/goldens are being written by the capture tools: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/erd, archify/renderers/architecture/grid-crossings.mjs and
archify/renderers/shared.

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-060/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 6,866 ERDs rendered by Node and by the port: the 276 documents of the upstream tests, the fixtures, the five of the plan round and 6,500 random
  ones (without cells, with a grid, with pos, with domains, hubs, crossings, pinned labels). All are equal: the SVG, or the complete diagnostics,
  apart from the 292 that have the deviation UPSTREAM-022; those are equal to upstream with that one defect repaired.
- 2,115 layout reports: equal.
- Every condition on a changed line was recorded: 1,388 outcomes, 195 never reached. They are listed in
  docs/reviews/2027-01-01-PORT-060/conditions-unreached.txt (T and F are the outcome, B a branch body). Most are in GridPlacement and are used
  by the class renderer only, which comes in the next card.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW, no Chrome inside a render. archify-layout/v2: PORT-065. The explainer: PORT-066.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. The functions in GridPlacement.cs that only the class renderer will use (CompactGridPlacement, ExploreSwaps, CentreParents, the retry and
   fallback of SelectGridPlan): compare them line by line with grid-placement.mjs, because no test reaches them yet.
3. The other unreached outcomes in conditions-unreached.txt: name those that differ in meaning from the upstream line (operator, bound, order,
   falsy value). Leave out guards that valid input cannot trigger.
4. The change in DiagnosticSink.ThrowDiagnosticProblems (Shared/Diagnostics.cs): is the defect it repairs real in upstream, and can the change
   alter the receipt of any other diagram type in an unwanted way (a repair index, a suppressed compile, a duplicate error)?
5. Does any changed line give class, architecture or another diagram type a different result than HEAD does? They share Geometry,
   GridCrossings and the router.
6. Is there an ordinary ERD that you expect to differ from upstream? Give up to three as JSON.
