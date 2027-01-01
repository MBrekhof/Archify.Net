REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-066 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port066-explainer-author-350.md. Archify.Net is
a C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the author model of the explainer and its charts. The code of the card is being written while you read: the working tree may
change. Judge the plan against upstream and against HEAD (6c2b50b), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Security items and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; git diff v3.3.5 v3.5.0 -- path works there), archify/explainer/: charts.mjs,
  chart-series.mjs, inline.mjs, parse.mjs, validate.mjs, sources.mjs, diagrams.mjs, and vendor/pele for what the chart SVG holds;
- the port at HEAD: src/Archify.Net.Core/Explainer/, src/Archify.Net.Core/Pele/, src/Archify.Net.Core/Js/, tests/Archify.Net.Core.Tests/ChartParityTests.cs,
  tests/Archify.Net.Core.Tests/ExplainerParityTests.cs, tools/explainer-seeds/, tools/chart-seeds/.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-065/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that belongs to PORT-067 (page, patch, checker, reader, browser gate), to Code Analysis (PORT-068, PORT-069) or PORT-070.
- The deviations of the chart port that docs/deviations.md and ChartParityTests name (X1, X3, X4, RA1, VN1, Q1, L1 and so on).
- English as the page language when a draft names none (tools/explainer-seeds/fixes.mjs).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. git diff v3.3.5 v3.5.0 over the seven files named in the table: which visible change does the plan miss, and which change is put in the wrong card?
   This question matters most.
2. charts.mjs: for an xychart, every path through compileExplainerChart. In which cases is the SVG changed, in which order, and when does a step see the
   output of the step before it? Which value is printed without rounding?
3. The regular expressions of charts.mjs run over SVG that Pele wrote: which of them depend on details of that SVG (attribute order, tspan lines,
   rotated titles, legends) that the C# port of Pele could write differently because of a stated deviation?
4. Which JavaScript behaviour in charts.mjs, inline.mjs and parse.mjs is easy to get wrong in C# (undefined and NaN, code points against code units,
   Number on an empty string, replace with a dollar sign, stable sort, Math.max without arguments)? Name the line.
5. Relative links: can any text pass isSafeRelativeLink and still lead outside the folder of the page, run a script or reach another host? Does the plan
   keep each check at the same place as upstream (parser, validator, sources, page)?
6. sources.mjs: what do the digest, the byte count and the frozen content of a repository dependency hold now, for two sources that cite the same file, and
   what reads them later? Is the secret scan still done on the whole file in both loops?
7. Decision 1 (Windows paths with forward slashes): what on the page or in the patch command depends on the backslash form?

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
