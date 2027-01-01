REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-060 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port060-erd-350.md. Archify.Net is a
C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the ERD renderer. The code of the card is being written while you read: the working tree may change. Judge the plan against
upstream and against HEAD (58f6163), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/erd/ and archify/renderers/architecture/grid-crossings.mjs. What
  changed: git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/erd
- the port at HEAD: src/Archify.Net.Core/Erd/, Architecture/Routing.cs, Architecture/RoutingGeometry.cs, Shared/Geometry.cs, Shared/ReferenceRepair.cs.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/. The card before this one: docs/reviews/2026-12-31-PORT-059/. This is the first
round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list (.superpowers/sdd/2026-12-31-port049/red-list.md) gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain); no Chrome inside a render.
- The class renderer (PORT-061), layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Changes outside the files table: which functions that ERD calls in shared/ or architecture/ changed between v3.3.5 and v3.5.0 and are not in the
   port at HEAD? Check each import of the ERD files against the port.
2. Left out: is each of the named parts really unreachable without ARCHIFY_AUTOMATIC_REFLOW? Name any other line of the ERD renderer that is
   reachable only with it, and any line the plan drops that is reachable without it.
3. The copied entity JSON with row, col and span: who reads the identity of an entity or of its JSON afterwards (fan.hub, fan.partner, diagnostics
   paths, change marks, repairs, the editor data in the page), and who would print row, col or span where upstream does not?
4. The static Compile: which state of the compile that lost (scene, view box, label points, recorded diagnostics, router caches) could leak
   into the one that is returned? What does a repair probe see when removing positions makes the diagram unplaced?
5. Malformed but schema-valid input (repeated ids, unknown tables, a relationship to itself, repeated relationships, an entity without
   attributes, one table, 170 tables): which lines of grid-placement.mjs, domain-placement.mjs, fan-grid.mjs, branch-lanes.mjs and
   grid-crossings.mjs get undefined, NaN or Infinity, and what do they then compute, return or throw?
6. JavaScript semantics that a C# port gets wrong in the five new files: sorts in place, arrays and sets that change while iterated, holes in
   arrays (cells, folded, Array(count)), JSON.stringify as a key, Map order after an overwrite, truthiness of 0 and of an empty string.
   Name line and consequence.
7. The red rows: does the plan turn each of the 18 green? Look at the three erd-* fault fixtures in tools/capture-fixtures.mjs and at their expected
   diagnostics in tests/fixtures, and say which new code produces each.
8. The proof: which functions of the new files does no document in tests/fixtures/diagrams or tools/v350-seeds reach, as far as you can tell
   by reading? Give a small realistic ERD (JSON) for up to five of them.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
