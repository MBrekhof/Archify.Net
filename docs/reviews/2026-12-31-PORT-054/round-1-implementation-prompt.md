REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-054 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings the sequence renderer to upstream v3.5.0, self-messages included. The other
renderers follow on later cards; the branch is red by design.

Read the code with
  git diff HEAD -- src
The plan: docs/superpowers/plans/2026-12-31-port054-sequence-350.md
tests/fixtures and tests/goldens are written by the capture tools: open single files when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag). What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/sequence

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-054/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- All sequence tests: green, except one explainer page of a later card.
- 478 documents that upstream's own tests hand to renderSequence, 2,390 random edits of them, and 710 random documents, rendered by Node and by
  the port: all equal, the SVG or the complete diagnostics (message, subject, evidence, supportedFixes).
- 146 conditions of the new code switched one at a time (off, or always true). The older tests noticed 25. Another 98 changed the result of a
  document that was compared with Node. 20 documents that cover 66 of those are now seeds in tools/v350-seeds/C5.json; the rest are not pinned.
- 23 conditions changed no document, also not after 15,000 random ones:
  1. Verify in AddVerifiedSchedule: the rejection of rows that become equal; PreservesMessageRegions over the messages.
  2. The repair that drops meta.viewBox: the return on a problem that is not vertical; the return after the block when nothing verified.
  3. SelfMessageDirection with one participant; candidate below RowWidth(box) in the compact canvas.
  4. NoteLayoutFor: no compact note for simultaneous self-messages with notes.
  5. MessageLabelBox: no slide for a self-message; a slot outside the canvas.
  6. InteriorTitleSlots behind the headers; in PlaceInsideSegment the two bounds on the start of the other frame, identity against value for
     the conflicts, and SafeTitle for the reserved title; in PlaceSegmentLabel no scene for a probe.
  7. MessageFitsAt: the note below noteFloor. SegmentEdgeFitsAt: a start above TopY; the legend crowded by a lower end.
  8. SegmentTitlesFit: an unmoved title against the moved rects; a title past the right margin.
  9. Validation: the candidate starts of a covered title that split a loop or crowd an arrow.
  10. The tile that the change badge avoids.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW, no Chrome inside a render. archify-layout/v2: PORT-065. The explainer: PORT-066.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. The 23 conditions above: is each one right by reading, compared with the upstream line? Is there an ordinary document that reaches one?
   Give that document as JSON.
3. AdjustedForBars and the second evaluation: is there a call that upstream makes and the port skips, or the other way round, so that one of
   them evaluates again and the other does not?
4. The order of the diagnostics and of the keys in evidence and subject for the new codes: does any path build them in another order than
   upstream?
5. Missing or odd values that pass the schema: fractional and equal y values, a segment whose end lies before its start, an empty note, a
   participant without messages, duplicate segments, an activation outside the timeline. Name one that gives another result than Node.
6. Does the code keep state between two evaluations or two renders that upstream does not (caches, brand marks, the diagnostics sink)?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
