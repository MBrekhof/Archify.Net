REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-069 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port069-code-analysis-page-350.md. Archify.Net
is a C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the analysis page, the live server and zh-TW. The code of the card is being written while you read: the working tree may change. Judge the
plan against upstream and against HEAD (f1a198b), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Security items and Global constraints;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; git diff v3.3.5 v3.5.0 -- path works there), archify/modules/code-analysis/: overlay/, bin/serve.mjs,
  bin/analysis-session.mjs, bin/prepare.mjs, bin/analyze-run.mjs, lib/output.mjs, and archify/bin/cli/dispatch.mjs (start);
- the port at HEAD: src/Archify.Net.CodeAnalysis/Page/, src/Archify.Net.CodeAnalysis/Output.cs, src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs,
  tools/capture-code-analysis-fixtures.mjs, tools/code-analysis-serve-seeds.mjs, tools/code-analysis-page-seeds.mjs;
- docs/deviations.md, section Code Analysis.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-068/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that belongs to PORT-070 (skill folder, version number).
- The deviations that docs/deviations.md names: facts come from a file, drift and PR views are not ported, an analysis runs on a thread of the server.

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, security, and an order that cannot work. Realistic
input only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings
list is the right answer when the plan is sound; do not pad.

# Questions

1. git diff v3.3.5 v3.5.0 over the upstream files above: which change that reaches the output of prepare, serve or start does the plan miss? This question matters most.
2. The budget: is the length of ScriptSafeJson over the whole snippets object the same number that remainingSnippetBudget counts, at every step and at the limit?
3. Sources outside the page: what differs for a review, for the comparison with the run before, for a second start into the same folder, and for an offline
   copy of the page? Can a request read a file it should not, or a source of another run?
4. The start script before the last closing body tag: which page can still put it in a wrong place, and does anything after it break?
5. Removing the temporary folder after a failed start: can it remove a folder that start did not make, or one in use?
6. zh-TW: which place in the port still compares a locale with zh-CN or takes a raw locale where upstream now takes the normalized one?
7. Decision 1 (no fixture for a large page): what would the tests in the plan not notice?

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
