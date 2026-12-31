REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-050 in C:/Projects/Archify.Net, branch repin-350: the commits b1b974e..HEAD. Archify.Net is a C# port of the Node tool archify.
This card moves the oracle (the upstream copy, the capture tools and the minted fixtures) from upstream v3.3.5 to v3.5.0 and ports only
the small part named in Task 2 of the plan. The branch is red by design: later cards port the rest.

Read the code with
  git diff b1b974e..HEAD -- src tests/Archify.Net.Core.Tests tests/Archify.Net.Cli.Tests tools
The files under tests/fixtures, tests/goldens and upstream are copied or minted by the tools: open single ones when a question needs it, do
not read that diff.

Key files:
- the plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Global constraints and C1 (Tasks 1 to 6);
- the decisions taken on the way: .superpowers/sdd/2026-12-31-port049/progress.md, the lines with Ruling;
- the result: .superpowers/sdd/2026-12-31-port049/red-list.md, every failing test per later card;
- tools/capture-fixtures.mjs, tools/capture-cli-fixtures.mjs, tools/explainer-seeds/run.mjs, tools/v335-seeds/capture-c14.mjs;
- the new inputs: tools/v350-seeds (README.md there), tools/chart-seeds, tools/explainer-seeds;
- the ported part: src/Archify.Net.Core/Shared/TemplateWriter.cs, Shared/DiagramLoader.cs, Archify.cs, Evidence/RepositoryLocation.cs,
  Explainer/ExplainerInline.cs, src/Archify.Net.Cli/Commands/Doctor.cs;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; the skill package is the folder archify inside it).

The section Decisions of the plan and the Ruling lines override the rest of the plan.

# Earlier rounds

The plan had one round, on card PORT-049: docs/reviews/2026-12-31-PORT-049/round-1-plan-out.md and round-1-plan-decisions.md. This is the
first round of this card.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Every failing test that the red list gives to a later card.
- Code Analysis stays at v3.3.5 until PORT-068, so its capture script is not run (PORT-068).
- Story and video (PORT-018), the pr commands (PORT-019), export-svg (PORT-036) and the new commands of decision 4 (PORT-071) are not ported.
- Code behind ARCHIFY_AUTOMATIC_REFLOW has no fixture (decision 7); no Chrome inside a render (decision 8).
- The renderer functions that tools/v350-seeds/README.md lists as not covered.
- showcase/explainer/finalize-delivery.archify.md still translates the article of v3.3.5 (PORT-070).

# Scope

Wrong expectations that a later card would port against, checks in the capture tools that can pass without testing anything, and defects in
the ported part. Realistic input only. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list is the
right answer when the change is sound; do not pad.

# Questions

1. For each finding of the earlier round that concerns C1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves
   it). Is that test real and does it exercise that path?
2. The ported part. Is each change in src equal to upstream v3.5.0 (renderers/shared/diagram-semantics.mjs, utils.mjs, repository-location.mjs,
   explainer/inline.mjs, i18n)? Name an ordinary input that gives another result.
3. The capture tools. Can a check pass, or a fixture be written, although the seed no longer reaches what it is for? Look at the reach checks,
   at the errors that explainer-seeds/run.mjs records as a golden, and at the loops that expect a failure.
4. Machine dependence. Does any minted fixture depend on this machine (user folder, time, installed browser, git configuration, line
   endings), so that another machine would mint other bytes?
5. The old seeds. Commit 234eedc changes reach patterns, moves seeds between rendering and failing, and drops four fault inputs. Does any
   change hide a loss of coverage? Check that the named v350 seeds reach the codes of the dropped inputs.
6. The hand-written expectations (UsageEdit in tests/Archify.Net.Cli.Tests/CliTestHost.cs, and the other edited tests). Is each right for
   v3.5.0 and for the decisions of the plan?
7. The red list. Is a group given to a wrong card, so that the card would miss work?
8. Every ASSUMPTION the change depends on: name the test or the check that proves it, or say none exists.

# Format of a finding

- severity: BLOCKING (a wrong expectation the chain rests on, a leak or data loss), SHOULD-FIX or ACCEPTED-RISK;
- file and line;
- the concrete input or case that goes wrong;
- a fix;
- VERIFIED (you opened the code) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line is exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
