REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-055 in C:/Projects/Archify.Net, branch repin-350:
docs/superpowers/plans/2026-12-31-port055-lifecycle-350.md. Archify.Net is a C# port of the Node tool archify; the goal is byte-identical
output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card. This card ports the lifecycle renderer. Code of the card may
appear in the working tree while you read; review the plan, not that code.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag). The changes since the ported version:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/lifecycle
- the port as committed: git show HEAD:src/Archify.Net.Core/Lifecycle/LifecycleRenderer.cs, and the shared modules it will call:
  Shared/ConnectorStyle.cs, Shared/ChangeMarks.cs, Shared/Legend.cs, Shared/ReferenceRepair.cs, Shared/Geometry.cs, Shared/Utils.cs;
- the tests and seeds: tests/Archify.Net.Core.Tests/ParityTests.cs, tests/fixtures/diagrams, tools/v350-seeds/C6.json,
  .superpowers/sdd/2026-12-31-port049/red-list.md.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain), so canCallOut and automatic are always false; no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Is the scope table complete? Go through the upstream diff hunk by hunk and name every behaviour change it does not mention.
2. The part that is left out: does any line behind canCallOut, automatic, layered or foldOneGap have an effect when the environment switch is
   off (a changed order of modes, a value computed on the way, a state that is moved and not restored)?
3. Shared state: for every retry (the spacing rounds, the shorter descent, blocked labels, the label clearance retry, the self-loop retries,
   the loop lanes, each fit mode) say which fields of the states, grid slots, captions, connectors and view box it leaves changed when it is
   rejected. Which of them would a port that restores only the snapshot get wrong?
4. STATE_H and rowHeights: every place that uses the height of a card. Which one uses STATE_H although the row is higher, on purpose?
5. JavaScript semantics that a C# port gets wrong here: Math.max over an empty spread, undefined in comparisons, object keys in Map and Set,
   sort stability with comparators that return NaN or booleans, negative zero, rounding of the ports, string handling in the caption wrap
   (Intl.Segmenter words, UTF-16 indexes, the regular expressions). Name the line and the input.
6. The validation: the order of the diagnostics and of the keys in subject and evidence, and which supportedFixes each repair leaves behind.
7. The compact retry existed before as compactSpine. Which of its conditions changed, and does the order of the retries change the result of a
   document that renders at v3.3.5?
8. The proof: which part of the new code does no existing lifecycle row reach? Name the seed that would reach it.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
