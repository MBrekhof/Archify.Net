REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-058 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings architecture diagrams with `layout.mode: auto` to upstream v3.5.0, except
the parts only the showcase chooser and the text and frame channels use (PORT-059). The branch is red by design.

Read the changed code with
  git diff HEAD -- src
and the new files, which that diff does not show, in src/Archify.Net.Core/Architecture: ArchitectureFramePasses.cs, BandedFrames.cs,
CompressFrames.cs, FrameAttachmentLanes.cs, FrameRowOrder.cs, FrameSpine.cs, HubTrunks.cs.
The plan: docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md
tests/fixtures and tests/goldens are written by the capture tools, which may be running now: open single files when a question needs it, do
not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/architecture. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/architecture

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-058/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 4,908 automatic diagrams rendered by Node (with the chooser, the text channels and the frame channels switched off by a loader hook) and by
  the port: the 335 that upstream's own tests compile, the fixtures, random ones, ones aimed at each new placement family, edits of all of
  these guided by coverage, and 500 with authored settings (sides, waypoints, sizes, pads, change marks, self-loops, a canvas). All are
  equal, the SVG or the complete diagnostics.
- Every condition on a changed line was recorded: 2,913 outcomes, 231 never reached. Then each reached condition was flipped, one at a time, on
  the existing fixtures and on the smallest documents that reach it: 728 flips change a compared document, 658 of them a fixture or one of
  the 24 new seeds in tools/v350-seeds/C9.json. 444 flips change none of the up to nine documents tried.
- Two lists, in docs/reviews/2026-12-31-PORT-058: conditions-unreached.txt (the outcomes no document reaches; T and F are the outcome,
  B a branch body) and conditions-silent.txt (the 444).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW, no Chrome inside a render. archify-layout/v2: PORT-065. The explainer: PORT-066.
- Options without a caller yet (AlternateAxis, MedianOrder, CompactLayers, strict, packed): the chooser of PORT-059 sets them.
- A brand link that needs a remote capture is refused with another text (docs/deviations.md).

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. conditions-unreached.txt: leave out the guards that valid input cannot trigger and the options of PORT-059. Is each of the others right by
   reading, compared with the upstream line? Is there an ordinary document that reaches one? Give up to five such documents as JSON.
3. conditions-silent.txt: name the conditions whose upstream line differs in meaning from the C# line (operator, bound, order, falsy value).
4. State across candidates: after a rejected candidate, do router, rawBoundaries, components, placementSettled, plannedRoutes, the three
   counters and the title objects have the values upstream gives them? Is a scene that is kept shared with one that FinishFrameTitles changes?
5. Lazy sequences: is any IEnumerable enumerated twice, or built eagerly where upstream's generator stops early or reads changed state?
6. Diagrams that are not automatic (authored positions, grid, a fixed canvas): does any changed line give them another result than HEAD
   does, where upstream has none? ERD and class share the geometry: does any changed line reach them?
7. Can a placement pass take much longer in the port than in Node for 20 cards and 28 relationships: repeated LINQ evaluation, a list
   rebuilt inside a loop, a sort per comparison? Name the line and why it is hot.
8. Values that pass the schema: a component without a label, equal relationships, a self-loop, a boundary around everything, two boundaries
   around the same cards, a boundary with one card, a component in no relationship, text in Chinese or Japanese. Name one that gives another
   result than Node.

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
