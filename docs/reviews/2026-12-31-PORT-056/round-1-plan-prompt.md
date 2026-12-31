REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-056 in C:/Projects/Archify.Net, branch repin-350:
docs/superpowers/plans/2026-12-31-port056-architecture-router-350.md. Archify.Net is a C# port of the Node tool archify; the goal is byte-identical
output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card. This card ports the architecture renderer for diagrams with
authored positions, and the router. Code of the card is in the working tree already; review the plan, and use that code only to see whether a
hunk the plan leaves out was missed there too.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag). The changes since the ported version:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/architecture
- the port as committed: git show HEAD:src/Archify.Net.Core/Architecture/<file>, and the shared modules it calls (Shared/ConnectorStyle.cs,
  Shared/NodeCard.cs, Shared/TextFit.cs, Shared/WrappedLines.cs, Shared/AutomaticLabels.cs, Shared/Legend.cs, Shared/Geometry.cs);
- the red list: .superpowers/sdd/2026-12-31-port049/red-list.md.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain); no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067), the grid (PORT-057), layout.mode auto (PORT-058, PORT-059).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Is the file table complete for diagrams in which every component has pos and layout is absent? Go through the upstream diff hunk by hunk and
   name every behaviour change that such a diagram reaches and that neither the plan nor the code in the working tree has.
2. The boundary with the later cards: which hunk given to PORT-057, PORT-058 or PORT-059 is reached by a diagram with authored positions after
   all? Name the condition and the input.
3. ERD and class call createRouter and the shared label placement. Which changed default or changed return value reaches them?
4. The two advisories: when does upstream compute them, for which scene, in which order against the other warnings, and when not at all?
5. JavaScript semantics that a C# port gets wrong in the changed lines: undefined against null in evidence objects, a zero that is falsy, sort
   stability, negative zero, the regular expressions, rounding. Name the line and the input.
6. The proof: which changed condition does no authored-position document reach? Name the seed that would reach it.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
