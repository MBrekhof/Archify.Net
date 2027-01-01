REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-059 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against HEAD. Archify.Net is a C# port of the Node
tool archify; the goal is byte-identical output. This card brings what only a showcase architecture diagram with `layout.mode: auto` gets to
upstream v3.5.0: the chooser with its proposals, the text channels and the frame channel. The branch is red by design.

Read the changed code with
  git diff HEAD -- src tools
and the new files, which that diff does not show, in src/Archify.Net.Core/Architecture: ComponentRanks.cs, RankPlanners.cs, LayeredText.cs,
ArchitectureChannels.cs, PeerColumns.cs, DependencyColumns.cs, LayeredPlacement.cs, FrameChannelPlacement.cs, ArchitectureChoice.cs.
The plan: docs/superpowers/plans/2026-12-31-port059-architecture-showcase-350.md
tests/fixtures and tests/goldens are written by the capture tools: open single files when a question needs it, do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/architecture and archify/renderers/shared.

# Earlier rounds

One plan round: docs/reviews/2026-12-31-PORT-059/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 2,847 showcase documents rendered by Node (with its chooser) and by the port: the fixtures and examples, the five of the plan round, half of
  the documents of the earlier cards, 540 random ones aimed at the tier planners, and 380 aimed at the frame channel, wide chains and
  overfull cards. All are equal: the SVG with data-layout-choice (strategy, every candidate with its score or rejection), or the complete
  diagnostics. 55 of them have an accepted frame channel.
- The full test suite: 25 rows turned green, none turned red.
- Every condition on a changed line was recorded: 3,149 outcomes, 432 never reached. They are listed in
  docs/reviews/2026-12-31-PORT-059/conditions-unreached.txt (T and F are the outcome, B a branch body).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW, no Chrome inside a render. archify-layout/v2: PORT-065. The explainer: PORT-066.
- A brand link that needs a remote capture is refused with another text (docs/deviations.md).

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style,
naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. conditions-unreached.txt, RankPlanners (204), FrameChannelPlacement (53) and PeerColumns (33) first: compare each unreached outcome with its
   upstream line. Name those that differ in meaning (operator, bound, order, falsy value, which array a sort changes). Leave out guards that
   valid input cannot trigger.
3. Is there an ordinary document that reaches one of them? Give up to five as JSON. In particular: an automatic showcase diagram without
   boundaries for which NeedsTextChannels(planned) is true (ArchitectureCompiler, canFold), one in which WrapOverfullCards widens a card to 340,
   and a frame channel that is proposed and then rejected by CompileFrameChannel.
4. The layout report (validate with the layout option) and the repair suggestions of a diagram whose chosen drawing is a prepared plan: do they
   read anything the prepared compile leaves empty or stale (router, rawBoundaries, labelBoxes, counters, wrapped card rows)?
5. Unknown or repeated component ids, a relationship to a missing card, a boundary with an unknown or repeated member, a repeated boundary, and
   a component without a label, in an automatic showcase diagram: which reach the chooser, and does any proposal throw something other than
   what the port catches (KeyNotFoundException, NullReferenceException, InvalidOperationException), where Node gives a diagnostic or a drawing?
6. What the chooser catches: does the port treat an exception as a rejected proposal exactly where upstream does, and nowhere else?
7. Diagrams that are not both showcase and automatic: does any changed line give them another result than HEAD does, where upstream has none? ERD,
   class, sequence and lifecycle share Geometry and SideChannels: does any changed line reach them?
8. Thread safety and repeated use: does any new static state, cache or memo outlive one render?

# Answer format

Per finding: number and title, severity (BLOCKING, SHOULD-FIX or ACCEPTED-RISK), file and line, the concrete input, what goes wrong, the
fix, and VERIFIED or ASSUMPTION. Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
