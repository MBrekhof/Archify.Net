REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-058 in C:/Projects/Archify.Net, branch repin-350:
docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md. Archify.Net is a C# port of the Node tool archify; the goal is byte-identical
output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card. This card ports the part of `layout.mode: auto` that every
quality profile runs. The code of the card is being written while you read: the working tree may change. Judge the plan against upstream and
against HEAD, not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/architecture/. What changed:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/architecture
- the port at HEAD: src/Archify.Net.Core/Architecture/.

# Earlier rounds

The chain plan had one round: docs/reviews/2026-12-31-PORT-049/. The architecture cards before this one: docs/reviews/2026-12-31-PORT-056/ and
docs/reviews/2026-12-31-PORT-057/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list (.superpowers/sdd/2026-12-31-port049/red-list.md) gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain); no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. The split with PORT-059: does an auto diagram without the showcase profile, or a showcase one for which chooseArchitecture finds no winner,
   reach any behaviour that this plan gives to PORT-059 or does not name? Name the line and the condition.
2. Which changed lines of the 39 files of that upstream diff are in neither the port at HEAD nor this plan's table? Ignore the files of
   PORT-059 (component-ranks, dependency-columns, peer-columns, layered-placement, architecture-channels, layered-text, grid-crossings).
3. Planning order against declaration order: name every reader upstream of `connections`, `planningOrder`, `plan` and `placementInput`, which
   order it gets, and where the port at HEAD has only one list for both.
4. The counters and flags that outlive a rejected candidate (remainingPlacementRoutes, routedFrameLaneCandidates, routedStructuredCandidates,
   placementSettled, state.router, state.rawBoundaries, the shared title objects): for each new pass, what must stay and what must be undone?
5. JavaScript semantics that a C# port gets wrong in the new files: sorts in place that are visible later, sets that grow while iterated,
   generators whose later items depend on the consumer, undefined in arithmetic, `Map` order after an overwrite, a falsy 0, object identity as
   a key. Name line and consequence.
6. The proof: describe a realistic diagram (JSON where short) for each of these functions that no document reached so far: packGrid,
   hub-trunks assignPorts and assignLanes, sharedReturnPlacement, adjacentFrameReturns, stackedFrameReturns, placeIsolatedPeers.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
