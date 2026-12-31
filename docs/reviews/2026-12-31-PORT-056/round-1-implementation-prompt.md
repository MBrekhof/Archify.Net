REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-056 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings the architecture router and architecture diagrams with authored positions to
upstream v3.5.0. The grid, layout.mode auto and the other renderers follow on later cards; the branch is red by design.

Read the code with
  git diff HEAD -- src tools/capture-fixtures.mjs tests/Archify.Net.Core.Tests
The plan: docs/superpowers/plans/2026-12-31-port056-architecture-router-350.md
tests/fixtures and tests/goldens are written by the capture tools: open single files when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag). What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/architecture

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-056/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 7,700 documents with authored positions, rendered by Node and by the port: 590 that upstream's own tests hand to the compiler, all fixtures,
  and random ones aimed at walls, wrapped rows, waypoints, frames at the canvas edge, large scenes, long captions and facing cards. All are
  equal, the SVG or the complete diagnostics, and the two route advisories. The only exceptions are brand links that need a remote capture.
- 95 conditions of the new code switched one at a time (off, or always true). 64 change some document that was compared with Node; 19 new
  documents are seeds in tools/v350-seeds/C7.json.
- 31 conditions changed none of these documents:
  1. Router: the corridors (the count test, the second margin, the connected subset, the equal-corridor test); the side test before the jog
     search; the first fallback of a crowded pair; the room and gap tests of a facing pair; the crowded flag and the two corner tests of a
     straightened Z.
  2. Finished routes: the second pass skips straight routes; the early return of a joint repair; the second pass only after a repair.
  3. Boundaries: a title gap limited by the space above the members.
  4. Card rows: a row that fits, that is over twice its limit, or whose halves do not fit.
  5. Labels: the stroke test per band, blocked shafts with and without a stroke, the middle baseline of a stacked caption after a repair.
  6. Placement: the early return with too many blocked routes, the test on blocked labels.
  7. Advisories: departure and arrival beside the own card, the inside of a card edge.
  8. Validation: the minimum width with a large inset, a straddling title.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW, no Chrome inside a render. The grid: PORT-057. layout.mode auto: PORT-058, PORT-059. archify-layout/v2: PORT-065. The explainer: PORT-066.
- A brand link that needs a remote capture is refused with another text (docs/deviations.md).

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. The 31 conditions above: is each one right by reading, compared with the upstream line? Is there an ordinary document that reaches one?
   Give that document as JSON.
3. SimplifyFinishedComposition: do the early return, the blocked labels, the repeated first pass and the second pass leave the scene, the
   selected sides and the detached labels as upstream does, after success and after rejection?
4. SlideTitleOffRoutes and LayoutBoundaryTitles for a diagram with authored positions: the order of the anchors and slots, the retry with
   fixed markers, the frame that grows when its title moves below. Does any of them change a boundary that upstream leaves alone?
5. ERD and class use the same router and label placement. Does any changed default or return value reach them that upstream does not change?
6. The order of the diagnostics and of the keys in evidence and subject for the new and changed codes: does any path build them in another
   order than upstream?
7. Values that pass the schema: size [1, 1], an empty label, a label of spaces, a component without connections, a boundary with one member, two
   equal connections, a self-loop with a label, a tone with a type, text in Chinese or Japanese. Name one that gives another result than Node.
8. Does the code keep state between two scenes or two renders that upstream does not (caches keyed by list or connection, the diagnostics sink)?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
