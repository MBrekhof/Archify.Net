REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-052 in C:/Projects/Archify.Net, branch repin-350:
docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md. Archify.Net is a C# port of the Node tool archify; the
goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card. This card ports the shared routing
modules, the artifact checker and the repository evidence, and hardens the git child process. Code of the card may appear in the working
tree while you read; review the plan, not that code.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Security items, Global constraints and the
  card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; the modules are in archify/renderers/shared). The changes since the
  ported version: git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/shared/<file>. The checker was
  archify/scripts/check-render-output.mjs in v3.3.5 and is archify/renderers/shared/native-output-check.mjs in v3.5.0;
- the port at HEAD: src/Archify.Net.Core/Shared/*.cs, src/Archify.Net.Core/Evidence/*.cs, src/Archify.Net.Core/Explainer/ExplainerSources.cs;
- the tests and the capture tool: tests/Archify.Net.Core.Tests, tools/capture-fixtures.mjs.

The section Decisions of the plan overrides the rest of the plan.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/round-1-plan-out.md and round-1-plan-decisions.md. This is the first round
of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain), no Chrome inside a render (decision 8).
- The renderers (PORT-053 to PORT-064), layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. For each finding of the earlier round that concerns C3: FIXED / NOT FIXED / OBSOLETE, with evidence.
2. Is the scope table complete? Go through the upstream diff of every module it names, and of route-quality, route-shape-cache, diagnostics-core
   and diagram-semantics. Name every behaviour change that neither the scope table, the section The checker nor the not-in-this-card table
   mentions.
3. route-quality: is the new shortestOrthogonalGridRoute equal to the old one for every input, including the order of equal-cost routes and
   blocked or duplicate grid lines? Assumption A4.
4. indexedLabelClearance and subpathLabelClearance: can the growing radius change the reported minimum, the set of issues or their order
   (assumption A3)? State the exact order and the exact threshold the port must report.
5. automatic-labels: which change reaches a caller that passes none of the new options, besides ascent? In particular the early return on
   bestCardGap, the order of callback calls and the row and station skips.
6. The Effects table: is there another change that reaches the old renderers, the explainer or Code Analysis without a switch? Can one of the
   listed changes turn a test red that is green now? Name the test.
7. Git hardening: does dropping every GIT_* variable break a realistic use of the port (worktrees, submodules, a CI checkout)? Is 60 s right for each
   caller? Is there another inherited setting that lets a repository run a program during the calls the port makes?
8. The proof. Which branch of the new code would no planned row reach?
9. Every ASSUMPTION the plan depends on: name the test that proves it, or say none exists.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.
