REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-053 in C:/Projects/Archify.Net, branch repin-350:
docs/superpowers/plans/2026-12-31-port053-timeline-waterfall-tree-350.md. Archify.Net is a C# port of the Node tool archify; the goal is
byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card. This card ports the timeline, waterfall and
tree renderers. Code of the card may appear in the working tree while you read; review the plan, not that code.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag). The changes since the ported version:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/timeline archify/renderers/tree archify/renderers/waterfall
- the port: src/Archify.Net.Core/{Timeline,Tree,Waterfall}/*.cs and the shared modules it will call: Shared/WrappedLines.cs,
  Shared/ConnectorStyle.cs, Shared/ArtifactChecker.cs, Shared/ElementDetails.cs, Js/JsTime.cs;
- the tests and seeds: tests/Archify.Net.Core.Tests/ParityTests.cs, tests/fixtures/diagrams, tools/v350-seeds,
  .superpowers/sdd/2026-12-31-port049/red-list.md.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain), no Chrome inside a render (decision 8).
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Are the two scope tables complete? Go through the upstream diffs hunk by hunk and name every behaviour change they do not mention.
2. Timeline, date-only: every place where a date without a time reaches code that expects an instant (parsing, DST and offset scans, ticks,
   breaks, the legend and header repairs, the reference repairs, the layout report, the viewer's attributes). Does each give Node's output?
3. Timeline: the order in which heights, StemEndGap, offsets and the stem routes are computed. Is 'for each outer card whose stem still
   passes a wrapped card one row further in' exactly upstream's condition? What does the second attempt of findStem need?
4. Tree, text: with measureText fixed to textUnits, does `balanced` still differ from calling IdentifierLines directly? Which numbers are
   fractional now that were floored before, and where does that reach IdentifierLines?
5. Tree: is it right that `readable` is computed once from the chosen placement, and does the port's order (constructor first, fallback
   after) still hold for balancedLeafStacks, including an authored viewBox, a throwing candidate and the checker call on HTML?
6. Tree, junctions: the key order, the paint and data-tree-ancestors of a dot that several branches share.
7. Which existing green test can this card turn red? Name it.
8. The proof: which branch of the new code does no existing row reach? Name the seed that would reach it.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
