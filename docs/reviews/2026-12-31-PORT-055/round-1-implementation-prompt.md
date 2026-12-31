REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-055 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings the lifecycle renderer to upstream v3.5.0, groups included. The other
renderers follow on later cards; the branch is red by design.

Read the code with
  git diff HEAD -- src
The plan: docs/superpowers/plans/2026-12-31-port055-lifecycle-350.md
tests/fixtures and tests/goldens are written by the capture tools: open single files when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag). What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/lifecycle

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-055/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- All lifecycle tests: green.
- 170 documents that upstream's own tests hand to the lifecycle compiler, 850 random edits of them, 900 random documents and all fixtures,
  rendered by Node and by the port: all equal, the SVG or the complete diagnostics (message, subject, evidence, supportedFixes).
- 148 conditions of the new code switched one at a time (off, or always true). The older tests noticed 41. Another 88 changed the result of a
  document that was compared with Node; 22 documents that cover 70 of those are now seeds in tools/v350-seeds/C6.json.
- 19 conditions changed none of these documents:
  1. The label that is blocked: only a transition between rows counts (kindOf is between).
  2. The compact row: only without unplaced labels. The crossing check: only without a bypass.
  3. fitCandidate: a legend that the drawing lost; repairOutputIsClean on the page.
  4. The shorter descent: lower bottom, no wider, no dearer than the best layout.
  5. Wrap: the early return for a text of more than six lines. PlaceRow: the high bound of a bundle.
  6. routeSceneIsClear: the source frame as an obstacle of its own route.
  7. BesideFan: the runs of the connectors.
  8. SnapPorts: a bundle that shares one upper state.
  9. ExposeReturnRails: side 0, the U-shape test, the top of the canvas, the boxes of states and frames, the arrowheads.
  10. data-reader-fit-cards only without a grid.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (leader-captions, serpentine, stacked-routes, foldOneGap, the layered mode, badges and the key), no
  Chrome inside a render. archify-layout/v2: PORT-065. The explainer: PORT-066.
- A brand link that needs a remote capture is refused with another text (docs/deviations.md).

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. The 19 conditions above: is each one right by reading, compared with the upstream line? Is there an ordinary document that reaches one?
   Give that document as JSON.
3. The retries: does each one leave the states, the geometry, the viewBox and the spacing as upstream does, after success and after
   rejection? Does any of them run in another order, or run when upstream does not?
4. A candidate that fails with an exception inside FitCandidate: does the port catch the same ones as upstream, and rethrow the same ones?
5. The order of the diagnostics and of the keys in evidence and subject for the new and changed codes: does any path build them in another
   order than upstream?
6. Missing or odd values that pass the schema: an empty label, sublabel, tag or note, a state in no transition, a main path of two states, two
   equal transitions, a self-loop on a terminal state, a group without members, text in Chinese or Japanese. Name one that gives another result
   than Node.
7. Does the code keep state between two scenes or two renders that upstream does not (caches, brand marks, the diagnostics sink)?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
