REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-057 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings architecture diagrams with `layout.mode: grid` to upstream v3.5.0: tracks
measured from cards and captions, all relationships planned together, reader text sizes. layout.mode auto and the other renderers follow on
later cards; the branch is red by design.

Read the changed code with
  git diff HEAD -- src
and the new files, which that diff does not show, in src/Archify.Net.Core/Architecture: ArchitectureReading.cs, GridMeasures.cs,
LayeredRouting.cs, RouteExchange.cs.
The plan: docs/superpowers/plans/2026-12-31-port057-architecture-grid-350.md
tests/fixtures and tests/goldens are written by the capture tools, which may be running now: open single files when a question needs it, do
not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/architecture. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/architecture

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-057/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 5,116 grid documents rendered by Node and by the port: the 47 that upstream's own tests compile, edits of them, and random ones, 700 of
  these aimed at hubs, large grids, relationships with a width, changed diagrams, narrow frames and dotted captions. All are equal, the SVG or
  the complete diagnostics.
- JsMath.Cbrt against Node's Math.cbrt: 100,000 integers, reciprocals and subnormals, bit for bit.
- 148 conditions of the new code switched one at a time (off, or always true). 124 change some document that was compared with Node; 22 new
  documents are seeds in tools/v350-seeds/C8.json.
- 24 conditions changed none of the 1,329 documents they were tried on:
  1. GridMeasures: no caption break before a space.
  2. Grid: at least four columns.
  3. ArchitectureReading: the branch for a fixed canvas.
  4. TryGridRoutes: more than 64 relationships; no FinishFrameTitles in a diagram with change marks; SpreadLanes for the fallback router.
  5. Output: the leading of a frame title limited by its box.
  6. LayeredRouting, captions: the slots clear of corners.
  7. LayeredRouting, paths: sideEntry; the left and top limits of the scene and the value 12 for the left one; the lower price of a path that
     only touches a frame inset; the staggered straight shaft; the peer track of a fork that lies in a cycle; the peer track of a diagonal in
     a shared frame; the return for an overloaded card; the title track of a frame narrower than twice its space.
  8. RouteExchange: the early return of the crossing test for straight routes; the unlabelled route tried first; five replacements per port
     shift; 240 retries at most; three alternatives from depth 2; the stop when the budget is spent.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW, no Chrome inside a render. layout.mode auto: PORT-058, PORT-059. archify-layout/v2: PORT-065. The
  explainer: PORT-066.
- The branches for tiers (grid false) in LayeredRouting have no caller yet.
- A brand link that needs a remote capture is refused with another text (docs/deviations.md).

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. The 24 conditions above: is each one right by reading, compared with the upstream line? Is there an ordinary document that reaches one?
   Give that document as JSON.
3. TryGridRoutes: after a refusal, does the general router start from exactly the state upstream gives it (options, boundaries, titles,
   obstacles, diagnostics, the budget of the placement passes)? After success, which passes does upstream still run, and does the port?
4. A diagram with authored positions or a fixed grid (all pitches given, via or labelAt on a relationship): does any changed line give it
   another result than HEAD does, where upstream has none?
5. ERD and class share TextFit, Utils, the routing geometry and the composition. Does any changed line reach them?
6. Is the result independent of the number of documents rendered before or beside it (caches, static state, the diagnostics sink)?
7. Can the search take much longer in the port than in Node for a drawing of 40 cards and 64 relationships: repeated LINQ evaluation, a
   list rebuilt inside a loop, a sort per comparison? Name the line and why it is hot.
8. Values that pass the schema: a component without a label, an empty caption, a caption of spaces, cols: 1, a gap of 0, two equal
   relationships, a self-loop, a boundary around everything, two boundaries around the same cards, text in Chinese or Japanese. Name one that
   gives another result than Node.

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
