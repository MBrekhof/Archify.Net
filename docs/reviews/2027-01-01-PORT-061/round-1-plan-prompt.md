REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-061 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port061-class-350.md. Archify.Net is a
C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the class renderer. The code of the card is being written while you read: the working tree may change. Judge the plan against
upstream and against HEAD (6a48082), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/class/, archify/renderers/erd/grid-placement.mjs and
  archify/renderers/architecture/grid-crossings.mjs. What changed: git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/class
- the port at HEAD: src/Archify.Net.Core/Class/ClassRenderer.cs, Erd/GridPlacement.cs, Erd/ErdRenderer.cs (the same construction for the ERD),
  Architecture/GridCrossings.cs, Architecture/ArchitectureChoice.cs (renders and checks a page in memory), Shared/Geometry.cs.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-060/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list (.superpowers/sdd/2026-12-31-port049/red-list.md) gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW or ARCHIFY_CLASS_REPLAY (decision 7 of the chain); no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Changes outside the files table: which functions that class calls in shared/, architecture/ or erd/ changed between v3.3.5 and v3.5.0 and are not
   in the port at HEAD? Check each import of render-class.mjs and branch-corridors.mjs against the port.
2. Left out: is each named part really unreachable without the two environment variables? Name any line the plan drops that is reachable
   without them.
3. The order inside compileClass: which values does upstream fix before the choice, before the routing and after it (viewBox, label font,
   legend entries, grid, compactGap), and which of them does the port at HEAD compute in another order or lazily?
4. verifyShorterGrid and widerMemberPlan: what does the page need that ArchitectureChoice passes differently for class (cards, meta, brand marks,
   source evidence, change marks, quality profile)? Which exception types of the port stand for an error with archifyDiagnostics?
5. Malformed but schema-valid input (repeated ids, unknown types, a relationship to itself, repeated relationships, a type without members, one
   type): which new lines get undefined, NaN or Infinity, and what do they then compute, return or throw?
6. JavaScript semantics that a C# port gets wrong here: the split with look-behind and the u flag, trimEnd, the quote scanner on surrogate pairs,
   lazy generators, sets of numbers with -0, sorts in place, truthiness of 0 and of an empty string. Name line and consequence.
7. The red class rows: does the plan turn each of them green? Name the new code that each depends on.
8. The proof: which new functions or branches does no document in tests/fixtures/diagrams or tools/v350-seeds/C12.json reach, as far as you can
   tell by reading? Give a small realistic class diagram (JSON) for up to five of them.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
