REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-052 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card ports the shared routing modules, the artifact checker and the repository evidence
of upstream v3.5.0, and hardens how git is started. The renderers themselves are still at v3.3.5 and follow on later cards, so the channel,
stack and composition modules have no caller in src yet. The branch is red by design.

Read the code with
  git diff HEAD -- src tests/Archify.Net.Core.Tests tools docs/deviations.md README.md
and open the new, untracked files directly:
- src/Archify.Net.Core/Shared/SideChannels.cs, StackedRoutes.cs, CompositionChoice.cs
- tests/Archify.Net.Core.Tests/SharedRoutingTests.cs, tools/routing-rows.mjs
- the new probes tests/fixtures/checker/{hidden-halos,disjoint-arrows,label-pieces,label-far,sequence-reordered}.html
- the plan: docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md
tests/fixtures/js/*.json are minted by the tools: open single rows when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), folder archify/renderers/shared. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/shared/<file>

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-052/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- The tests on tests/fixtures/js/routing.json, automatic-labels.json and the evidence scenarios, captured from upstream v3.5.0: green.
- Not yet run: the checker tests with the new probes, and the suite without the Browser category against the state before the card. A
  capture is still writing the checker's expected files while you read.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- Public functions without a caller in src: the renderer cards PORT-053 and later call them.
- archify-layout/v2 (LayoutReport): PORT-065. Code behind ARCHIFY_AUTOMATIC_REFLOW is not ported. The checker's budget variables
  (ARCHIFY_CHECK_MAX_*) are not ported: the port reads no environment configuration.
- `Question.cs` does not set GIT_OPTIONAL_LOCKS.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, security holes in how git is started, and tests that pass
without testing. Not wanted: style, naming, praise, contrived input, features of later cards. An empty findings list is the right answer when
the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. AutomaticLabels.cs against automatic-labels.mjs at v3.5.0, line by line: the order and number of the callback calls, the probe budget on
   every early exit, `misses`, the mirror position of preferClearOwnerSide. Name an ordinary input that gives another result.
3. SideChannels.cs, StackedRoutes.cs and CompositionChoice.cs against their modules: sort comparators, the order of the maps, values that are
   undefined upstream and 0 or false here, the order of the floating-point operations. Which branch has no row in routing.json, and is it right?
4. ArtifactChecker.cs, LayoutReport.cs and RouteCrossings.cs (CountRoundedRectCrossings): the same.
5. RepositoryEvidence.cs: claims, citations, uncited-symbol, comment-only citations, the web links of SSH remotes. Does any path give another
   payload, another diagnostic or another order than upstream?
6. GitRunner.cs: is OnPath right on Windows and on Linux/macOS (quotes, missing PATH, PATH entries that are links, a git that is a script or a
   .cmd shim)? Which ordinary installation of git worked before and is not found now? Can the timeout or the kill hang, or report a wrong
   error?
7. The tests and capture tools: can a test pass although the port is wrong (a row that both sides compute from the same wrong input, a loop
   over nothing, a comparison that hides a difference)?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
