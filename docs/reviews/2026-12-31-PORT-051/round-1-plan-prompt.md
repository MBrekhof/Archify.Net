REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-051 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2026-12-31-port051-shared-drawing-350.md.
Archify.Net is a C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to
v3.5.0 card by card. This card ports the shared drawing modules. No code of the card exists yet.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; the modules are in archify/renderers/shared). The changes since the
  ported version: git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/shared/<file>;
- the port: src/Archify.Net.Core/Shared/*.cs, src/Archify.Net.Core/Js/JsText.cs, src/Archify.Net.Core/Archify.cs;
- the tests and the capture tool: tests/Archify.Net.Core.Tests/SharedLayerTests.cs, tools/capture-fixtures.mjs (its shared part ends at the
  --shared-only exit).

The section Decisions of the plan overrides the rest of the plan.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/round-1-plan-out.md and round-1-plan-decisions.md. This is the first round
of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain), no Chrome inside a render (decision 8).
- Off Windows the port keeps its own word breaks for Chinese and other dictionary scripts (decision 1 of this plan).
- The routing half of shared/ (PORT-052), the renderers (PORT-053 to PORT-064), the command line (PORT-065).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. For each finding of the earlier round that concerns C2: FIXED / NOT FIXED / OBSOLETE, with evidence.
2. Is the scope table complete? Go through the upstream diff of geometry, arrowhead, utils, change-marks, svg-semantics, svg-tags,
   text-fit, legend, node-card-style, validator and cli (renderDiagramHtml), and through the new files connector-style, wrapped-lines,
   node-card, element-details. Name every behaviour change that neither the scope table nor the not-in-this-card table mentions.
3. The section Effects on code still at v3.3.5: is there a fifth change that reaches the old renderers or the checker without a switch? Can
   one of the four turn a test red that is green now? Name the test.
4. Decision 1. Does a renderer or shared module of v3.5.0 call Intl.Segmenter in a way that Js.WordBreaks with ICU breaks for a text with a
   dictionary script would answer differently from V8? Which callers in the port change on Windows?
5. Decision 2. Where else does upstream read card.dot, or validate cards, so that an alias would be handled differently?
6. The traps. Name a JavaScript behaviour in wrapped-lines.mjs, text-fit.mjs, connector-style.mjs, node-card.mjs or legend.mjs that the list
   misses and that a C# port would get wrong on an ordinary diagram.
7. The proof. Which branch of the new code would no row of the planned fixture reach?
8. Every ASSUMPTION the plan depends on: name the test that proves it, or say none exists.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line of your answer is exactly:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
