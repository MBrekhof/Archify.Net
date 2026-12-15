REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5; read the older revision with
`git -C C:/projects/archify show v3.2.0:archify/<path>` and
`git -C C:/projects/archify diff -w v3.2.0 v3.3.5 -- archify/<path>`.

# What is reviewed

A PLAN, before any code: C:\Projects\Archify.Net\docs\superpowers\plans\2026-12-15-port021-six-renderers-335.md.

The repo C:\Projects\Archify.Net is a C# port (.NET 10) of the Node tool archify (upstream checkout C:\projects\archify,
skill root C:\projects\archify\archify). The bar is output byte-identical to upstream. The port is being moved from
upstream v3.2.0 to v3.3.5 in a chain of fifteen cards on branch `repin-335`
(docs/superpowers/plans/2026-12-14-port014-upstream-335.md, section with the chain table). This card (PORT-021, C3)
ports six renderers: `archify/renderers/{tree,timeline,waterfall,class,sequence,lifecycle}/render-*.mjs` to
`src/Archify.Net.Core/{Tree,Timeline,Waterfall,Class,Sequence,Lifecycle}/*Renderer.cs`. The shared layer is done
(PORT-020: src/Archify.Net.Core/Shared). Tests: tests/Archify.Net.Core.Tests/ParityTests.cs; fixtures are minted from
upstream by tools/capture-fixtures.mjs (its v335 block starts at the comment `// --- v3.3.5 (PORT-014): inputs for
behaviour`), upstream's own tests are in C:\projects\archify\test\*.test.mjs.

# Earlier rounds, and what is accepted

- No earlier round for this card. No assumption register exists; the plan's "Assumptions" section (A1 to A5) stands in.
- Accepted, do not report: the branch is red by design; change marks, emphasis, drilldowns (C8), class relationships
  (C5), layout reports (C9), verified repair (C14) are other cards unless you show that a C3 row cannot be green without
  one of them.

Scope: the plan against upstream v3.3.5 and the live port tree. Not wanted: style, naming, praise, a restatement of the
plan. An empty findings list is the right answer when the plan is sound; do not pad.

# Questions

1. Scope completeness, per type. Read `git -C C:/projects/archify diff -w v3.2.0 v3.3.5 -- archify/renderers/<type>/render-<type>.mjs`
   for all six. Name every change that affects the bytes of a SUCCESSFUL render, or whether an input is accepted, and
   that the plan's "In C3" row for that type does not name and the "Not in C3" table does not assign. Give the function
   and line at v3.3.5.
2. The cut lines. For each row of "Not in C3": is there code in the six renderers that a successful render without
   change marks reaches and that cannot be ported without the excluded part? In particular:
   a. class: does any accepted class input without `via` / pinned routes render differently at v3.3.5 because of
      `planClassRelationships` / `placeRelationshipLabels` on inputs as small as the class examples (assumption A2)? Is
      the Showcase minimum-text gate independent of the relationship plan?
   b. lifecycle and sequence: `repairOutputIsClean` (`archify/renderers/shared/reference-repair.mjs:73`) is called on the
      success path of the lifecycle `compactSpine` recompile (`render-lifecycle.mjs:1488`, `:1525`) and in sequence
      (`render-sequence.mjs:1658`). What exactly does it check, which checker functions does it need, and is decision 2
      (use the port's existing `ArtifactChecker` of v3.2.0) sound? Is the sequence call on a success path too?
   c. `fixedArrowheadScales`, `changeMarkerFor`, `transitionMarkerScales` in lifecycle: does the inactive review give the
      plain marker ids and scale = stroke width, so that an inline constant is right (decision in the "Not in C3" table)?
   d. waterfall and timeline legends: does either type draw a legend for an input without change marks at v3.3.5
      (`legendEntries`, `semanticLegendEntries`, `resolveLegend`)? If yes, `meta.legend.mode` for it belongs in C3.
3. Decision 1 (new gates with code, message, evidence, no repair bundles): name a gate whose diagnostic cannot be built
   without `reference-repair.mjs` (for example a message or evidence value computed by it), per type.
4. Task 1 fixtures. For each row of the table: does the named upstream test file contain an input that reaches the
   branch (file:line), or name a better source. Name v3.3.5 branches of the six renderers on the success path that NO row
   reaches and no existing fixture in tests/fixtures/diagrams reaches (give the function, the condition, and an input
   that reaches it). Is "each row must be red in the port before its feature lands" a sound check, and for which rows can
   it not hold (the v3.2.0 port already produces the v3.3.5 bytes apart from the always-on attributes)?
5. Parallel execution (decision 5): which files outside the six renderer files would two type tasks both have to edit
   (shared helpers missing from src/Archify.Net.Core/Shared or src/Archify.Net.Core/Js, the test files, the capture
   tool)? Check assumption A5 function by function against the imports of the six v3.3.5 renderers: name every imported
   shared function that has no counterpart in the port and is not on another card.
6. The C# traps list: name a JavaScript behaviour the six v3.3.5 renderers rely on that the list misses and that the
   port's existing helpers do not already cover (give the upstream line and the input on which a naive C# translation
   differs).
7. Every ASSUMPTION the plan depends on (A1 to A5 and any you find): VERIFIED with evidence, WRONG with evidence, or
   UNVERIFIABLE by reading.

# Answer format

Per finding:
- a severity: BLOCKING (the plan as written cannot reach byte parity for a named input, or rests on a wrong claim),
  SHOULD-FIX or ACCEPTED-RISK;
- the plan section and the upstream file and line;
- the concrete input or code path;
- a fix to the plan;
- VERIFIED or ASSUMPTION.

Then one line per question you found nothing for. No summary of what the plan says. Write findings as soon as you have
them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
