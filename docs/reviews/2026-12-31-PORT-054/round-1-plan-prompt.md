REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-054 in C:/Projects/Archify.Net, branch repin-350:
docs/superpowers/plans/2026-12-31-port054-sequence-350.md. Archify.Net is a C# port of the Node tool archify; the goal is byte-identical
output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card. This card ports the sequence renderer. Code of the card may
appear in the working tree while you read; review the plan, not that code.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag). The changes since the ported version:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/sequence
- the port as committed: git show HEAD:src/Archify.Net.Core/Sequence/SequenceRenderer.cs, and the shared modules it will call:
  Shared/ConnectorStyle.cs, Shared/ChangeMarks.cs, Shared/Legend.cs, Shared/ReferenceRepair.cs, Shared/Geometry.cs, Shared/Utils.cs;
- the tests and seeds: tests/Archify.Net.Core.Tests/ParityTests.cs, tests/fixtures/diagrams, tools/v350-seeds/C5.json,
  .superpowers/sdd/2026-12-31-port049/red-list.md.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain), so wrap and reflow are always false; no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Is the scope table complete? Go through the upstream diff hunk by hunk and name every behaviour change it does not mention.
2. adjustedForBars: list every call that can set it, and say for each whether it can run before the failure that decides on the second
   evaluation. Which of those calls would a port that skips a probe or caches a label box miss?
3. The order in the constructor: which values does the note size need, and does the compact note or a title placement read anything that is
   computed later?
4. Titles: in placeInsideSegment, which rects can be the same object in conflicts and placement.rects, and when would comparing by value
   give another answer? Does a probe with a moved segment ever change the original scene?
5. Self-messages: every place where a route that ends 42px lower than it starts reaches code that expects one y (label clearance, crossings,
   borders, schedule, activation bars, legend, focus and playback attributes in the page). Does each give Node's output?
6. The schedule: with originalNotes set, how do the note lines of the authored canvas and those of the automatic canvas mix?
7. The repairs: the order in which verifiedRepair can be written by the one-edge repair, the dropped view box and the joint schedule, and
   which supportedFixes each leaves behind.
8. The proof: which branch of the new code does no existing row reach? Name the seed that would reach it.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
