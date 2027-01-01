REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-066 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit 6c2b50b. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings the author model and the charts of the explainer to upstream
v3.5.0. The branch is red by design.

Read the changed code with
  git diff 6c2b50b -- src tests/Archify.Net.Core.Tests tools docs/deviations.md
and read the new, untracked files in full: src/Archify.Net.Core/Explainer/ExplainerChartSeries.cs and
src/Archify.Net.Core/Explainer/ExplainerChartLabels.cs.
The plan: docs/superpowers/plans/2027-01-01-port066-explainer-author-350.md
tests/fixtures and tests/goldens may be written by tools during this review: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/explainer.

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-066/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 45,000 random inputs compared with Node: xychart, pie, radar, sankey and quadrant charts (long, CJK, Korean, Arabic, empty and repeated
  names, entities, breaks, negative values, both directions, front matter), data files with orientation= and series=, inline texts, whole
  drafts through parser and validator, and JSON documents through the validator. They are equal, apart from line numbers in chart errors (L1).
- The recorded rows for charts, parse, inline, validate and prepare. All are green.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests in the groups cases, check, pages, patch and showcase: the page, the checker and patch belong to PORT-067, among them
  revision.mjs, render.mjs, page-bundle.mjs, patch.mjs, check.mjs, the reader and the forward slashes of decision 1.
- Code Analysis (PORT-068, PORT-069), the skill folder and the version number (PORT-070).
- The deviations in docs/deviations.md.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style, naming,
praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. ExplainerSources against sources.mjs, which the random comparison did not reach: the frozen excerpt, its hash and size, the order of the
   dependencies, the one read per file, the secret scan on the whole file, the authored url, and retained charts with series: true.
3. ExplainerDiagrams and ExplainerShorthand: is anything else of diagrams.mjs v3.5.0 visible in the output of an explainer and not ported?
4. Can a text pass IsSafeRelativeLink that leaves the folder of the page, reaches another host or runs a script?
5. ExplainerChartLabels: an input on which the code throws, runs very long, or gives a broken SVG.
6. The xychart and radar entries of FuzzDeviations and the two rewritten pin files: does one of them hide a real difference?
7. Is there ordinary input for which the author model or a chart of this card still gives something else than upstream? Give up to three
   examples.

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
